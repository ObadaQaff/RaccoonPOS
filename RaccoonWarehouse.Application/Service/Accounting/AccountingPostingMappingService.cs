using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Accounting.Accounts;
using RaccoonWarehouse.Domain.Accounting.Enums;
using RaccoonWarehouse.Domain.Accounting.Operations;
using RaccoonWarehouse.Domain.Accounting.Periods;

namespace RaccoonWarehouse.Application.Service.Accounting;

public sealed record AccountingPostingMappingDefinition(
    string Key,
    string ArabicName,
    string EnglishName,
    string Area,
    string Description,
    string FallbackSettingKey,
    string FallbackCode,
    AccountType ExpectedAccountType);

public sealed record AccountingPostingMappingRow(
    string Key,
    string ArabicName,
    string EnglishName,
    string Area,
    string Description,
    int? AccountId,
    string AccountCode,
    string AccountName,
    bool IsFallback);

public interface IAccountingPostingMappingService
{
    IReadOnlyList<AccountingPostingMappingDefinition> Definitions { get; }
    Task<List<FiscalYear>> GetFiscalYearsAsync();
    Task<List<AccountingPostingMappingRow>> GetMappingsAsync(int? fiscalYearId);
    Task<Result> SaveMappingsAsync(int? fiscalYearId, IReadOnlyDictionary<string, int> mappings);
    Task<int> ResolveAccountIdAsync(string operationKey, string fallbackSettingKey, string fallbackCode, DateTime postingDate);
    void ClearCache();
}

public sealed class AccountingPostingMappingService : IAccountingPostingMappingService
{
    private readonly ConcurrentDictionary<string, int> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ApplicationDbContext _db;

    public AccountingPostingMappingService(ApplicationDbContext db)
    {
        _db = db;
    }

    public IReadOnlyList<AccountingPostingMappingDefinition> Definitions { get; } =
    [
        new("Cash.Main", "الصندوق الرئيسي", "Main cash", "الفواتير والسندات", "النقد المستخدم خارج جلسة POS.", AccountingService.CashMainAccountCodeKey, "1110000000", AccountType.Asset),
        new("Sales.Pos.Cash", "مبيعات POS نقدي", "POS cash sales", "نقطة البيع", "النقد الناتج عن البيع أو المرتجع داخل جلسة POS.", AccountingService.PosCashAccountCodeKey, "1120000000", AccountType.Asset),
        new("Sales.Pos.Visa", "مبيعات POS Visa", "POS Visa sales", "نقطة البيع", "مبالغ Visa المعلقة أو المستلمة من POS.", AccountingService.VisaReceivableAccountCodeKey, "1210000000", AccountType.Asset),
        new("Sales.Pos.Master", "مبيعات POS MasterCard", "POS MasterCard sales", "نقطة البيع", "مبالغ MasterCard المعلقة أو المستلمة من POS.", AccountingService.MasterReceivableAccountCodeKey, "1210000000", AccountType.Asset),
        new("Sales.Pos.Mobile", "مبيعات POS محفظة", "POS mobile-wallet sales", "نقطة البيع", "مبالغ المحافظ الإلكترونية من POS.", AccountingService.MobileWalletAccountCodeKey, "1190000000", AccountType.Asset),
        new("Sales.Pos.Bank", "مبيعات POS تحويل بنكي", "POS bank-transfer sales", "نقطة البيع", "التحويلات البنكية الناتجة عن POS.", AccountingService.BankAccountCodeKey, "1130000000", AccountType.Asset),
        new("Sales.Pos.Check", "مبيعات POS شيكات", "POS check sales", "نقطة البيع", "الشيكات المستلمة من POS.", AccountingService.ChecksInHandAccountCodeKey, "1180000000", AccountType.Asset),
        new("Payments.Master", "بطاقات MasterCard", "MasterCard receivable", "الفواتير والسندات", "مبالغ MasterCard خارج أو داخل POS حسب مصدر العملية.", AccountingService.MasterReceivableAccountCodeKey, "1210000000", AccountType.Asset),
        new("Sales.Revenue", "إيرادات المبيعات", "Sales revenue", "الفواتير وPOS", "حساب إيراد البيع.", AccountingService.SalesRevenueAccountCodeKey, "4110000000", AccountType.Revenue),
        new("Sales.Returns", "مرتجعات المبيعات", "Sales returns", "الفواتير وPOS", "حساب مردودات البيع.", AccountingService.SalesReturnsAccountCodeKey, "4120000000", AccountType.Revenue),
        new("Sales.Discount", "خصم المبيعات", "Sales discount", "الفواتير وPOS", "حساب خصومات المبيعات.", AccountingService.SalesDiscountAccountCodeKey, "4130000000", AccountType.Revenue),
        new("Purchases.Payable", "ذمم الموردين", "Supplier payables", "المشتريات", "الرصيد المستحق للموردين في الشراء الآجل.", AccountingService.AccountsPayableAccountCodeKey, "2110000000", AccountType.Liability),
        new("Purchases.Discount", "خصم المشتريات", "Purchase discount", "المشتريات", "الخصم المستخدم لتخفيض تكلفة الشراء.", AccountingService.PurchaseDiscountAccountCodeKey, "1200000000", AccountType.Asset),
        new("Inventory.Stock", "المخزون", "Inventory", "المخزون", "قيمة المخزون عند الشراء أو الحركة.", AccountingService.InventoryAccountCodeKey, "1150000000", AccountType.Asset),
        new("Inventory.Cogs", "تكلفة المبيعات", "Cost of goods sold", "الفواتير وPOS", "تكلفة البضاعة المباعة أو عكسها.", AccountingService.CostOfGoodsSoldAccountCodeKey, "5110000000", AccountType.Expense),
        new("Inventory.Gain", "أرباح فروقات المخزون", "Inventory gains", "التسويات", "الطرف الدائن عند زيادة المخزون بالتسوية.", AccountingService.StockGainAccountCodeKey, "4140000000", AccountType.Revenue),
        new("Inventory.Loss", "خسائر فروقات المخزون", "Inventory losses", "التسويات", "الطرف المدين عند نقصان المخزون بالتسوية أو التالف.", AccountingService.StockLossAccountCodeKey, "5120000000", AccountType.Expense),
        new("Inventory.InternalConsumption", "الاستهلاك الداخلي", "Internal consumption", "المخزون", "مصروف إخراج البضاعة للاستهلاك الداخلي.", AccountingService.InternalConsumptionAccountCodeKey, "5140000000", AccountType.Expense),
        new("Tax.Output", "ضريبة المخرجات", "Output tax", "الفواتير وPOS", "الضريبة المستحقة على المبيعات.", AccountingService.OutputTaxAccountCodeKey, "2120000000", AccountType.Liability),
        new("Tax.Input", "ضريبة المدخلات", "Input tax", "المشتريات", "الضريبة القابلة للخصم على المشتريات.", AccountingService.InputTaxAccountCodeKey, "1160000000", AccountType.Asset),
        new("Receivables.Customers", "ذمم العملاء", "Customer receivables", "الذمم والفواتير", "الرصيد المستحق من العميل عند البيع الآجل.", AccountingService.AccountsReceivableAccountCodeKey, "1140000000", AccountType.Asset),
        new("Receivables.Other", "ذمم مدينة أخرى", "Other receivables", "السندات والعمليات المالية", "الطرف المقابل لسند قبض أو حركة مدينة غير مرتبطة بعميل.", AccountingService.OtherReceivablesAccountCodeKey, "1170000000", AccountType.Asset),
        new("Checks.InHand", "شيكات برسم التحصيل", "Checks in hand", "السندات والفواتير", "الشيكات المستلمة من العملاء أو الموردين.", AccountingService.ChecksInHandAccountCodeKey, "1180000000", AccountType.Asset),
        new("Checks.Issued", "شيكات صادرة", "Issued checks payable", "السندات والمشتريات", "الالتزام الناتج عن دفع المورد بشيك.", AccountingService.IssuedChecksPayableAccountCodeKey, "2140000000", AccountType.Liability),
        new("Expenses.General", "المصروفات العامة", "General expenses", "السندات والمالية", "المصروفات العامة والسندات غير المرتبطة بمورد.", AccountingService.GeneralExpenseAccountCodeKey, "5130000000", AccountType.Expense),
        new("Payables.Other", "التزامات أخرى", "Other payables", "العمليات المالية", "التزامات غير مرتبطة مباشرة بمورد.", AccountingService.OtherPayablesAccountCodeKey, "2130000000", AccountType.Liability),
        new("Cashier.Opening", "مقابل افتتاح جلسة الكاشير", "Cashier session opening counterpart", "جلسات الكاشير", "الحساب المقابل عند افتتاح جلسة POS.", AccountingService.OtherPayablesAccountCodeKey, "2130000000", AccountType.Liability),
        new("Cashier.Closing", "مقابل إغلاق جلسة الكاشير", "Cashier session closing counterpart", "جلسات الكاشير", "الحساب المقابل عند إغلاق جلسة POS.", AccountingService.OtherPayablesAccountCodeKey, "2130000000", AccountType.Liability),
        new("Payroll.Expense", "مصروف الرواتب", "Payroll expense", "الرواتب", "مصروف الرواتب والضمان على المنشأة.", AccountingService.GeneralExpenseAccountCodeKey, "5130000000", AccountType.Expense),
        new("Payroll.Payable", "رواتب مستحقة", "Payroll payable", "الرواتب", "صافي الرواتب المستحقة للموظفين.", AccountingService.AccountsPayableAccountCodeKey, "2110000000", AccountType.Liability),
        new("Insurance.Receipt", "تحصيل شركات التأمين", "Insurance company receipt", "التأمين", "الحساب المقابل لتحصيل مستحقات شركة التأمين.", AccountingService.BankAccountCodeKey, "1130000000", AccountType.Asset),
        new("Insurance.Deduction", "خصم شركات التأمين", "Insurance company deduction", "التأمين", "الحساب المقابل لخصومات أو تسويات شركة التأمين.", AccountingService.SalesDiscountAccountCodeKey, "4130000000", AccountType.Revenue),
        new("Equity.OwnerFunding", "تمويل المالك", "Owner funding", "حقوق الملكية", "الحساب المقابل عند إدخال تمويل من المالك.", AccountingService.OwnerEquityAccountCodeKey, "3110000000", AccountType.Equity)
    ];

    public async Task<List<FiscalYear>> GetFiscalYearsAsync() => await _db.FiscalYears
        .AsNoTracking().OrderByDescending(x => x.StartDate).ToListAsync();

    public async Task<List<AccountingPostingMappingRow>> GetMappingsAsync(int? fiscalYearId)
    {
        var mappings = await _db.Set<AccountingPostingMapping>().AsNoTracking()
            .Include(x => x.Account)
            .Where(x => x.FiscalYearId == fiscalYearId)
            .ToDictionaryAsync(x => x.OperationKey, StringComparer.OrdinalIgnoreCase);

        var accounts = await _db.Accounts.AsNoTracking().Where(x => x.IsActive && x.IsPosting).ToDictionaryAsync(x => x.Id);
        var result = new List<AccountingPostingMappingRow>();
        foreach (var definition in Definitions)
        {
            if (mappings.TryGetValue(definition.Key, out var mapping) && accounts.TryGetValue(mapping.AccountId, out var mappedAccount))
            {
                result.Add(new(definition.Key, definition.ArabicName, definition.EnglishName, definition.Area, definition.Description, mappedAccount.Id,
                    mappedAccount.Code, mappedAccount.ArabicName ?? mappedAccount.Name, false));
                continue;
            }

            var fallback = await ResolveFallbackAccountAsync(definition);
            result.Add(new(definition.Key, definition.ArabicName, definition.EnglishName, definition.Area, definition.Description, fallback?.Id,
                fallback?.Code ?? string.Empty, fallback?.ArabicName ?? fallback?.Name ?? string.Empty, true));
        }
        return result;
    }

    public async Task<Result> SaveMappingsAsync(int? fiscalYearId, IReadOnlyDictionary<string, int> mappings)
    {
        if (fiscalYearId.HasValue && !await _db.FiscalYears.AnyAsync(x => x.Id == fiscalYearId.Value))
            return Result.Fail("Fiscal year was not found / السنة المالية غير موجودة.");

        var definitions = Definitions.ToDictionary(x => x.Key, StringComparer.OrdinalIgnoreCase);
        var accountIds = mappings.Values.Distinct().ToList();
        var accounts = await _db.Accounts.Where(x => accountIds.Contains(x.Id)).ToListAsync();
        if (accounts.Count != accountIds.Count || accounts.Any(x => !x.IsActive || !x.IsPosting))
            return Result.Fail("All selected accounts must be active posting accounts / يجب أن تكون الحسابات المختارة فعالة وقابلة للترحيل.");

        foreach (var pair in mappings)
        {
            if (!definitions.TryGetValue(pair.Key, out var definition))
                return Result.Fail($"Unknown accounting operation: {pair.Key}");
            var account = accounts.Single(x => x.Id == pair.Value);
            if (account.AccountType != definition.ExpectedAccountType)
                return Result.Fail($"Account type is invalid for {definition.EnglishName} / نوع الحساب غير مناسب للعملية.");
        }

        var existing = await _db.Set<AccountingPostingMapping>()
            .Where(x => x.FiscalYearId == fiscalYearId).ToListAsync();
        foreach (var pair in mappings)
        {
            var row = existing.FirstOrDefault(x => x.OperationKey == pair.Key);
            if (row == null)
            {
                _db.Add(new AccountingPostingMapping
                {
                    OperationKey = pair.Key, FiscalYearId = fiscalYearId, AccountId = pair.Value,
                    CreatedDate = DateTime.Now, UpdatedDate = DateTime.Now
                });
            }
            else
            {
                row.AccountId = pair.Value;
                row.UpdatedDate = DateTime.Now;
            }
        }

        await _db.SaveChangesAsync();
        ClearCache();
        return Result.Ok("Accounting operation mappings saved / تم حفظ ربط العمليات بالحسابات.");
    }

    public async Task<int> ResolveAccountIdAsync(string operationKey, string fallbackSettingKey, string fallbackCode, DateTime postingDate)
    {
        var fiscalYearId = await _db.FiscalYears.AsNoTracking()
            .Where(x => x.StartDate.Date <= postingDate.Date && x.EndDate.Date >= postingDate.Date)
            .Select(x => (int?)x.Id).FirstOrDefaultAsync();
        var cacheKey = $"{fiscalYearId?.ToString() ?? "global"}:{operationKey}";
        if (_cache.TryGetValue(cacheKey, out var cached))
            return cached;

        var mapped = await _db.Set<AccountingPostingMapping>().AsNoTracking()
            .Where(x => x.OperationKey == operationKey && (x.FiscalYearId == fiscalYearId || x.FiscalYearId == null))
            .OrderByDescending(x => x.FiscalYearId.HasValue)
            .Select(x => (int?)x.AccountId).FirstOrDefaultAsync();
        var accountId = mapped ?? await ResolveConfiguredAccountIdAsync(fallbackSettingKey, fallbackCode);
        _cache[cacheKey] = accountId;
        return accountId;
    }

    public void ClearCache() => _cache.Clear();

    private async Task<Account?> ResolveFallbackAccountAsync(AccountingPostingMappingDefinition definition)
    {
        var id = await ResolveConfiguredAccountIdAsync(definition.FallbackSettingKey, definition.FallbackCode);
        return await _db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
    }

    private async Task<int> ResolveConfiguredAccountIdAsync(string settingKey, string fallbackCode)
    {
        var configured = await _db.AppSettings.AsNoTracking().Where(x => x.Key == settingKey).Select(x => x.Value).FirstOrDefaultAsync();
        var code = string.IsNullOrWhiteSpace(configured) ? fallbackCode : configured.Trim();
        var accountId = await _db.Accounts.Where(x => (x.Code == code || x.AccountCode == code) && x.IsActive && x.IsPosting)
            .Select(x => (int?)x.Id).FirstOrDefaultAsync();
        if (!accountId.HasValue && !string.Equals(code, fallbackCode, StringComparison.OrdinalIgnoreCase))
        {
            accountId = await _db.Accounts.Where(x => (x.Code == fallbackCode || x.AccountCode == fallbackCode) && x.IsActive && x.IsPosting)
                .Select(x => (int?)x.Id).FirstOrDefaultAsync();
        }
        return accountId ?? throw new InvalidOperationException($"Accounting setup is incomplete. Account code '{code}' is missing.");
    }
}
