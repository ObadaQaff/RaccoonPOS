using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Accounting.Enums;
using RaccoonWarehouse.Domain.Accounting.Periods;

namespace RaccoonWarehouse.Application.Service.Accounting;

/// <summary>
/// Balance base for a report date, following the dashboard model:
/// balance(date) = base of the fiscal year containing the date + movements from that year's start.
/// The base is the year's opening balances; when a year has none (its previous year is not closed yet)
/// it is carried forward live from the previous year, with that year's profit folded into retained earnings.
/// With only the LEGACY year (or no year) the base is empty and reports stay cumulative, as before.
/// </summary>
public static class FiscalBalanceCalculator
{
    private const string RetainedEarningsAccountCode = "3120000000";

    public sealed record FiscalBase(DateTime? YearStart, Dictionary<int, decimal> Balances)
    {
        public decimal For(int accountId) => Balances.TryGetValue(accountId, out var value) ? value : 0m;

        public decimal For(IEnumerable<int> accountIds) => accountIds.Sum(For);
    }

    public static async Task<FiscalBase> GetBaseAsync(ApplicationDbContext db, DateTime asOf)
    {
        var years = await db.FiscalYears
            .AsNoTracking()
            .OrderBy(x => x.StartDate)
            .ToListAsync();

        var index = years.FindLastIndex(x => x.StartDate.Date <= asOf.Date);
        if (index < 0)
            return new FiscalBase(null, new Dictionary<int, decimal>());

        var accounts = await db.Accounts
            .AsNoTracking()
            .Select(x => new { x.Id, x.AccountType, x.Code, x.AccountCode, x.IsActive, x.IsPosting })
            .ToListAsync();

        var types = accounts.ToDictionary(x => x.Id, x => x.AccountType);
        var retainedEarningsId = accounts
            .Where(x => (x.Code == RetainedEarningsAccountCode || x.AccountCode == RetainedEarningsAccountCode)
                && x.IsActive && x.IsPosting)
            .Select(x => (int?)x.Id)
            .FirstOrDefault();

        var balances = await BaseForYearAsync(db, years, index, retainedEarningsId, types);
        return new FiscalBase(years[index].StartDate.Date, balances);
    }

    /// <summary>Σ(Debit − Credit) per account: posted entries only, reversal pairs excluded, in [from, toExclusive).</summary>
    public static async Task<Dictionary<int, decimal>> NetByAccountAsync(ApplicationDbContext db, DateTime? from, DateTime toExclusive)
    {
        var query = db.JournalEntryLines
            .AsNoTracking()
            .Where(x => x.JournalEntry.Status == JournalEntryStatus.Posted
                && x.JournalEntry.ReferenceType != "Reversal"
                && x.JournalEntry.EntryDate < toExclusive);

        if (from.HasValue)
        {
            var fromDate = from.Value;
            query = query.Where(x => x.JournalEntry.EntryDate >= fromDate);
        }

        return await query
            .GroupBy(x => x.AccountId)
            .Select(g => new { AccountId = g.Key, Net = g.Sum(x => x.Debit - x.Credit) })
            .ToDictionaryAsync(x => x.AccountId, x => x.Net);
    }

    private static async Task<Dictionary<int, decimal>> BaseForYearAsync(
        ApplicationDbContext db,
        List<FiscalYear> years,
        int index,
        int? retainedEarningsId,
        Dictionary<int, AccountType> types)
    {
        var year = years[index];
        var openings = await db.AccountOpeningBalances
            .AsNoTracking()
            .Where(x => x.FiscalYearId == year.Id)
            .GroupBy(x => x.AccountId)
            .Select(g => new { AccountId = g.Key, Net = g.Sum(x => x.Debit - x.Credit) })
            .ToListAsync();

        if (openings.Count > 0)
            return openings.ToDictionary(x => x.AccountId, x => x.Net);

        var start = year.StartDate.Date;
        Dictionary<int, decimal> carried;
        if (index == 0)
        {
            // Anything posted before the first year is treated as prior history.
            carried = await NetByAccountAsync(db, null, start);
        }
        else
        {
            var previous = years[index - 1];
            var previousBase = await BaseForYearAsync(db, years, index - 1, retainedEarningsId, types);
            var previousMovements = await NetByAccountAsync(db, previous.StartDate.Date, start);
            carried = new Dictionary<int, decimal>(previousBase);
            foreach (var pair in previousMovements)
                carried[pair.Key] = (carried.TryGetValue(pair.Key, out var value) ? value : 0m) + pair.Value;
        }

        return FoldProfitIntoRetainedEarnings(carried, retainedEarningsId, types);
    }

    private static Dictionary<int, decimal> FoldProfitIntoRetainedEarnings(
        Dictionary<int, decimal> balances,
        int? retainedEarningsId,
        Dictionary<int, AccountType> types)
    {
        if (!retainedEarningsId.HasValue)
            return balances;

        var result = new Dictionary<int, decimal>();
        var profitAndLoss = 0m;
        foreach (var pair in balances)
        {
            if (types.TryGetValue(pair.Key, out var type) && type is AccountType.Revenue or AccountType.Expense)
                profitAndLoss += pair.Value;
            else
                result[pair.Key] = pair.Value;
        }

        if (profitAndLoss != 0m)
        {
            var id = retainedEarningsId.Value;
            result[id] = (result.TryGetValue(id, out var value) ? value : 0m) + profitAndLoss;
        }

        return result;
    }
}
