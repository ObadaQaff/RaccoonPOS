using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Accounting.Enums;
using RaccoonWarehouse.Domain.Reports.Accounting.Dtos;

namespace RaccoonWarehouse.Application.Service.Accounting;

public interface ICostCenterProfitService
{
    Task<CostCenterProfitReportDto> GetAsync(DateTime from, DateTime to);
}

/// <summary>
/// Profit and loss by cost center from the ledger: revenue/expense account lines of Posted entries
/// (reversal entries excluded) in the period, grouped by the line's CostCenterId and rolled up to parents.
/// </summary>
public sealed class CostCenterProfitService : ICostCenterProfitService
{
    private readonly ApplicationDbContext _db;

    public CostCenterProfitService(ApplicationDbContext db)
    {
        _db = db;
    }

    public async Task<CostCenterProfitReportDto> GetAsync(DateTime from, DateTime to)
    {
        var start = from.Date;
        var endExclusive = to.Date.AddDays(1);
        if (endExclusive <= start)
            throw new InvalidOperationException("تاريخ النهاية قبل تاريخ البداية.");

        var movements = await _db.JournalEntryLines.AsNoTracking()
            .Where(x => x.JournalEntry.Status == JournalEntryStatus.Posted
                && x.JournalEntry.ReferenceType != "Reversal"
                && x.JournalEntry.EntryDate >= start
                && x.JournalEntry.EntryDate < endExclusive
                && (x.Account.AccountType == AccountType.Revenue || x.Account.AccountType == AccountType.Expense))
            .GroupBy(x => new { x.CostCenterId, x.AccountId, x.Account.Code, x.Account.Name, x.Account.AccountType })
            .Select(g => new
            {
                g.Key.CostCenterId,
                g.Key.Code,
                g.Key.Name,
                g.Key.AccountType,
                Debit = g.Sum(x => x.Debit),
                Credit = g.Sum(x => x.Credit)
            })
            .ToListAsync();

        var centers = await _db.CostCenters.AsNoTracking()
            .OrderBy(x => x.Code).ThenBy(x => x.Id)
            .Select(x => new { x.Id, x.Code, x.Name, x.ParentCostCenterId, x.IsActive })
            .ToListAsync();
        var centerNames = centers.ToDictionary(x => x.Id, x => $"{x.Code} - {x.Name}");

        var report = new CostCenterProfitReportDto();
        var ownRevenue = new Dictionary<int, decimal>();
        var ownExpenses = new Dictionary<int, decimal>();
        foreach (var m in movements)
        {
            var isRevenue = m.AccountType == AccountType.Revenue;
            var amount = isRevenue ? m.Credit - m.Debit : m.Debit - m.Credit;
            if (amount == 0m)
                continue;

            if (isRevenue) report.TotalRevenue += amount; else report.TotalExpenses += amount;

            if (m.CostCenterId is int id && centerNames.ContainsKey(id))
            {
                var bucket = isRevenue ? ownRevenue : ownExpenses;
                bucket[id] = bucket.GetValueOrDefault(id) + amount;
            }
            else if (isRevenue) report.UnassignedRevenue += amount;
            else report.UnassignedExpenses += amount;

            report.Accounts.Add(new CostCenterAccountRowDto
            {
                CostCenterId = m.CostCenterId is int cid && centerNames.ContainsKey(cid) ? cid : null,
                CostCenterName = m.CostCenterId is int cn && centerNames.TryGetValue(cn, out var label) ? label : "غير موزع",
                AccountCode = m.Code,
                AccountName = m.Name,
                TypeLabel = isRevenue ? "إيراد" : "مصروف",
                Amount = amount
            });
        }

        report.Accounts = report.Accounts
            .OrderBy(x => x.CostCenterName).ThenBy(x => x.TypeLabel == "إيراد" ? 0 : 1).ThenBy(x => x.AccountCode)
            .ToList();

        // Tree order (depth first by code) with totals rolled up from every sub-center.
        var children = centers.ToLookup(x => x.ParentCostCenterId);
        var known = centers.Select(x => x.Id).ToHashSet();
        void Walk(int? parentId, int level)
        {
            foreach (var c in children[parentId])
            {
                var row = new CostCenterProfitRowDto
                {
                    CostCenterId = c.Id,
                    Code = c.Code,
                    DisplayName = new string(' ', level * 4) + c.Name,
                    Level = level,
                    IsActive = c.IsActive
                };
                report.Rows.Add(row);
                Collect(c.Id, row.ScopeIds);
                row.Revenue = row.ScopeIds.Sum(id => ownRevenue.GetValueOrDefault(id));
                row.Expenses = row.ScopeIds.Sum(id => ownExpenses.GetValueOrDefault(id));
                Walk(c.Id, level + 1);
            }
        }
        void Collect(int id, HashSet<int> scope)
        {
            if (!scope.Add(id))
                return;
            foreach (var child in children[id])
                Collect(child.Id, scope);
        }
        Walk(null, 0);
        // Orphans (parent id pointing nowhere) are shown as roots.
        foreach (var orphan in centers.Where(x => x.ParentCostCenterId.HasValue && !known.Contains(x.ParentCostCenterId.Value)))
        {
            var row = new CostCenterProfitRowDto { CostCenterId = orphan.Id, Code = orphan.Code, DisplayName = orphan.Name, IsActive = orphan.IsActive };
            Collect(orphan.Id, row.ScopeIds);
            row.Revenue = row.ScopeIds.Sum(id => ownRevenue.GetValueOrDefault(id));
            row.Expenses = row.ScopeIds.Sum(id => ownExpenses.GetValueOrDefault(id));
            report.Rows.Add(row);
        }

        // Inactive centers with nothing in the period are left out.
        report.Rows.RemoveAll(x => !x.IsActive && x.Revenue == 0m && x.Expenses == 0m);

        report.Rows.Add(new CostCenterProfitRowDto
        {
            CostCenterId = null,
            Code = "-",
            DisplayName = "غير موزع (بدون مركز تكلفة)",
            Revenue = report.UnassignedRevenue,
            Expenses = report.UnassignedExpenses
        });

        return report;
    }
}
