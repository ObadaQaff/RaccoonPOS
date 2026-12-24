using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Insurance;
using RaccoonWarehouse.Domain.InvoiceLines.DTOs;
using RaccoonWarehouse.Domain.Invoices;
using RaccoonWarehouse.Domain.Invoices.DTOs;

namespace RaccoonWarehouse.Application.Service.Insurance;

/// <summary>A return of an insurance sale: what the patient gets back and what comes off the insurer's claim.</summary>
public sealed record InsuranceReturnPlan(InvoiceWriteDto Invoice, int? ClaimId, string CompanyName,
    decimal PatientAmount, decimal InsurerAmount, IReadOnlyList<InsuranceReturnShare> Shares);

public sealed record InsuranceReturnShare(IReadOnlyList<int> InvoiceLineIds, decimal InsurerAmount);

/// <summary>
/// Splits the return of an insurance sale the same way the sale was split. Only the patient share is refunded;
/// the insurer share reduces the claim and the insurer's receivable.
/// </summary>
public sealed class InsuranceReturnService
{
    // Rounding left on a claim after its last item is returned; anything larger is a real amount.
    private const decimal RoundingTolerance = 0.05m;

    private readonly ApplicationDbContext _db;
    public InsuranceReturnService(ApplicationDbContext db) => _db = db;

    /// <summary>Price really charged per unit after line discounts (they include the contractual discount), rounded down to 3 decimals.</summary>
    public static decimal NetUnitPrice(IEnumerable<(decimal Quantity, decimal UnitPrice, decimal Discount)> lines)
    {
        var list = lines.ToList();
        var quantity = list.Sum(x => Math.Abs(x.Quantity));
        if (quantity == 0m) return 0m;
        var net = list.Sum(x => Math.Abs(x.Quantity) * x.UnitPrice - x.Discount);
        return Math.Max(0m, Math.Floor(net / quantity * 1000m) / 1000m);
    }

    /// <summary>Ok(null) means the original invoice is not an insurance sale and the normal return applies. Changes nothing.</summary>
    public async Task<Result<InsuranceReturnPlan>> PrepareAsync(InvoiceWriteDto source)
    {
        if (source.InvoiceType is not (InvoiceType.Return or InvoiceType.Exchange) || string.IsNullOrWhiteSpace(source.OriginalInvoiceId))
            return Result<InsuranceReturnPlan>.Ok(null);

        var original = await _db.Set<Invoice>().AsNoTracking().Include(x => x.InvoiceLines)
            .FirstOrDefaultAsync(x => x.InvoiceNumber == source.OriginalInvoiceId
                && x.InvoiceType == InvoiceType.Sale && x.IsInsuranceSale);
        if (original == null) return Result<InsuranceReturnPlan>.Ok(null);

        if (source.InvoiceType == InvoiceType.Exchange || source.InvoiceLines?.Any(x => x.Quantity > 0m) == true)
            return Fail("فاتورة التأمين لا تُستبدل ولا يُباع معها صنف جديد. أنهِ المرتجع وحده، ثم بِع الصنف الجديد بفاتورة تأمين جديدة.");
        var returned = source.InvoiceLines?.Where(x => x.Quantity < 0m).ToList() ?? new List<InvoiceLineWriteDto>();
        if (returned.Count == 0) return Fail("أدخل كمية مرتجعة واحدة على الأقل.");

        var coverage = await _db.InsuranceInvoiceCoverages.AsNoTracking().FirstOrDefaultAsync(x => x.InvoiceId == original.Id);
        if (coverage == null) return Fail("بيانات التأمين للفاتورة الأصلية غير موجودة، ولا يمكن تقسيم المرتجع بين المريض والشركة.");
        var coveredByLine = (await _db.InsuranceInvoiceCoverageLines.AsNoTracking()
                .Where(x => x.InsuranceInvoiceCoverageId == coverage.Id)
                .Select(x => new { x.InvoiceLineId, x.CoveredAmount }).ToListAsync())
            .GroupBy(x => x.InvoiceLineId).ToDictionary(x => x.Key, x => x.Sum(line => line.CoveredAmount));
        var companyName = await _db.InsuranceCompanies.AsNoTracking()
            .Where(x => x.Id == coverage.InsuranceCompanyId).Select(x => x.Name).FirstOrDefaultAsync() ?? string.Empty;

        // The insurer share always goes to its receivable, so the cashier chooses one method for the patient only.
        var methods = (source.Payments ?? new List<InvoicePaymentWriteDto>())
            .Where(x => x.Amount > 0m && x.PaymentType != PaymentType.InsuranceReceivable).Select(x => x.PaymentType).Distinct().ToList();
        if (methods.Count > 1) return Fail("اختر طريقة دفع واحدة لرد حصة المريض في مرتجع التأمين.");
        var method = methods.Count == 1 ? methods[0] : source.PaymentType ?? PaymentType.Cash;
        if (method is PaymentType.Credit or PaymentType.Check or PaymentType.InsuranceReceivable)
            return Fail("رد حصة المريض يكون نقدًا أو بطاقة أو محفظة، وليس آجلًا أو بشيك.");

        var originalLines = original.InvoiceLines?.Where(x => x.Quantity != 0m).ToList() ?? new();
        var returnedBefore = (await _db.Set<Invoice>().AsNoTracking()
                .Where(x => x.OriginalInvoiceId == original.InvoiceNumber && x.InvoiceType == InvoiceType.Return
                    && x.Id != source.Id && x.Status != InvoiceStatus.Draft && x.Status != InvoiceStatus.OnHold
                    && x.Status != InvoiceStatus.Cancelled)
                .SelectMany(x => x.InvoiceLines!).Where(x => x.Quantity < 0m)
                .Select(x => new { x.ProductId, x.ProductUnitId, x.Quantity }).ToListAsync())
            .GroupBy(x => (x.ProductId, x.ProductUnitId)).ToDictionary(x => x.Key, x => -x.Sum(line => line.Quantity));

        var prices = new Dictionary<(int, int), decimal>();
        var rawShares = new List<(List<int> LineIds, decimal Amount)>();
        foreach (var group in returned.GroupBy(x => (x.ProductId, x.ProductUnitId)))
        {
            var sold = originalLines.Where(x => x.ProductId == group.Key.ProductId && x.ProductUnitId == group.Key.ProductUnitId).ToList();
            var soldQuantity = sold.Sum(x => Math.Abs(x.Quantity));
            var quantity = -group.Sum(x => x.Quantity);
            if (soldQuantity == 0m) return Fail("أحد الأصناف المرتجعة غير موجود في فاتورة التأمين الأصلية.");
            if (quantity + returnedBefore.GetValueOrDefault(group.Key) > soldQuantity + 0.0005m)
                return Fail("الكمية المرتجعة أكبر من الكمية المتبقية في فاتورة التأمين الأصلية.");
            prices[group.Key] = NetUnitPrice(sold.Select(x => (x.Quantity, x.UnitPrice, x.LineDiscountAmount)));
            var covered = sold.Sum(x => coveredByLine.GetValueOrDefault(x.Id));
            rawShares.Add((sold.Select(x => x.Id).ToList(), covered * quantity / soldQuantity));
        }

        var lines = source.InvoiceLines!.Select(Copy).ToList();
        foreach (var line in lines.Where(x => x.Quantity < 0m))
        {
            line.UnitPrice = prices[(line.ProductId, line.ProductUnitId)];
            line.LineDiscountAmount = 0m;   // already inside the net price
        }
        var total = Math.Round(lines.Sum(x => Math.Abs(x.Quantity) * x.UnitPrice), 3);
        if (total <= 0m) return Fail("قيمة المرتجع صفر.");
        var insurer = Math.Min(total, Math.Round(rawShares.Sum(x => x.Amount), 3));

        var claim = await _db.InsuranceClaims.AsNoTracking().FirstOrDefaultAsync(x => x.InsuranceInvoiceCoverageId == coverage.Id);
        if (claim != null)
        {
            var now = returned.GroupBy(x => (x.ProductId, x.ProductUnitId)).ToDictionary(x => x.Key, x => -x.Sum(line => line.Quantity));
            var everythingBack = originalLines.GroupBy(x => (x.ProductId, x.ProductUnitId)).All(x =>
                returnedBefore.GetValueOrDefault(x.Key) + now.GetValueOrDefault(x.Key) >= x.Sum(line => Math.Abs(line.Quantity)) - 0.0005m);
            // The last return clears the few fils that rounding left on the claim.
            if (everythingBack && claim.OutstandingAmount <= total && Math.Abs(claim.OutstandingAmount - insurer) <= RoundingTolerance)
                insurer = claim.OutstandingAmount;
        }
        if (insurer > 0m && claim == null)
            return Fail("مطالبة التأمين لهذه الفاتورة غير موجودة. راجع المحاسب قبل المرتجع.");
        if (insurer > 0m && insurer > claim!.OutstandingAmount)
            return Fail($"حصة شركة التأمين من المرتجع ({insurer:0.000}) أكبر من المتبقي على المطالبة ({claim.OutstandingAmount:0.000})، لأن الشركة دفعت أو رفضت جزءًا منها. راجع المطالبة {claim.ClaimNumber} مع المحاسب أولًا.");

        var patient = total - insurer;
        var payments = new List<InvoicePaymentWriteDto>();
        if (patient > 0m) payments.Add(new InvoicePaymentWriteDto { PaymentType = method, Amount = patient });
        if (insurer > 0m) payments.Add(new InvoicePaymentWriteDto { PaymentType = PaymentType.InsuranceReceivable, Amount = insurer });

        // A copy, so a failed checkout can be retried from the untouched POS basket.
        var invoice = Copy(source);
        invoice.InvoiceLines = lines;
        invoice.Payments = payments;
        invoice.PaymentType = payments[0].PaymentType;
        invoice.CustomerId = original.CustomerId;
        invoice.InsuranceCompanyId = coverage.InsuranceCompanyId;
        invoice.DiscountAmount = 0m;
        invoice.TotalAmount = -total;

        var shares = rawShares.Select(x => new InsuranceReturnShare(x.LineIds, Math.Round(x.Amount, 6))).ToList();
        return Result<InsuranceReturnPlan>.Ok(new InsuranceReturnPlan(invoice, claim?.Id, companyName, patient, insurer, shares));
    }

    /// <summary>Takes the insurer share off the claim. Runs inside the checkout transaction, which also posts the ledger entry.</summary>
    public async Task ApplyAsync(InsuranceReturnPlan plan, InvoiceWriteDto savedReturn)
    {
        if (plan.InsurerAmount <= 0m || plan.ClaimId is not int claimId) return;
        var now = DateTime.Now;
        var amount = plan.InsurerAmount;
        var claim = await _db.InsuranceClaims.SingleAsync(x => x.Id == claimId);
        await _db.Entry(claim).ReloadAsync();   // the context may hold an older copy
        if (amount > claim.OutstandingAmount)
            throw new InvalidOperationException("تغيرت مطالبة التأمين أثناء الحفظ. أعد المحاولة.");

        var decided = claim.DecisionDate.HasValue;
        claim.SubmittedAmount -= amount;
        claim.OutstandingAmount -= amount;
        if (decided) claim.ApprovedAmount -= amount;
        if (claim.SubmittedAmount <= 0m) claim.Status = InsuranceClaimStatus.Cancelled;
        else if (claim.OutstandingAmount <= 0m && claim.PaidAmount > 0m) claim.Status = InsuranceClaimStatus.Paid;
        else if (decided && claim.ApprovedAmount <= 0m) claim.Status = InsuranceClaimStatus.Rejected;
        claim.UpdatedDate = now;

        var claimLines = await _db.InsuranceClaimLines.Where(x => x.InsuranceClaimId == claimId).ToListAsync();
        foreach (var share in plan.Shares)
        {
            var left = share.InsurerAmount;
            foreach (var line in claimLines.Where(x => share.InvoiceLineIds.Contains(x.InvoiceLineId)))
            {
                var cut = Math.Min(left, line.SubmittedAmount);
                line.SubmittedAmount -= cut; line.UpdatedDate = now; left -= cut;
            }
        }

        if (claim.InsuranceClaimBatchId is int batchId)
        {
            var batch = await _db.InsuranceClaimBatches.FirstOrDefaultAsync(x => x.Id == batchId);
            // A batch already sent to the insurer keeps the total it was sent with.
            if (batch != null && batch.Status is InsuranceBatchStatus.Draft or InsuranceBatchStatus.ReadyForSubmission)
            {
                batch.SubmittedAmount = Math.Max(0m, batch.SubmittedAmount - amount);
                batch.UpdatedDate = now;
            }
        }

        _db.InsuranceClaimAdjustments.Add(new InsuranceClaimAdjustment
        {
            InsuranceClaimId = claimId, Type = InsuranceAdjustmentType.Other, Amount = amount,
            Reason = $"مرتجع فاتورة رقم {savedReturn.InvoiceNumber}",
            IsAccountingPosted = true,   // the return invoice entry credits the insurer's receivable
            CreatedDate = now, UpdatedDate = now
        });
        await _db.SaveChangesAsync();
    }

    private static Result<InsuranceReturnPlan> Fail(string message) => Result<InsuranceReturnPlan>.Fail(message)!;

    private static T Copy<T>(T source) where T : new()
    {
        var result = new T();
        foreach (var property in typeof(T).GetProperties().Where(p => p.CanRead && p.CanWrite))
            property.SetValue(result, property.GetValue(source));
        return result;
    }
}
