using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Accounting.Enums;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.InvoiceLines;
using RaccoonWarehouse.Domain.Reports.Accounting.Dtos;

namespace RaccoonWarehouse.Application.Service.Accounting;

public interface IVatReportService
{
    Task<VatReportDto> GetAsync(DateTime from, DateTime to);
}

/// <summary>
/// Sales tax report from the ledger of the output/input tax accounts (as mapped in accounting settings),
/// same ledger rule as the other reports: Posted entries, reversal entries excluded.
/// The by-rate breakdown reads the lines of the invoices whose posted entry falls in the period.
/// </summary>
public sealed class VatReportService : IVatReportService
{
    private const string InvoiceReference = "Invoice";
    private readonly ApplicationDbContext _db;
    private readonly IAccountingPostingMappingService _mappings;

    public VatReportService(ApplicationDbContext db, IAccountingPostingMappingService mappings)
    {
        _db = db;
        _mappings = mappings;
    }

    public async Task<VatReportDto> GetAsync(DateTime from, DateTime to)
    {
        var start = from.Date;
        var endExclusive = to.Date.AddDays(1);
        if (endExclusive <= start)
            throw new InvalidOperationException("تاريخ النهاية قبل تاريخ البداية.");

        var outputId = await _mappings.ResolveAccountIdAsync("Tax.Output", AccountingService.OutputTaxAccountCodeKey, "2120000000", to.Date);
        var inputId = await _mappings.ResolveAccountIdAsync("Tax.Input", AccountingService.InputTaxAccountCodeKey, "1160000000", to.Date);
        var names = await _db.Accounts.AsNoTracking()
            .Where(x => x.Id == outputId || x.Id == inputId)
            .ToDictionaryAsync(x => x.Id, x => $"{x.Code} - {x.Name}");

        var report = new VatReportDto
        {
            OutputAccountName = names.GetValueOrDefault(outputId, string.Empty),
            InputAccountName = names.GetValueOrDefault(inputId, string.Empty)
        };

        // Balances: fiscal-year base + movements since the year start (same model as the GL/TB).
        var opening = await NetBeforeAsync(start, outputId, inputId);
        var closing = await NetBeforeAsync(endExclusive, outputId, inputId);
        report.OpeningOutput = -opening[outputId];
        report.OpeningInput = opening[inputId];
        report.ClosingOutput = -closing[outputId];
        report.ClosingInput = closing[inputId];

        var lines = await _db.JournalEntryLines.AsNoTracking()
            .Where(x => (x.AccountId == outputId || x.AccountId == inputId)
                && x.JournalEntry.Status == JournalEntryStatus.Posted
                && x.JournalEntry.ReferenceType != "Reversal"
                && x.JournalEntry.EntryDate >= start
                && x.JournalEntry.EntryDate < endExclusive)
            .Select(x => new
            {
                x.JournalEntryId,
                x.JournalEntry.EntryDate,
                x.JournalEntry.EntryNumber,
                x.JournalEntry.ReferenceType,
                x.JournalEntry.ReferenceNumber,
                Description = x.Description ?? x.JournalEntry.Description,
                IsOutput = x.AccountId == outputId,
                x.Debit,
                x.Credit
            })
            .OrderBy(x => x.EntryDate).ThenBy(x => x.JournalEntryId)
            .ToListAsync();

        foreach (var line in lines)
        {
            var fromInvoice = line.ReferenceType == InvoiceReference;
            if (line.IsOutput)
            {
                if (fromInvoice) report.OutputFromInvoices += line.Credit - line.Debit;
                else report.OutputOther += line.Credit - line.Debit;
            }
            else
            {
                if (fromInvoice) report.InputFromInvoices += line.Debit - line.Credit;
                else report.InputOther += line.Debit - line.Credit;
            }

            report.Lines.Add(new VatLedgerLineDto
            {
                EntryId = line.JournalEntryId,
                EntryDate = line.EntryDate,
                EntryNumber = line.EntryNumber,
                Side = line.IsOutput ? "مخرجات" : "مدخلات",
                Source = fromInvoice ? "فاتورة" : "قيد آخر",
                ReferenceNumber = line.ReferenceNumber,
                Description = line.Description,
                Debit = line.Debit,
                Credit = line.Credit
            });
        }

        await FillRatesAsync(report, start, endExclusive);
        report.SalesDifference = report.OutputFromInvoices - report.SalesByRate.Sum(x => x.NetTax);
        report.PurchasesDifference = report.InputFromInvoices - report.PurchasesByRate.Sum(x => x.NetTax);
        return report;
    }

    private async Task<Dictionary<int, decimal>> NetBeforeAsync(DateTime exclusive, params int[] accountIds)
    {
        var fiscalBase = await FiscalBalanceCalculator.GetBaseAsync(_db, exclusive.AddDays(-1));
        var net = await FiscalBalanceCalculator.NetByAccountAsync(_db, fiscalBase.YearStart, exclusive);
        return accountIds.Distinct().ToDictionary(
            id => id,
            id => fiscalBase.For(id) + net.GetValueOrDefault(id));
    }

    private async Task FillRatesAsync(VatReportDto report, DateTime start, DateTime endExclusive)
    {
        var postedInvoiceIds = _db.JournalEntries.AsNoTracking()
            .Where(e => e.Status == JournalEntryStatus.Posted
                && e.ReferenceType == InvoiceReference
                && e.ReferenceId != null
                && e.EntryDate >= start
                && e.EntryDate < endExclusive)
            .Select(e => e.ReferenceId!.Value)
            .Distinct();

        var taxTypes = new[] { InvoiceType.Sale, InvoiceType.Return, InvoiceType.Exchange, InvoiceType.Purchase, InvoiceType.PurchaseReturn };
        var invoiceLines = await _db.Set<InvoiceLine>().AsNoTracking()
            .Where(l => postedInvoiceIds.Contains(l.InvoiceId) && taxTypes.Contains(l.Invoice!.InvoiceType))
            .Select(l => new { l.Invoice!.InvoiceType, l.Quantity, l.UnitPrice, l.LineSubTotal, l.TaxAmount, l.TaxRate, l.TaxExempt })
            .ToListAsync();

        var sales = new Dictionary<decimal, VatRateRowDto>();
        var purchases = new Dictionary<decimal, VatRateRowDto>();
        foreach (var l in invoiceLines)
        {
            var isPurchase = l.InvoiceType is InvoiceType.Purchase or InvoiceType.PurchaseReturn;
            var isReturn = l.InvoiceType == InvoiceType.PurchaseReturn
                || ((l.InvoiceType is InvoiceType.Return or InvoiceType.Exchange) && l.Quantity < 0);
            var tax = Math.Abs(l.TaxAmount);
            var taxable = Math.Abs(l.LineSubTotal);
            // Older return lines may store a zero subtotal: same fallback as the posting (gross − tax).
            if (taxable == 0m && l.Quantity != 0m)
                taxable = Math.Max(0m, Math.Abs(l.Quantity * l.UnitPrice) - tax);

            var key = l.TaxExempt ? -1m : l.TaxRate;
            var map = isPurchase ? purchases : sales;
            if (!map.TryGetValue(key, out var row))
            {
                row = new VatRateRowDto
                {
                    SortKey = key,
                    RateLabel = key < 0 ? "معفى" : key == 0 ? "خاضع بنسبة 0%" : $"{key:0.##}%"
                };
                map[key] = row;
            }

            if (isReturn)
            {
                row.ReturnTaxable += taxable;
                row.ReturnTax += tax;
            }
            else
            {
                row.Taxable += taxable;
                row.Tax += tax;
            }
        }

        report.SalesByRate = sales.Values.OrderByDescending(x => x.SortKey).ToList();
        report.PurchasesByRate = purchases.Values.OrderByDescending(x => x.SortKey).ToList();
    }
}
