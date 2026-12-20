using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Accounting.AccountOpeningBalances;
using RaccoonWarehouse.Domain.Accounting.Enums;
using RaccoonWarehouse.Domain.Accounting.Operations;
using RaccoonWarehouse.Domain.Accounting.Periods;

namespace RaccoonWarehouse.Application.Service.Accounting
{
    /// <summary>
    /// Fiscal years, monthly periods and year-end closing.
    /// Year-end closing follows the dashboard model: no closing journal entry; the closing balances of
    /// asset/liability/equity accounts (per party) plus the year's net profit (into retained earnings)
    /// are written as the next year's opening balances, tagged "YEAR-CLOSE:{yearId}" so a re-close
    /// replaces them instead of duplicating them.
    /// </summary>
    public class FiscalYearService : IFiscalYearService
    {
        public const string YearCloseReferencePrefix = "YEAR-CLOSE:";
        private const string RetainedEarningsAccountCode = "3120000000";

        private readonly IDbContextFactory<ApplicationDbContext> _dbContextFactory;

        public FiscalYearService(IDbContextFactory<ApplicationDbContext> dbContextFactory)
        {
            _dbContextFactory = dbContextFactory;
        }

        public async Task<FiscalYear> CreateFiscalYear(string name, DateTime startDate, DateTime endDate)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new InvalidOperationException("Fiscal year name is required.");
            }

            if (endDate.Date < startDate.Date)
            {
                throw new InvalidOperationException("Fiscal year end date must be on or after start date.");
            }

            await using var dbContext = await _dbContextFactory.CreateDbContextAsync();
            var overlaps = await dbContext.FiscalYears.AnyAsync(x =>
                startDate.Date <= x.EndDate.Date && endDate.Date >= x.StartDate.Date);
            if (overlaps)
            {
                throw new InvalidOperationException("Fiscal year date range overlaps an existing fiscal year.");
            }

            var fiscalYear = new FiscalYear
            {
                Code = BuildCode(startDate),
                Name = name.Trim(),
                StartDate = startDate.Date,
                EndDate = endDate.Date,
                Status = FiscalYearStatus.Open,
                IsClosed = false,
                IsLegacy = false,
                CreatedDate = DateTime.Now,
                UpdatedDate = DateTime.Now
            };

            dbContext.FiscalYears.Add(fiscalYear);
            await dbContext.SaveChangesAsync();
            return fiscalYear;
        }

        public async Task<List<AccountingPeriod>> GenerateMonthlyPeriods(int fiscalYearId)
        {
            await using var dbContext = await _dbContextFactory.CreateDbContextAsync();
            var fiscalYear = await dbContext.FiscalYears.FirstOrDefaultAsync(x => x.Id == fiscalYearId);
            if (fiscalYear == null)
            {
                throw new InvalidOperationException("Fiscal year was not found.");
            }

            var existing = await dbContext.AccountingPeriods.CountAsync(x => x.FiscalYearId == fiscalYearId);
            if (existing > 0)
            {
                throw new InvalidOperationException("Fiscal year already has periods.");
            }

            var periods = BuildMonthlyPeriods(fiscalYear);
            dbContext.AccountingPeriods.AddRange(periods);
            await dbContext.SaveChangesAsync();
            return periods;
        }

        public async Task ClosePeriod(int periodId)
        {
            var result = await ClosePeriodAsync(periodId);
            if (!result.Success)
            {
                throw new InvalidOperationException(result.Message);
            }
        }

        public async Task<AccountingPeriod?> GetCurrentOpenPeriod()
        {
            await using var dbContext = await _dbContextFactory.CreateDbContextAsync();
            var today = DateTime.Today;
            return await dbContext.AccountingPeriods
                .AsNoTracking()
                .Where(x =>
                    x.Status == AccountingPeriodStatus.Open &&
                    x.StartDate.Date <= today &&
                    x.EndDate.Date >= today)
                .OrderBy(x => x.StartDate)
                .FirstOrDefaultAsync();
        }

        public async Task<List<FiscalYearRow>> GetYearsAsync()
        {
            await using var dbContext = await _dbContextFactory.CreateDbContextAsync();
            return await dbContext.FiscalYears
                .AsNoTracking()
                .OrderBy(x => x.StartDate)
                .Select(x => new FiscalYearRow(
                    x.Id,
                    x.Code,
                    x.Name,
                    x.StartDate,
                    x.EndDate,
                    x.Status,
                    x.IsClosed,
                    x.IsLegacy,
                    dbContext.AccountingPeriods.Count(p => p.FiscalYearId == x.Id),
                    dbContext.AccountingPeriods.Count(p => p.FiscalYearId == x.Id && p.IsClosed)))
                .ToListAsync();
        }

        public async Task<List<AccountingPeriodRow>> GetPeriodsAsync(int fiscalYearId)
        {
            await using var dbContext = await _dbContextFactory.CreateDbContextAsync();
            return await dbContext.AccountingPeriods
                .AsNoTracking()
                .Where(x => x.FiscalYearId == fiscalYearId)
                .OrderBy(x => x.StartDate)
                .Select(x => new AccountingPeriodRow(
                    x.Id, x.FiscalYearId, x.PeriodNumber, x.Name, x.StartDate, x.EndDate, x.Status, x.IsClosed))
                .ToListAsync();
        }

        public async Task<int> GetSuggestedNextCalendarYearAsync()
        {
            await using var dbContext = await _dbContextFactory.CreateDbContextAsync();
            var lastRealEnd = await dbContext.FiscalYears
                .AsNoTracking()
                .Where(x => !x.IsLegacy)
                .Select(x => (DateTime?)x.EndDate)
                .MaxAsync();

            if (lastRealEnd.HasValue)
                return lastRealEnd.Value.Date.AddDays(1).Year;

            // No real year yet: in the last quarter suggest next year, otherwise the current year.
            var today = DateTime.Today;
            return today.Month >= 10 ? today.Year + 1 : today.Year;
        }

        public async Task<Result<FiscalYear>> CreateCalendarYearAsync(int calendarYear)
        {
            if (calendarYear < 2000 || calendarYear > 2100)
                return Result<FiscalYear>.Fail("سنة غير صالحة.");

            var start = new DateTime(calendarYear, 1, 1);
            var end = new DateTime(calendarYear, 12, 31);

            await using var dbContext = await _dbContextFactory.CreateDbContextAsync();
            var years = await dbContext.FiscalYears.ToListAsync();

            if (years.Any(x => !x.IsLegacy && start <= x.EndDate.Date && end >= x.StartDate.Date))
                return Result<FiscalYear>.Fail($"السنة المالية {calendarYear} موجودة أو تتداخل مع سنة أخرى.");

            var lastReal = years.Where(x => !x.IsLegacy).OrderByDescending(x => x.EndDate).FirstOrDefault();
            if (lastReal != null && lastReal.EndDate.Date.AddDays(1) != start)
                return Result<FiscalYear>.Fail(
                    $"يجب أن تبدأ السنة الجديدة مباشرة بعد نهاية السنة {lastReal.Name} ({lastReal.EndDate:yyyy-MM-dd}).");

            var legacy = years.Where(x => x.IsLegacy).OrderByDescending(x => x.EndDate).FirstOrDefault();
            if (legacy != null && lastReal == null)
            {
                if (legacy.StartDate.Date >= start)
                    return Result<FiscalYear>.Fail(
                        $"السنة التاريخية تبدأ في {legacy.StartDate:yyyy-MM-dd}؛ اختر سنة تبدأ بعدها.");
                if (legacy.EndDate.Date >= start)
                    return Result<FiscalYear>.Fail(
                        $"السنة التاريخية تمتد حتى {legacy.EndDate:yyyy-MM-dd} وتتداخل مع {calendarYear}.");
                if (legacy.IsClosed || legacy.Status != FiscalYearStatus.Open)
                    return Result<FiscalYear>.Fail("السنة التاريخية مقفلة؛ لا يمكن تمديدها لتغطي ما قبل السنة الجديدة.");
            }

            await using var transaction = await dbContext.Database.BeginTransactionAsync();

            // The LEGACY year becomes the year before the first real year, covering all existing entries.
            if (legacy != null && lastReal == null && legacy.EndDate.Date < start.AddDays(-1))
            {
                var newLegacyEnd = start.AddDays(-1);
                var legacyPeriod = await dbContext.AccountingPeriods
                    .Where(x => x.FiscalYearId == legacy.Id)
                    .OrderByDescending(x => x.EndDate)
                    .FirstOrDefaultAsync();
                if (legacyPeriod != null)
                {
                    legacyPeriod.EndDate = newLegacyEnd;
                    legacyPeriod.UpdatedDate = DateTime.Now;
                }

                legacy.EndDate = newLegacyEnd;
                legacy.Name = $"{newLegacyEnd.Year} (تاريخية)";
                legacy.UpdatedDate = DateTime.Now;
            }

            var fiscalYear = new FiscalYear
            {
                Code = BuildCode(start),
                Name = calendarYear.ToString(),
                StartDate = start,
                EndDate = end,
                Status = FiscalYearStatus.Open,
                IsClosed = false,
                IsLegacy = false,
                CreatedDate = DateTime.Now,
                UpdatedDate = DateTime.Now
            };
            dbContext.FiscalYears.Add(fiscalYear);
            await dbContext.SaveChangesAsync();

            dbContext.AccountingPeriods.AddRange(BuildMonthlyPeriods(fiscalYear));
            await dbContext.SaveChangesAsync();
            await transaction.CommitAsync();

            return Result<FiscalYear>.Ok(fiscalYear, $"تم إنشاء السنة المالية {calendarYear} مع 12 فترة شهرية.");
        }

        public async Task<Result> ClosePeriodAsync(int periodId)
        {
            await using var dbContext = await _dbContextFactory.CreateDbContextAsync();
            var period = await dbContext.AccountingPeriods.FirstOrDefaultAsync(x => x.Id == periodId);
            if (period == null)
                return Result.Fail("الفترة المحاسبية غير موجودة.");
            if (period.IsClosed)
                return Result.Fail($"الفترة {period.Name} مقفلة مسبقاً.");

            var hasOpenEntries = await dbContext.JournalEntries.AnyAsync(x =>
                x.AccountingPeriodId == periodId &&
                x.Status != JournalEntryStatus.Posted &&
                x.Status != JournalEntryStatus.Reversed);
            if (hasOpenEntries)
                return Result.Fail("لا يمكن إقفال الفترة لوجود قيود غير مرحّلة فيها.");

            var pending = await CountUnfinishedOperationsAsync(dbContext);
            if (pending > 0)
                return Result.Fail($"يوجد {pending} عملية محاسبية معلّقة أو فاشلة. عالجها من شاشة عمليات المحاسبة قبل الإقفال.");

            period.Status = AccountingPeriodStatus.Closed;
            period.IsClosed = true;
            period.UpdatedDate = DateTime.Now;
            await dbContext.SaveChangesAsync();
            return Result.Ok($"تم إقفال الفترة {period.Name}.");
        }

        public async Task<Result> ReopenPeriodAsync(int periodId)
        {
            await using var dbContext = await _dbContextFactory.CreateDbContextAsync();
            var period = await dbContext.AccountingPeriods
                .Include(x => x.FiscalYear)
                .FirstOrDefaultAsync(x => x.Id == periodId);
            if (period == null)
                return Result.Fail("الفترة المحاسبية غير موجودة.");
            if (!period.IsClosed && period.Status == AccountingPeriodStatus.Open)
                return Result.Fail($"الفترة {period.Name} مفتوحة أصلاً.");
            if (period.FiscalYear.IsClosed || period.FiscalYear.Status != FiscalYearStatus.Open)
                return Result.Fail($"السنة المالية {period.FiscalYear.Name} مقفلة؛ أعد فتح السنة أولاً.");

            period.Status = AccountingPeriodStatus.Open;
            period.IsClosed = false;
            period.UpdatedDate = DateTime.Now;
            await dbContext.SaveChangesAsync();
            return Result.Ok($"تم فتح الفترة {period.Name}.");
        }

        public async Task<Result<YearClosePreview>> PreviewCloseYearAsync(int fiscalYearId)
        {
            await using var dbContext = await _dbContextFactory.CreateDbContextAsync();
            var plan = await BuildClosingPlanAsync(dbContext, fiscalYearId);
            if (plan.Error != null)
                return Result<YearClosePreview>.Fail(plan.Error);

            return Result<YearClosePreview>.Ok(new YearClosePreview(
                plan.Year!.Id,
                plan.Year.Name,
                plan.NextYear?.Name ?? plan.NextCalendarYear.ToString(),
                plan.NextYear == null,
                plan.NetProfit,
                plan.Rows.Count,
                plan.Rows.Sum(x => x.Debit),
                plan.Rows.Sum(x => x.Credit)));
        }

        public async Task<Result> CloseYearAsync(int fiscalYearId)
        {
            await using var dbContext = await _dbContextFactory.CreateDbContextAsync();
            await using var transaction = await dbContext.Database.BeginTransactionAsync();

            var plan = await BuildClosingPlanAsync(dbContext, fiscalYearId);
            if (plan.Error != null)
                return Result.Fail(plan.Error);

            var year = plan.Year!;
            var nextYear = plan.NextYear;
            if (nextYear == null)
            {
                var start = year.EndDate.Date.AddDays(1);
                nextYear = new FiscalYear
                {
                    Code = BuildCode(start),
                    Name = start.Year.ToString(),
                    StartDate = start,
                    EndDate = new DateTime(start.Year, 12, 31),
                    Status = FiscalYearStatus.Open,
                    IsClosed = false,
                    IsLegacy = false,
                    CreatedDate = DateTime.Now,
                    UpdatedDate = DateTime.Now
                };
                dbContext.FiscalYears.Add(nextYear);
                await dbContext.SaveChangesAsync();
                dbContext.AccountingPeriods.AddRange(BuildMonthlyPeriods(nextYear));
            }

            var reference = YearCloseReferencePrefix + year.Id;
            await dbContext.AccountOpeningBalances
                .Where(x => x.FiscalYearId == nextYear.Id && x.ReferenceNumber == reference)
                .ExecuteDeleteAsync();

            var now = DateTime.Now;
            foreach (var row in plan.Rows)
            {
                dbContext.AccountOpeningBalances.Add(new AccountOpeningBalance
                {
                    FiscalYearId = nextYear.Id,
                    AccountId = row.AccountId,
                    PartyUserId = row.PartyUserId,
                    Debit = row.Debit,
                    Credit = row.Credit,
                    ReferenceNumber = reference,
                    Notes = $"ترحيل أرصدة إقفال السنة {year.Name}",
                    CreatedDate = now,
                    UpdatedDate = now
                });
            }

            year.Status = FiscalYearStatus.Closed;
            year.IsClosed = true;
            year.UpdatedDate = now;

            var periods = await dbContext.AccountingPeriods.Where(x => x.FiscalYearId == year.Id).ToListAsync();
            foreach (var period in periods)
            {
                period.Status = AccountingPeriodStatus.Closed;
                period.IsClosed = true;
                period.UpdatedDate = now;
            }

            await dbContext.SaveChangesAsync();
            await transaction.CommitAsync();

            return Result.Ok(
                $"تم إقفال السنة {year.Name} وترحيل {plan.Rows.Count} رصيداً افتتاحياً إلى السنة {nextYear.Name}. صافي الربح المرحّل للأرباح المحتجزة: {plan.NetProfit:N3}");
        }

        public async Task<Result> ReopenYearAsync(int fiscalYearId)
        {
            await using var dbContext = await _dbContextFactory.CreateDbContextAsync();
            var year = await dbContext.FiscalYears.FirstOrDefaultAsync(x => x.Id == fiscalYearId);
            if (year == null)
                return Result.Fail("السنة المالية غير موجودة.");
            if (!year.IsClosed && year.Status == FiscalYearStatus.Open)
                return Result.Fail($"السنة {year.Name} مفتوحة أصلاً.");

            var nextStart = year.EndDate.Date.AddDays(1);
            var nextYear = await dbContext.FiscalYears.FirstOrDefaultAsync(x => !x.IsLegacy && x.StartDate.Date == nextStart);
            if (nextYear != null && (nextYear.IsClosed || nextYear.Status != FiscalYearStatus.Open))
                return Result.Fail($"لا يمكن فتح السنة {year.Name} لأن السنة التالية {nextYear.Name} مقفلة. افتح السنة التالية أولاً.");

            year.Status = FiscalYearStatus.Open;
            year.IsClosed = false;
            year.UpdatedDate = DateTime.Now;
            await dbContext.SaveChangesAsync();

            return Result.Ok(
                $"تم فتح السنة {year.Name}. الفترات ما زالت مقفلة؛ افتح الفترة التي تحتاجها، ثم أعد إقفال السنة لتحديث الأرصدة الافتتاحية للسنة التالية.");
        }

        private async Task<ClosingPlan> BuildClosingPlanAsync(ApplicationDbContext dbContext, int fiscalYearId)
        {
            var year = await dbContext.FiscalYears.FirstOrDefaultAsync(x => x.Id == fiscalYearId);
            if (year == null)
                return ClosingPlan.Fail("السنة المالية غير موجودة.");
            if (year.IsClosed || year.Status == FiscalYearStatus.Closed)
                return ClosingPlan.Fail($"السنة {year.Name} مقفلة مسبقاً.");

            var pending = await CountUnfinishedOperationsAsync(dbContext);
            if (pending > 0)
                return ClosingPlan.Fail($"يوجد {pending} عملية محاسبية معلّقة أو فاشلة. عالجها من شاشة عمليات المحاسبة قبل إقفال السنة.");

            var nextStart = year.EndDate.Date.AddDays(1);
            var nextYear = await dbContext.FiscalYears.FirstOrDefaultAsync(x => !x.IsLegacy && x.StartDate.Date == nextStart);
            if (nextYear == null)
            {
                if (year.EndDate.Month != 12 || year.EndDate.Day != 31)
                    return ClosingPlan.Fail($"لا توجد سنة مالية تبدأ في {nextStart:yyyy-MM-dd}. أنشئ السنة التالية أولاً.");
                var overlapping = await dbContext.FiscalYears.AnyAsync(x =>
                    !x.IsLegacy && x.StartDate.Date <= new DateTime(nextStart.Year, 12, 31) && x.EndDate.Date >= nextStart);
                if (overlapping)
                    return ClosingPlan.Fail("توجد سنة مالية تتداخل مع السنة التالية. راجع السنوات المالية.");
            }
            else
            {
                if (nextYear.IsClosed || nextYear.Status != FiscalYearStatus.Open)
                    return ClosingPlan.Fail($"السنة التالية {nextYear.Name} مقفلة.");

                var reference = YearCloseReferencePrefix + year.Id;
                var hasManualOpenings = await dbContext.AccountOpeningBalances.AnyAsync(x =>
                    x.FiscalYearId == nextYear.Id && (x.ReferenceNumber == null || x.ReferenceNumber != reference));
                if (hasManualOpenings)
                    return ClosingPlan.Fail(
                        $"السنة {nextYear.Name} فيها أرصدة افتتاحية مدخلة يدوياً، والإقفال سيحسبها مرتين. احذفها أولاً.");
            }

            var retainedEarningsId = await dbContext.Accounts
                .AsNoTracking()
                .Where(x => (x.Code == RetainedEarningsAccountCode || x.AccountCode == RetainedEarningsAccountCode) && x.IsActive && x.IsPosting)
                .Select(x => (int?)x.Id)
                .FirstOrDefaultAsync();
            if (!retainedEarningsId.HasValue)
                return ClosingPlan.Fail($"حساب الأرباح المحتجزة {RetainedEarningsAccountCode} غير موجود أو غير فعّال.");

            var accountTypes = await dbContext.Accounts
                .AsNoTracking()
                .Select(x => new { x.Id, x.AccountType })
                .ToDictionaryAsync(x => x.Id, x => x.AccountType);

            var from = year.StartDate.Date;
            var toExclusive = year.EndDate.Date.AddDays(1);

            // Same ledger rule as the reports: posted entries only, reversal pairs excluded.
            var movements = await dbContext.JournalEntryLines
                .AsNoTracking()
                .Where(x => x.JournalEntry.Status == JournalEntryStatus.Posted
                    && x.JournalEntry.ReferenceType != "Reversal"
                    && x.JournalEntry.EntryDate >= from
                    && x.JournalEntry.EntryDate < toExclusive)
                .Select(x => new BalanceLine(
                    x.AccountId,
                    x.PartyUserId ?? x.CustomerId ?? x.SupplierId,
                    x.Debit,
                    x.Credit))
                .ToListAsync();

            var openings = await dbContext.AccountOpeningBalances
                .AsNoTracking()
                .Where(x => x.FiscalYearId == year.Id)
                .Select(x => new BalanceLine(x.AccountId, x.PartyUserId, x.Debit, x.Credit))
                .ToListAsync();

            var all = movements.Concat(openings).ToList();

            var netProfit = Math.Round(all
                .Where(x => accountTypes.TryGetValue(x.AccountId, out var type) && type is AccountType.Revenue or AccountType.Expense)
                .Sum(x => x.Credit - x.Debit), 3);

            var balances = all
                .Where(x => accountTypes.TryGetValue(x.AccountId, out var type) && type is AccountType.Asset or AccountType.Liability or AccountType.Equity)
                .GroupBy(x => (x.AccountId, x.PartyUserId))
                .ToDictionary(g => g.Key, g => g.Sum(x => x.Debit - x.Credit));

            // Net profit is a credit to retained earnings (a loss is a debit).
            var retainedKey = (retainedEarningsId.Value, (int?)null);
            balances[retainedKey] = (balances.TryGetValue(retainedKey, out var existing) ? existing : 0m) - netProfit;

            var rows = balances
                .Select(x => new { x.Key.AccountId, x.Key.PartyUserId, Net = Math.Round(x.Value, 3) })
                .Where(x => x.Net != 0m)
                .Select(x => new ClosingRow(
                    x.AccountId,
                    x.PartyUserId,
                    x.Net > 0 ? x.Net : 0m,
                    x.Net < 0 ? -x.Net : 0m))
                .ToList();

            var totalDebit = rows.Sum(x => x.Debit);
            var totalCredit = rows.Sum(x => x.Credit);
            if (Math.Abs(totalDebit - totalCredit) >= 0.001m)
                return ClosingPlan.Fail(
                    $"الأرصدة غير متوازنة (مدين {totalDebit:N3} / دائن {totalCredit:N3}). راجع ميزان المراجعة قبل الإقفال.");

            return new ClosingPlan(year, nextYear, nextStart.Year, netProfit, rows, null);
        }

        private static Task<int> CountUnfinishedOperationsAsync(ApplicationDbContext dbContext)
        {
            return dbContext.AccountingOperations.CountAsync(x =>
                x.Status == AccountingOperationStatus.Pending
                || x.Status == AccountingOperationStatus.Processing
                || x.Status == AccountingOperationStatus.Failed);
        }

        private static List<AccountingPeriod> BuildMonthlyPeriods(FiscalYear fiscalYear)
        {
            var periods = new List<AccountingPeriod>();
            var cursor = new DateTime(fiscalYear.StartDate.Year, fiscalYear.StartDate.Month, 1);

            for (var i = 1; i <= 12; i++)
            {
                var start = i == 1 ? fiscalYear.StartDate.Date : cursor;
                var monthEnd = new DateTime(cursor.Year, cursor.Month, DateTime.DaysInMonth(cursor.Year, cursor.Month));
                var end = i == 12 ? fiscalYear.EndDate.Date : monthEnd;

                if (end > fiscalYear.EndDate.Date)
                {
                    end = fiscalYear.EndDate.Date;
                }

                periods.Add(new AccountingPeriod
                {
                    FiscalYear = fiscalYear,
                    FiscalYearId = fiscalYear.Id,
                    PeriodNumber = i,
                    Name = $"{fiscalYear.Name} - P{i:00}",
                    StartDate = start,
                    EndDate = end,
                    Status = AccountingPeriodStatus.Open,
                    IsClosed = false,
                    CreatedDate = DateTime.Now,
                    UpdatedDate = DateTime.Now
                });

                cursor = cursor.AddMonths(1);
            }

            return periods;
        }

        private static string BuildCode(DateTime startDate)
        {
            return $"FY{startDate:yyyy}";
        }

        private sealed record BalanceLine(int AccountId, int? PartyUserId, decimal Debit, decimal Credit);

        private sealed record ClosingRow(int AccountId, int? PartyUserId, decimal Debit, decimal Credit);

        private sealed record ClosingPlan(
            FiscalYear? Year,
            FiscalYear? NextYear,
            int NextCalendarYear,
            decimal NetProfit,
            List<ClosingRow> Rows,
            string? Error)
        {
            public static ClosingPlan Fail(string error) => new(null, null, 0, 0m, new List<ClosingRow>(), error);
        }
    }
}
