using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Reports.Financial.Dtos;
using RaccoonWarehouse.Domain.Reports.Financial.Enums;

namespace RaccoonWarehouse.Application.Service.Accounting
{
    /// <summary>
    /// Receivable/payable aging built from the same ledger movements as the party balance report,
    /// so each party's aging total equals its outstanding balance there.
    /// The outstanding balance is allocated to the newest charges first (payments settle the oldest),
    /// and each part is aged from its due date (invoice DueDate, otherwise entry date + 30 days).
    /// </summary>
    public class AgingReportService : IAgingReportService{
        private const int DefaultCreditDays = 30;
        private readonly ApplicationDbContext _context;

        public AgingReportService(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<List<AgingRow>> GetAgingReportAsync(AgingType type, DateTime asOfDate)
        {
            var asOf = asOfDate.Date;
            var isReceivable = type == AgingType.AccountsReceivable;
            var role = isReceivable ? UserRole.Customer : UserRole.Supplier;

            var controlAccountId = await PartyLedgerMovements.GetControlAccountIdAsync(_context, role);
            var movements = await PartyLedgerMovements.GetAsync(_context, role, asOf.AddDays(1), controlAccountId);
            if (movements.Count == 0)
                return new List<AgingRow>();

            var invoiceIds = movements
                .Where(x => x.ReferenceType == "Invoice" && x.ReferenceId.HasValue)
                .Select(x => x.ReferenceId!.Value)
                .Distinct()
                .ToList();
            var dueDates = invoiceIds.Count == 0
                ? new Dictionary<int, DateTime?>()
                : await _context.Set<Domain.Invoices.Invoice>()
                    .AsNoTracking()
                    .Where(x => invoiceIds.Contains(x.Id))
                    .Select(x => new { x.Id, x.DueDate })
                    .ToDictionaryAsync(x => x.Id, x => x.DueDate);

            var partyIds = movements.Select(x => x.UserId!.Value).Distinct().ToList();
            var partyNames = await _context.Set<Domain.Users.User>()
                .AsNoTracking()
                .Where(x => partyIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, x => x.Name);

            var result = new List<AgingRow>();
            foreach (var party in movements.GroupBy(x => x.UserId!.Value))
            {
                // Receivable: customer owes us (debit balance). Payable: we owe the supplier (credit balance).
                var outstanding = isReceivable
                    ? party.Sum(x => x.Debit - x.Credit)
                    : party.Sum(x => x.Credit - x.Debit);
                outstanding = Math.Round(outstanding, 3);
                if (outstanding <= 0m)
                    continue;

                var row = new AgingRow
                {
                    PartyId = party.Key,
                    PartyName = partyNames.TryGetValue(party.Key, out var name) ? name : "—"
                };

                var charges = party
                    .Where(x => (isReceivable ? x.Debit : x.Credit) > 0m)
                    .OrderByDescending(x => x.EntryDate)
                    .ThenByDescending(x => x.LineId);

                var remaining = outstanding;
                foreach (var charge in charges)
                {
                    var amount = isReceivable ? charge.Debit : charge.Credit;
                    var part = Math.Min(remaining, amount);
                    var dueDate = charge.ReferenceType == "Invoice"
                        && charge.ReferenceId.HasValue
                        && dueDates.TryGetValue(charge.ReferenceId.Value, out var invoiceDue)
                        && invoiceDue.HasValue
                            ? invoiceDue.Value.Date
                            : charge.EntryDate.Date.AddDays(DefaultCreditDays);

                    AddToBucket(row, (asOf - dueDate).Days, part);
                    remaining -= part;
                    if (remaining <= 0m)
                        break;
                }

                // Older than any charge in the ledger (should not happen; kept so the total always matches).
                if (remaining > 0m)
                    row.Over90 += remaining;

                row.Total = row.Current + row.Days1to30 + row.Days31to60 + row.Days61to90 + row.Over90;
                result.Add(row);
            }

            return result
                .OrderByDescending(x => x.Total)
                .ThenBy(x => x.PartyName)
                .ToList();
        }

        private static void AddToBucket(AgingRow row, int age, decimal amount)
        {
            if (age <= 0)
                row.Current += amount;
            else if (age <= 30)
                row.Days1to30 += amount;
            else if (age <= 60)
                row.Days31to60 += amount;
            else if (age <= 90)
                row.Days61to90 += amount;
            else
                row.Over90 += amount;
        }
    }
}
