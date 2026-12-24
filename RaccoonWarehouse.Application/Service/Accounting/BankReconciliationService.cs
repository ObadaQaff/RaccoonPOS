using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Accounting.Banks;
using RaccoonWarehouse.Domain.Accounting.Banks.DTOs;
using RaccoonWarehouse.Domain.Accounting.Enums;
using RaccoonWarehouse.Domain.Accounting.JournalEntries.DTOs;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Settings;

namespace RaccoonWarehouse.Application.Service.Accounting
{
    /// <summary>
    /// Bank reconciliation: bank accounts linked to a GL account, statements (typed or imported),
    /// matching statement lines to the GL account's ledger lines, and the reconciliation summary.
    /// Ledger rule as everywhere: Posted entries, reversal entries excluded. Amounts are in the base currency.
    /// </summary>
    public class BankReconciliationService : IBankReconciliationService
    {
        public const string BankLineReferenceType = "BankStatementLine";
        private const string StartDateKeyPrefix = "BankReconciliation.StartDate:";
        private const int MatchDayWindow = 5;

        private readonly ApplicationDbContext _context;
        private readonly IAccountingService _accountingService;

        public BankReconciliationService(ApplicationDbContext context, IAccountingService accountingService)
        {
            _context = context;
            _accountingService = accountingService;
        }

        // ───────────────────────── Setup ─────────────────────────

        public async Task<List<BankAccountDto>> GetBankAccountsAsync(bool includeInactive)
        {
            var banks = await _context.BankAccounts.AsNoTracking()
                .Where(x => includeInactive || x.IsActive)
                .OrderBy(x => x.Name)
                .Select(x => new BankAccountDto
                {
                    Id = x.Id,
                    Name = x.Name,
                    BankName = x.BankName,
                    AccountNumber = x.AccountNumber,
                    GlAccountId = x.GlAccountId,
                    GlAccountLabel = x.GlAccount.Code + " - " + x.GlAccount.Name,
                    CurrencyId = x.CurrencyId,
                    CurrencyCode = x.Currency.Code,
                    IsActive = x.IsActive
                })
                .ToListAsync();

            var keys = banks.Select(x => StartDateKeyPrefix + x.Id).ToList();
            var starts = await _context.AppSettings.AsNoTracking()
                .Where(x => keys.Contains(x.Key))
                .ToDictionaryAsync(x => x.Key, x => x.Value);
            foreach (var bank in banks)
            {
                if (starts.TryGetValue(StartDateKeyPrefix + bank.Id, out var value)
                    && DateTime.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date))
                    bank.ReconciliationStartDate = date.Date;
            }

            return banks;
        }

        public async Task<List<LookupItemDto>> GetBankGlAccountsAsync()
        {
            return await _context.Accounts.AsNoTracking()
                .Where(x => x.IsActive && x.IsPosting && x.AccountType == AccountType.Asset)
                .OrderBy(x => x.Code)
                .Select(x => new LookupItemDto { Id = x.Id, Label = x.Code + " - " + x.Name })
                .ToListAsync();
        }

        public async Task<List<LookupItemDto>> GetCurrenciesAsync()
        {
            return await _context.Currencies.AsNoTracking()
                .Where(x => x.IsActive)
                .OrderByDescending(x => x.IsBaseCurrency).ThenBy(x => x.Code)
                .Select(x => new LookupItemDto { Id = x.Id, Label = x.Code + " - " + x.Name })
                .ToListAsync();
        }

        public async Task<List<LookupItemDto>> GetCounterAccountsAsync()
        {
            var excluded = await ControlAccountIdsAsync();
            return await _context.Accounts.AsNoTracking()
                .Where(x => x.IsActive && x.IsPosting && !excluded.Contains(x.Id))
                .OrderBy(x => x.Code)
                .Select(x => new LookupItemDto { Id = x.Id, Label = x.Code + " - " + x.Name })
                .ToListAsync();
        }

        public async Task<int> SaveBankAccountAsync(BankAccountDto dto)
        {
            var name = Require(dto.Name, "اسم الحساب البنكي مطلوب.");
            var bankName = Require(dto.BankName, "اسم البنك مطلوب.");
            var number = Require(dto.AccountNumber, "رقم الحساب مطلوب.");

            if (await _context.BankAccounts.AnyAsync(x => x.Id != dto.Id && x.AccountNumber == number))
                throw new InvalidOperationException("رقم الحساب مستخدم لحساب بنكي آخر.");

            var gl = await _context.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == dto.GlAccountId)
                ?? throw new InvalidOperationException("اختر حساب الأستاذ.");
            if (!gl.IsActive || !gl.IsPosting || gl.AccountType != AccountType.Asset)
                throw new InvalidOperationException("حساب الأستاذ يجب أن يكون حساب أصول نشطاً وقابلاً للترحيل.");
            // One GL account per bank account, otherwise its ledger lines cannot be told apart.
            if (await _context.BankAccounts.AnyAsync(x => x.Id != dto.Id && x.GlAccountId == dto.GlAccountId))
                throw new InvalidOperationException("حساب الأستاذ مربوط بحساب بنكي آخر. أنشئ حساباً فرعياً لكل بنك في شجرة الحسابات.");

            if (!await _context.Currencies.AnyAsync(x => x.Id == dto.CurrencyId))
                throw new InvalidOperationException("اختر العملة.");

            BankAccount entity;
            if (dto.Id > 0)
            {
                entity = await _context.BankAccounts.FirstOrDefaultAsync(x => x.Id == dto.Id)
                    ?? throw new InvalidOperationException("الحساب البنكي غير موجود.");
                if (entity.GlAccountId != dto.GlAccountId
                    && await _context.BankStatementLines.AnyAsync(x => x.BankStatement.BankAccountId == entity.Id && x.MatchedJournalEntryLineId != null))
                    throw new InvalidOperationException("لا يمكن تغيير حساب الأستاذ بعد وجود مطابقات. فك المطابقات أولاً.");
                entity.UpdatedDate = DateTime.Now;
            }
            else
            {
                entity = new BankAccount { CreatedDate = DateTime.Now, UpdatedDate = DateTime.Now };
                _context.BankAccounts.Add(entity);
            }

            entity.Name = name;
            entity.BankName = bankName;
            entity.AccountNumber = number;
            entity.GlAccountId = dto.GlAccountId;
            entity.CurrencyId = dto.CurrencyId;
            entity.IsActive = dto.IsActive;
            await _context.SaveChangesAsync();

            var key = StartDateKeyPrefix + entity.Id;
            var setting = await _context.AppSettings.FirstOrDefaultAsync(x => x.Key == key);
            var value = dto.ReconciliationStartDate?.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            if (setting == null && value != null)
            {
                _context.AppSettings.Add(new AppSetting
                {
                    Key = key,
                    Value = value,
                    Description = "Bank reconciliation start date (book lines before it are treated as cleared).",
                    CreatedDate = DateTime.Now,
                    UpdatedDate = DateTime.Now
                });
            }
            else if (setting != null)
            {
                setting.Value = value;
                setting.UpdatedDate = DateTime.Now;
            }
            await _context.SaveChangesAsync();
            return entity.Id;
        }

        // ───────────────────────── Statements ─────────────────────────

        public async Task<List<BankStatementDto>> GetStatementsAsync(int bankAccountId)
        {
            var statements = await _context.BankStatements.AsNoTracking()
                .Where(x => x.BankAccountId == bankAccountId)
                .OrderByDescending(x => x.StatementDate).ThenByDescending(x => x.Id)
                .Select(x => new BankStatementDto
                {
                    Id = x.Id,
                    StatementDate = x.StatementDate,
                    OpeningBalance = x.OpeningBalance,
                    ClosingBalance = x.ClosingBalance,
                    LineCount = x.Lines.Count
                })
                .ToListAsync();

            var validMatches = await ValidMatchedStatementLineIdsAsync(bankAccountId);
            var lineStatements = await _context.BankStatementLines.AsNoTracking()
                .Where(x => x.BankStatement.BankAccountId == bankAccountId)
                .Select(x => new { x.Id, x.BankStatementId })
                .ToListAsync();
            foreach (var statement in statements)
                statement.MatchedCount = lineStatements.Count(x => x.BankStatementId == statement.Id && validMatches.Contains(x.Id));
            return statements;
        }

        public async Task<decimal> SuggestOpeningBalanceAsync(int bankAccountId, DateTime statementDate)
        {
            // Previous statement's closing balance (the bank's own figure), else 0.
            return await _context.BankStatements.AsNoTracking()
                .Where(x => x.BankAccountId == bankAccountId && x.StatementDate < statementDate.Date)
                .OrderByDescending(x => x.StatementDate).ThenByDescending(x => x.Id)
                .Select(x => (decimal?)x.ClosingBalance)
                .FirstOrDefaultAsync() ?? 0m;
        }

        public async Task<int> SaveStatementAsync(int bankAccountId, int? statementId, DateTime statementDate, decimal openingBalance, decimal closingBalance)
        {
            var date = statementDate.Date;
            if (!await _context.BankAccounts.AnyAsync(x => x.Id == bankAccountId && x.IsActive))
                throw new InvalidOperationException("الحساب البنكي غير موجود أو موقوف.");
            if (await _context.BankStatements.AnyAsync(x => x.BankAccountId == bankAccountId && x.StatementDate == date && x.Id != (statementId ?? 0)))
                throw new InvalidOperationException("يوجد كشف لنفس الحساب بنفس التاريخ.");

            BankStatement statement;
            if (statementId.HasValue)
            {
                statement = await _context.BankStatements.FirstOrDefaultAsync(x => x.Id == statementId.Value && x.BankAccountId == bankAccountId)
                    ?? throw new InvalidOperationException("الكشف غير موجود.");
                if (await _context.BankStatementLines.AnyAsync(x => x.BankStatementId == statement.Id && x.TransactionDate.Date > date))
                    throw new InvalidOperationException("في الكشف حركات بعد هذا التاريخ.");
            }
            else
            {
                statement = new BankStatement { BankAccountId = bankAccountId, ImportedAt = DateTime.Now };
                _context.BankStatements.Add(statement);
            }

            statement.StatementDate = date;
            statement.OpeningBalance = openingBalance;
            statement.ClosingBalance = closingBalance;
            await _context.SaveChangesAsync();
            return statement.Id;
        }

        public async Task DeleteStatementAsync(int statementId)
        {
            var statement = await _context.BankStatements.FirstOrDefaultAsync(x => x.Id == statementId)
                ?? throw new InvalidOperationException("الكشف غير موجود.");
            // Lines are deleted with the statement (cascade); journal entries created from its lines stay posted.
            _context.BankStatements.Remove(statement);
            await _context.SaveChangesAsync();
        }

        public async Task AddLinesAsync(int statementId, List<StatementLineDto> lines)
        {
            if (lines == null || lines.Count == 0)
                throw new InvalidOperationException("لا توجد حركات للإضافة.");

            var statement = await _context.BankStatements.AsNoTracking().FirstOrDefaultAsync(x => x.Id == statementId)
                ?? throw new InvalidOperationException("الكشف غير موجود.");

            foreach (var line in lines)
            {
                if (line.Amount == 0m)
                    throw new InvalidOperationException("مبلغ الحركة لا يمكن أن يكون صفراً.");
                if (line.TransactionDate.Date > statement.StatementDate.Date)
                    throw new InvalidOperationException($"تاريخ الحركة {line.TransactionDate:dd/MM/yyyy} بعد تاريخ الكشف.");
            }

            _context.BankStatementLines.AddRange(lines.Select(x => new BankStatementLine
            {
                BankStatementId = statementId,
                TransactionDate = x.TransactionDate.Date,
                Description = (x.Description ?? string.Empty).Trim(),
                Reference = string.IsNullOrWhiteSpace(x.Reference) ? null : x.Reference.Trim(),
                Amount = Math.Round(x.Amount, 3, MidpointRounding.AwayFromZero),
                IsReconciled = false,
                CreatedDate = DateTime.Now,
                UpdatedDate = DateTime.Now
            }));
            await _context.SaveChangesAsync();
        }

        public async Task DeleteLineAsync(int statementLineId)
        {
            var line = await _context.BankStatementLines.FirstOrDefaultAsync(x => x.Id == statementLineId)
                ?? throw new InvalidOperationException("الحركة غير موجودة.");
            _context.BankStatementLines.Remove(line);
            await _context.SaveChangesAsync();
        }

        // ───────────────────────── Matching ─────────────────────────

        public async Task<int> AutoMatchAsync(int statementId)
        {
            var statement = await _context.BankStatements.Include(x => x.BankAccount)
                .FirstOrDefaultAsync(x => x.Id == statementId)
                ?? throw new InvalidOperationException("الكشف غير موجود.");

            await ClearInvalidMatchesAsync(statement.BankAccountId);

            var pending = await _context.BankStatementLines
                .Where(x => x.BankStatementId == statementId && x.MatchedJournalEntryLineId == null)
                .OrderBy(x => x.TransactionDate).ThenBy(x => x.Id)
                .ToListAsync();
            if (pending.Count == 0)
                return 0;

            var start = await StartDateAsync(statement.BankAccountId);
            var candidates = await OutstandingBookLinesAsync(statement.BankAccount.GlAccountId, statement.BankAccountId,
                start, statement.StatementDate.Date.AddDays(MatchDayWindow));

            var matched = 0;
            foreach (var line in pending)
            {
                var best = candidates
                    .Where(x => x.Amount == line.Amount
                        && Math.Abs((x.EntryDate.Date - line.TransactionDate.Date).TotalDays) <= MatchDayWindow)
                    .OrderByDescending(x => ReferenceMatches(line.Reference, x))
                    .ThenBy(x => Math.Abs((x.EntryDate.Date - line.TransactionDate.Date).TotalDays))
                    .ThenBy(x => x.JournalEntryLineId)
                    .FirstOrDefault();
                if (best == null)
                    continue;

                line.MatchedJournalEntryLineId = best.JournalEntryLineId;
                line.IsReconciled = true;
                line.UpdatedDate = DateTime.Now;
                candidates.Remove(best);
                matched++;
            }

            await _context.SaveChangesAsync();
            return matched;
        }

        public async Task MatchAsync(int statementLineId, int journalEntryLineId)
        {
            var line = await _context.BankStatementLines
                .Include(x => x.BankStatement).ThenInclude(x => x.BankAccount)
                .FirstOrDefaultAsync(x => x.Id == statementLineId)
                ?? throw new InvalidOperationException("حركة الكشف غير موجودة.");

            var bookLine = await _context.JournalEntryLines.AsNoTracking()
                .Where(x => x.Id == journalEntryLineId)
                .Select(x => new { x.AccountId, x.Debit, x.Credit, x.JournalEntry.Status, x.JournalEntry.ReferenceType })
                .FirstOrDefaultAsync()
                ?? throw new InvalidOperationException("سطر القيد غير موجود.");

            if (bookLine.AccountId != line.BankStatement.BankAccount.GlAccountId)
                throw new InvalidOperationException("سطر القيد ليس على حساب البنك.");
            if (bookLine.Status != JournalEntryStatus.Posted || bookLine.ReferenceType == "Reversal")
                throw new InvalidOperationException("القيد غير مرحّل أو معكوس.");
            if (bookLine.Debit - bookLine.Credit != line.Amount)
                throw new InvalidOperationException(
                    $"المبلغ غير متطابق: الكشف {line.Amount:N3} / القيد {bookLine.Debit - bookLine.Credit:N3}. استخدم (إنشاء قيد) للفرق.");
            if (await _context.BankStatementLines.AnyAsync(x => x.MatchedJournalEntryLineId == journalEntryLineId && x.Id != statementLineId))
                throw new InvalidOperationException("سطر القيد مطابق لحركة أخرى.");

            line.MatchedJournalEntryLineId = journalEntryLineId;
            line.IsReconciled = true;
            line.UpdatedDate = DateTime.Now;
            await _context.SaveChangesAsync();
        }

        public async Task UnmatchAsync(int statementLineId)
        {
            var line = await _context.BankStatementLines.FirstOrDefaultAsync(x => x.Id == statementLineId)
                ?? throw new InvalidOperationException("حركة الكشف غير موجودة.");
            line.MatchedJournalEntryLineId = null;
            line.IsReconciled = false;
            line.UpdatedDate = DateTime.Now;
            await _context.SaveChangesAsync();
        }

        public async Task<string> PostBankLineEntryAsync(int statementLineId, int counterAccountId)
        {
            var line = await _context.BankStatementLines
                .Include(x => x.BankStatement).ThenInclude(x => x.BankAccount)
                .FirstOrDefaultAsync(x => x.Id == statementLineId)
                ?? throw new InvalidOperationException("حركة الكشف غير موجودة.");
            if (line.MatchedJournalEntryLineId.HasValue)
                throw new InvalidOperationException("الحركة مطابقة مسبقاً.");

            var excluded = await ControlAccountIdsAsync();
            if (excluded.Contains(counterAccountId))
                throw new InvalidOperationException("لحركات العملاء والموردين استخدم سند قبض/صرف ثم طابقه.");

            var bank = line.BankStatement.BankAccount;
            var amount = Math.Abs(line.Amount);
            var description = $"كشف {bank.Name}: {line.Description}".Trim();
            var bankLine = new JournalEntryLineWriteDto
            {
                AccountId = bank.GlAccountId,
                Debit = line.Amount > 0 ? amount : 0m,
                Credit = line.Amount < 0 ? amount : 0m,
                Description = description
            };
            var counterLine = new JournalEntryLineWriteDto
            {
                AccountId = counterAccountId,
                Debit = line.Amount < 0 ? amount : 0m,
                Credit = line.Amount > 0 ? amount : 0m,
                Description = description
            };

            var result = await _accountingService.PostJournalEntryAsync(new JournalEntryWriteDto
            {
                EntryDate = line.TransactionDate.Date,
                Description = description,
                ReferenceType = BankLineReferenceType,
                ReferenceId = line.Id,
                Lines = new List<JournalEntryLineWriteDto> { bankLine, counterLine }
            });
            if (!result.Success || result.Data == null)
                throw new InvalidOperationException(result.Message ?? "تعذر ترحيل القيد.");

            var postedBankLineId = await _context.JournalEntryLines.AsNoTracking()
                .Where(x => x.JournalEntryId == result.Data.Id && x.AccountId == bank.GlAccountId)
                .Select(x => x.Id)
                .FirstAsync();

            line.MatchedJournalEntryLineId = postedBankLineId;
            line.IsReconciled = true;
            line.UpdatedDate = DateTime.Now;
            await _context.SaveChangesAsync();
            return result.Data.EntryNumber;
        }

        // ───────────────────────── Report ─────────────────────────

        public async Task<BankReconciliationReportDto> GetReconciliationAsync(int statementId)
        {
            var statement = await _context.BankStatements.AsNoTracking()
                .Include(x => x.BankAccount)
                .FirstOrDefaultAsync(x => x.Id == statementId)
                ?? throw new InvalidOperationException("الكشف غير موجود.");
            var bank = statement.BankAccount;
            var asOf = statement.StatementDate.Date;

            var lines = await _context.BankStatementLines.AsNoTracking()
                .Where(x => x.BankStatementId == statementId)
                .OrderBy(x => x.TransactionDate).ThenBy(x => x.Id)
                .Select(x => new
                {
                    x.Id,
                    x.TransactionDate,
                    x.Description,
                    x.Reference,
                    x.Amount,
                    x.MatchedJournalEntryLineId,
                    EntryNumber = x.MatchedJournalEntryLine != null ? x.MatchedJournalEntryLine.JournalEntry.EntryNumber : null,
                    EntryValid = x.MatchedJournalEntryLine != null
                        && x.MatchedJournalEntryLine.JournalEntry.Status == JournalEntryStatus.Posted
                        && x.MatchedJournalEntryLine.JournalEntry.ReferenceType != "Reversal"
                })
                .ToListAsync();

            var report = new BankReconciliationReportDto
            {
                BankLabel = $"{bank.Name} - {bank.BankName} ({bank.AccountNumber})",
                StatementDate = asOf,
                OpeningBalance = statement.OpeningBalance,
                ClosingBalance = statement.ClosingBalance,
                StatementLinesTotal = lines.Sum(x => x.Amount)
            };

            foreach (var l in lines)
            {
                report.StatementLines.Add(new StatementLineRowDto
                {
                    Id = l.Id,
                    TransactionDate = l.TransactionDate,
                    Description = l.Description,
                    Reference = l.Reference,
                    Amount = l.Amount,
                    IsMatched = l.EntryValid,
                    Status = l.EntryValid ? "مطابق" : l.MatchedJournalEntryLineId.HasValue ? "قيد معكوس — أعد المطابقة" : "غير مطابق",
                    MatchedEntryNumber = l.EntryNumber
                });
            }

            // Bank lines (this and earlier statements) not booked yet: bank charges, interest, transfers not recorded.
            var validMatches = await ValidMatchedStatementLineIdsAsync(bank.Id);
            var bankLinesToDate = await _context.BankStatementLines.AsNoTracking()
                .Where(x => x.BankStatement.BankAccountId == bank.Id && x.BankStatement.StatementDate <= asOf)
                .Select(x => new { x.Id, x.Amount })
                .ToListAsync();
            report.UnbookedBankLines = bankLinesToDate.Where(x => !validMatches.Contains(x.Id)).Sum(x => x.Amount);

            var start = await StartDateAsync(bank.Id);
            report.OutstandingBookLines = await OutstandingBookLinesAsync(bank.GlAccountId, bank.Id, start, asOf, clearedThrough: asOf);
            report.DepositsInTransit = report.OutstandingBookLines.Where(x => x.Amount > 0).Sum(x => x.Amount);
            report.OutstandingPayments = report.OutstandingBookLines.Where(x => x.Amount < 0).Sum(x => -x.Amount);

            var fiscalBase = await FiscalBalanceCalculator.GetBaseAsync(_context, asOf);
            var net = await FiscalBalanceCalculator.NetByAccountAsync(_context, fiscalBase.YearStart, asOf.AddDays(1));
            report.BookBalance = fiscalBase.For(bank.GlAccountId) + net.GetValueOrDefault(bank.GlAccountId);
            return report;
        }

        // ───────────────────────── Helpers ─────────────────────────

        /// <summary>
        /// Ledger lines on the bank GL account up to <paramref name="toDate"/> that no statement line has cleared.
        /// With <paramref name="clearedThrough"/>, only matches on statements dated up to that date count as cleared.
        /// </summary>
        private async Task<List<BookLineRowDto>> OutstandingBookLinesAsync(int glAccountId, int bankAccountId, DateTime? startDate, DateTime toDate, DateTime? clearedThrough = null)
        {
            var toExclusive = toDate.Date.AddDays(1);
            var query = _context.JournalEntryLines.AsNoTracking()
                .Where(x => x.AccountId == glAccountId
                    && x.JournalEntry.Status == JournalEntryStatus.Posted
                    && x.JournalEntry.ReferenceType != "Reversal"
                    && x.JournalEntry.EntryDate < toExclusive);
            if (startDate.HasValue)
            {
                var start = startDate.Value.Date;
                query = query.Where(x => x.JournalEntry.EntryDate >= start);
            }

            var cleared = _context.BankStatementLines.AsNoTracking()
                .Where(x => x.MatchedJournalEntryLineId != null && x.BankStatement.BankAccountId == bankAccountId);
            if (clearedThrough.HasValue)
            {
                var through = clearedThrough.Value.Date;
                cleared = cleared.Where(x => x.BankStatement.StatementDate <= through);
            }
            var clearedIds = cleared.Select(x => x.MatchedJournalEntryLineId!.Value);

            return await query
                .Where(x => !clearedIds.Contains(x.Id))
                .OrderBy(x => x.JournalEntry.EntryDate).ThenBy(x => x.Id)
                .Select(x => new BookLineRowDto
                {
                    JournalEntryLineId = x.Id,
                    EntryDate = x.JournalEntry.EntryDate,
                    EntryNumber = x.JournalEntry.EntryNumber,
                    Description = x.Description ?? x.JournalEntry.Description,
                    Debit = x.Debit,
                    Credit = x.Credit
                })
                .ToListAsync();
        }

        private async Task<HashSet<int>> ValidMatchedStatementLineIdsAsync(int bankAccountId)
        {
            var ids = await _context.BankStatementLines.AsNoTracking()
                .Where(x => x.BankStatement.BankAccountId == bankAccountId
                    && x.MatchedJournalEntryLine != null
                    && x.MatchedJournalEntryLine.JournalEntry.Status == JournalEntryStatus.Posted
                    && x.MatchedJournalEntryLine.JournalEntry.ReferenceType != "Reversal")
                .Select(x => x.Id)
                .ToListAsync();
            return ids.ToHashSet();
        }

        /// <summary>Matches whose journal entry was reversed afterwards are released.</summary>
        private async Task ClearInvalidMatchesAsync(int bankAccountId)
        {
            var valid = await ValidMatchedStatementLineIdsAsync(bankAccountId);
            var stale = await _context.BankStatementLines
                .Where(x => x.BankStatement.BankAccountId == bankAccountId && x.MatchedJournalEntryLineId != null)
                .ToListAsync();
            foreach (var line in stale.Where(x => !valid.Contains(x.Id)))
            {
                line.MatchedJournalEntryLineId = null;
                line.IsReconciled = false;
                line.UpdatedDate = DateTime.Now;
            }
        }

        private async Task<DateTime?> StartDateAsync(int bankAccountId)
        {
            var key = StartDateKeyPrefix + bankAccountId;
            var value = await _context.AppSettings.AsNoTracking().Where(x => x.Key == key).Select(x => x.Value).FirstOrDefaultAsync();
            return DateTime.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date)
                ? date.Date
                : null;
        }

        private async Task<HashSet<int>> ControlAccountIdsAsync()
        {
            var ids = new HashSet<int>();
            foreach (var role in new[] { UserRole.Customer, UserRole.Supplier })
            {
                try { ids.Add(await PartyLedgerMovements.GetControlAccountIdAsync(_context, role)); }
                catch (InvalidOperationException) { }
            }
            return ids;
        }

        private static int ReferenceMatches(string? reference, BookLineRowDto bookLine)
        {
            if (string.IsNullOrWhiteSpace(reference))
                return 0;
            var r = reference.Trim();
            return bookLine.EntryNumber.Contains(r, StringComparison.OrdinalIgnoreCase)
                || (bookLine.Description?.Contains(r, StringComparison.OrdinalIgnoreCase) ?? false) ? 1 : 0;
        }

        private static string Require(string? value, string message)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidOperationException(message);
            return value.Trim();
        }
    }
}
