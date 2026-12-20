using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Accounting.Accounts;
using RaccoonWarehouse.Domain.Accounting.JournalEntries;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Invoices;

namespace RaccoonWarehouse.Application.Service.Accounting;

/// <summary>
/// Customer/supplier movements from posted journal lines (reversal pairs excluded).
/// Shared by the party balance report and the aging report so both always agree.
/// </summary>
public static class PartyLedgerMovements
{
    public sealed class PartyMovement
    {
        public int LineId { get; set; }
        public int? UserId { get; set; }
        public decimal Debit { get; set; }
        public decimal Credit { get; set; }
        public DateTime EntryDate { get; set; }
        public string? ReferenceType { get; set; }
        public int? ReferenceId { get; set; }
    }

    /// <summary>Movements dated before <paramref name="cutoff"/>; when <paramref name="partyIds"/> is null all parties are returned.</summary>
    public static async Task<List<PartyMovement>> GetAsync(
        ApplicationDbContext context,
        UserRole role,
        DateTime cutoff,
        int controlAccountId,
        IReadOnlyCollection<int>? partyIds = null)
    {
        var query = context.Set<JournalEntryLine>()
            .AsNoTracking()
            .Where(line => line.JournalEntry.Status == Domain.Accounting.Enums.JournalEntryStatus.Posted
                && line.JournalEntry.ReferenceType != "Reversal"
                && line.JournalEntry.EntryDate < cutoff)
            .Select(line => new PartyMovement
            {
                LineId = line.Id,
                UserId = role == UserRole.Customer
                    ? line.CustomerId ?? line.PartyUserId ?? context.Set<Invoice>()
                        .Where(invoice => line.CustomerId == null && line.SupplierId == null && line.PartyUserId == null &&
                                          line.AccountId == controlAccountId &&
                                          line.JournalEntry.ReferenceType == "Invoice" &&
                                          line.JournalEntry.ReferenceId.HasValue &&
                                          invoice.Id == line.JournalEntry.ReferenceId.Value &&
                                          invoice.PaymentType == PaymentType.Credit)
                        .Select(invoice => invoice.CustomerId)
                        .FirstOrDefault()
                    : line.SupplierId ?? line.PartyUserId ?? context.Set<Invoice>()
                        .Where(invoice => line.CustomerId == null && line.SupplierId == null && line.PartyUserId == null &&
                                          line.AccountId == controlAccountId &&
                                          line.JournalEntry.ReferenceType == "Invoice" &&
                                          line.JournalEntry.ReferenceId.HasValue &&
                                          invoice.Id == line.JournalEntry.ReferenceId.Value &&
                                          invoice.PaymentType == PaymentType.Credit)
                        .Select(invoice => invoice.SupplierId)
                        .FirstOrDefault(),
                Debit = line.Debit,
                Credit = line.Credit,
                EntryDate = line.JournalEntry.EntryDate,
                ReferenceType = line.JournalEntry.ReferenceType,
                ReferenceId = line.JournalEntry.ReferenceId
            })
            .Where(x => x.UserId.HasValue);

        if (partyIds != null)
            query = query.Where(x => partyIds.Contains(x.UserId!.Value));

        return await query.ToListAsync();
    }

    public static async Task<int> GetControlAccountIdAsync(ApplicationDbContext context, UserRole role)
    {
        var isSupplier = role == UserRole.Supplier;
        var settingKey = isSupplier
            ? AccountingService.AccountsPayableAccountCodeKey
            : AccountingService.AccountsReceivableAccountCodeKey;
        var defaultCode = isSupplier ? "2110000000" : "1140000000";
        var legacyCode = isSupplier ? "2101" : "1104";
        var configuredCode = await context.AppSettings
            .AsNoTracking()
            .Where(x => x.Key == settingKey)
            .Select(x => x.Value)
            .FirstOrDefaultAsync();
        var candidates = new[] { configuredCode?.Trim(), defaultCode, legacyCode }
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct()
            .ToList();

        return await context.Set<Account>()
            .AsNoTracking()
            .Where(x => candidates.Contains(x.Code))
            .OrderBy(x => x.Code == configuredCode ? 0 : x.Code == defaultCode ? 1 : 2)
            .Select(x => x.Id)
            .FirstOrDefaultAsync();
    }
}
