using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Accounting.Accounts;
using RaccoonWarehouse.Domain.Accounting.Accounts.DTOs;
using RaccoonWarehouse.Domain.Accounting.Enums;

namespace RaccoonWarehouse.Application.Service.Accounting
{
    public class AccountService : IAccountService{
        private readonly IServiceScopeFactory _scopeFactory;

        public AccountService(IServiceScopeFactory scopeFactory)
        {
            _scopeFactory = scopeFactory;
        }

        public async Task<List<AccountTreeNodeDto>> GetTreeAsync()
        {
            using var scope = _scopeFactory.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            var accounts = await dbContext.Accounts
                .AsNoTracking()
                .OrderBy(x => x.ParentAccountId)
                .ThenBy(x => x.AccountCode ?? x.Code)
                .ThenBy(x => x.Name)
                .ThenBy(x => x.Id)
                .ToListAsync();

            var map = accounts.ToDictionary(
                x => x.Id,
                x => new AccountTreeNodeDto
                {
                    Id = x.Id,
                    Name = x.Name,
                    Code = x.AccountCode ?? x.Code,
                    Level = x.AccountLevel,
                    Nature = x.AccountNature,
                    Category = x.AccountCategory,
                    IsPosting = x.IsPosting,
                    IsActive = x.IsActive,
                    AllowManualEntry = x.AllowManualEntry,
                    Description = x.Description,
                    ParentId = x.ParentAccountId
                });

            var roots = new List<AccountTreeNodeDto>();
            foreach (var account in accounts)
            {
                var node = map[account.Id];
                if (account.ParentAccountId.HasValue && map.TryGetValue(account.ParentAccountId.Value, out var parent))
                {
                    parent.Children.Add(node);
                }
                else
                {
                    roots.Add(node);
                }
            }

            return roots;
        }

        public async Task<Account> CreateChildAsync(
            int parentId,
            string name,
            string nature,
            string category,
            string? accountCode = null,
            string? accountTypeCode = null,
            bool? isPosting = null,
            string? description = null,
            bool allowManualEntry = true)
        {
            using var scope = _scopeFactory.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            if (string.IsNullOrWhiteSpace(name))
            {
                throw new InvalidOperationException("Account name is required.");
            }

            if (!IsValidNature(nature))
            {
                throw new InvalidOperationException("Account nature must be 'Debit' or 'Credit'.");
            }

            if (!IsValidCategory(category))
            {
                throw new InvalidOperationException("Account category must be Asset, Liability, Equity, Revenue, or Expense.");
            }

            var parent = await dbContext.Accounts.FirstOrDefaultAsync(x => x.Id == parentId);
            if (parent == null)
            {
                throw new InvalidOperationException("Parent account was not found.");
            }

            if (parent.IsPosting)
            {
                throw new InvalidOperationException("Posting accounts cannot have child accounts.");
            }

            var parentLevel = parent.AccountLevel ?? 1;

            var level = parentLevel + 1;
            var parentCode = string.IsNullOrWhiteSpace(parent.AccountCode) ? parent.Code : parent.AccountCode;
            string code;
            if (string.IsNullOrWhiteSpace(accountCode))
            {
                var allCodes = await dbContext.Accounts.Select(x => x.AccountCode ?? x.Code).ToListAsync();
                code = AccountCodeHelper.NextChildCode(parentCode, allCodes)
                    ?? throw new InvalidOperationException("لا يوجد رمز متاح تحت هذا الحساب. أضف مجموعة فرعية.");
            }
            else
            {
                code = accountCode.Trim();
                if (!AccountCodeHelper.IsValidChildCode(code, parentCode))
                    throw new InvalidOperationException("رمز الحساب لازم يكون 10 أرقام ويبدأ برمز الحساب الأب.");
            }

            var codeExists = await dbContext.Accounts.AnyAsync(x => x.AccountCode == code || x.Code == code);
            if (codeExists)
            {
                throw new InvalidOperationException("Account code already exists.");
            }

            var resolvedTypeCode = string.IsNullOrWhiteSpace(accountTypeCode)
                ? ResolveTypeCode(category)
                : accountTypeCode.Trim().ToUpperInvariant();
            if (resolvedTypeCode is not ("BS" or "PL"))
            {
                throw new InvalidOperationException("Account type must be BS or PL.");
            }

            var account = new Account
            {
                Name = name.Trim(),
                ParentAccountId = parent.Id,
                AccountLevel = level,
                AccountCode = code,
                AccountNature = nature,
                AccountCategory = category,
                AccountTypeCode = resolvedTypeCode,
                IsPosting = isPosting ?? level >= 3,
                IsActive = true,
                AllowManualEntry = allowManualEntry,
                Code = code,
                AccountType = ResolveAccountType(category),
                Level = level,
                Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
                NormalBalanceType = nature.Equals("Debit", StringComparison.OrdinalIgnoreCase)
                    ? NormalBalanceType.Debit
                    : NormalBalanceType.Credit,
                CreatedDate = DateTime.Now,
                UpdatedDate = DateTime.Now
            };

            dbContext.Accounts.Add(account);
            await dbContext.SaveChangesAsync();
            return account;
        }

        public async Task UpdateAsync(int id, string name, string? description, bool isPosting, bool allowManualEntry)
        {
            using var scope = _scopeFactory.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            if (string.IsNullOrWhiteSpace(name))
                throw new InvalidOperationException("اسم الحساب مطلوب.");

            var account = await dbContext.Accounts.FirstOrDefaultAsync(x => x.Id == id)
                ?? throw new InvalidOperationException("الحساب غير موجود.");

            if (account.IsPosting != isPosting)
            {
                if (isPosting)
                {
                    if (await dbContext.Accounts.AnyAsync(x => x.ParentAccountId == id))
                        throw new InvalidOperationException("ما بنقدر نحوّل الحساب لحساب ترحيل لأنه إله حسابات فرعية.");
                }
                else if (await dbContext.JournalEntryLines.AnyAsync(x => x.AccountId == id))
                {
                    throw new InvalidOperationException("ما بنقدر نحوّل الحساب لمجموعة لأنه عليه حركات قيود.");
                }
            }

            var newName = name.Trim();
            if (string.Equals(account.ArabicName, account.Name, StringComparison.Ordinal))
                account.ArabicName = newName;
            account.Name = newName;
            account.Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
            account.IsPosting = isPosting;
            account.AllowManualEntry = allowManualEntry;
            account.UpdatedDate = DateTime.Now;
            await dbContext.SaveChangesAsync();
        }

        public async Task ReactivateAsync(int id)
        {
            using var scope = _scopeFactory.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            var account = await dbContext.Accounts.FirstOrDefaultAsync(x => x.Id == id)
                ?? throw new InvalidOperationException("الحساب غير موجود.");
            if (account.IsActive)
                return;

            if (account.ParentAccountId.HasValue)
            {
                var parentId = account.ParentAccountId.Value;
                var parentActive = await dbContext.Accounts
                    .Where(x => x.Id == parentId)
                    .Select(x => x.IsActive)
                    .FirstOrDefaultAsync();
                if (!parentActive)
                    throw new InvalidOperationException("فعّل الحساب الأب أولاً.");
            }

            account.IsActive = true;
            account.UpdatedDate = DateTime.Now;
            await dbContext.SaveChangesAsync();
        }

        public async Task DeactivateAsync(int id)
        {
            using var scope = _scopeFactory.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            var account = await dbContext.Accounts.FirstOrDefaultAsync(x => x.Id == id);
            if (account == null)
            {
                throw new InvalidOperationException("Account was not found.");
            }

            var hasActiveChildren = await dbContext.Accounts
                .AnyAsync(x => x.ParentAccountId == id && x.IsActive);
            if (hasActiveChildren)
            {
                throw new InvalidOperationException("Cannot deactivate account because it has active children.");
            }

            var hasPostedLines = await dbContext.JournalEntryLines
                .Where(x => x.AccountId == id)
                .Join(
                    dbContext.JournalEntries,
                    line => line.JournalEntryId,
                    entry => entry.Id,
                    (line, entry) => entry.Status)
                .AnyAsync(status => status == JournalEntryStatus.Posted);

            if (hasPostedLines)
            {
                throw new InvalidOperationException("Cannot deactivate account because it has posted journal lines.");
            }

            account.IsActive = false;
            account.UpdatedDate = DateTime.Now;
            await dbContext.SaveChangesAsync();
        }

        public async Task<AccountBalanceDto> GetBalanceAsync(int id)
        {
            using var scope = _scopeFactory.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            var exists = await dbContext.Accounts.AnyAsync(x => x.Id == id);
            if (!exists)
            {
                throw new InvalidOperationException("Account was not found.");
            }

            // Include the account and all of its descendants so group accounts show a rolled-up balance.
            var accountLinks = await dbContext.Accounts
                .AsNoTracking()
                .Select(a => new { a.Id, a.ParentAccountId })
                .ToListAsync();
            var childrenByParent = accountLinks
                .Where(a => a.ParentAccountId.HasValue)
                .ToLookup(a => a.ParentAccountId!.Value, a => a.Id);
            var accountIds = new HashSet<int> { id };
            var pending = new Queue<int>();
            pending.Enqueue(id);
            while (pending.Count > 0)
            {
                foreach (var childId in childrenByParent[pending.Dequeue()])
                {
                    if (accountIds.Add(childId))
                        pending.Enqueue(childId);
                }
            }
            var accountIdList = accountIds.ToList();

            // Same rule as the reports: fiscal-year base + movements since the year start
            // (reversed originals and their reversal entries are both excluded).
            var fiscalBase = await FiscalBalanceCalculator.GetBaseAsync(dbContext, DateTime.Now);
            var movements = dbContext.JournalEntryLines
                .Where(x => accountIdList.Contains(x.AccountId))
                .Join(
                    dbContext.JournalEntries,
                    line => line.JournalEntryId,
                    entry => entry.Id,
                    (line, entry) => new { line.Debit, line.Credit, entry.Status, entry.ReferenceType, entry.EntryDate })
                .Where(x => x.Status == JournalEntryStatus.Posted && x.ReferenceType != "Reversal");
            if (fiscalBase.YearStart.HasValue)
            {
                var yearStart = fiscalBase.YearStart.Value;
                movements = movements.Where(x => x.EntryDate >= yearStart);
            }

            var balances = await movements
                .GroupBy(_ => 1)
                .Select(g => new
                {
                    Debit = g.Sum(x => x.Debit),
                    Credit = g.Sum(x => x.Credit)
                })
                .FirstOrDefaultAsync();

            var baseBalance = fiscalBase.For(accountIdList);
            var debit = (balances?.Debit ?? 0m) + (baseBalance > 0m ? baseBalance : 0m);
            var credit = (balances?.Credit ?? 0m) + (baseBalance < 0m ? -baseBalance : 0m);
            return new AccountBalanceDto
            {
                DebitBalance = debit,
                CreditBalance = credit,
                NetBalance = debit - credit
            };
        }

        private static bool IsValidNature(string? nature)
        {
            return string.Equals(nature, "Debit", StringComparison.OrdinalIgnoreCase)
                || string.Equals(nature, "Credit", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsValidCategory(string? category)
        {
            return string.Equals(category, "Asset", StringComparison.OrdinalIgnoreCase)
                || string.Equals(category, "Liability", StringComparison.OrdinalIgnoreCase)
                || string.Equals(category, "Equity", StringComparison.OrdinalIgnoreCase)
                || string.Equals(category, "Revenue", StringComparison.OrdinalIgnoreCase)
                || string.Equals(category, "Expense", StringComparison.OrdinalIgnoreCase);
        }

        private static string ResolveTypeCode(string category)
        {
            return category.Equals("Revenue", StringComparison.OrdinalIgnoreCase)
                   || category.Equals("Expense", StringComparison.OrdinalIgnoreCase)
                ? "PL"
                : "BS";
        }

        private static AccountType ResolveAccountType(string category)
        {
            if (category.Equals("Asset", StringComparison.OrdinalIgnoreCase))
                return AccountType.Asset;
            if (category.Equals("Liability", StringComparison.OrdinalIgnoreCase))
                return AccountType.Liability;
            if (category.Equals("Equity", StringComparison.OrdinalIgnoreCase))
                return AccountType.Equity;
            if (category.Equals("Revenue", StringComparison.OrdinalIgnoreCase))
                return AccountType.Revenue;
            return AccountType.Expense;
        }
    }
}
