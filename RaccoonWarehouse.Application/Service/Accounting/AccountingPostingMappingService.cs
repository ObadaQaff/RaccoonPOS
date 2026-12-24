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
    AccountType ExpectedAccountType,
    bool AutomaticByDefault = false);   // true: no saved choice means "decide by payment method"

public sealed record AccountingPostingMappingRow(
    string Key,
    string ArabicName,
    string EnglishName,
    string Area,
    string Description,
    int? AccountId,
    string AccountCode,
    string AccountName,
    bool IsFallback,
    bool AllowsAutomatic = false);

public interface IAccountingPostingMappingService
{
    IReadOnlyList<AccountingPostingMappingDefinition> Definitions { get; }
    Task<List<FiscalYear>> GetFiscalYearsAsync();
    Task<List<AccountingPostingMappingRow>> GetMappingsAsync(int? fiscalYearId);
    Task<Result> SaveMappingsAsync(int? fiscalYearId, IReadOnlyDictionary<string, int> mappings);
    Task<int> ResolveAccountIdAsync(string operationKey, string fallbackSettingKey, string fallbackCode, DateTime postingDate);
    /// <summary>The account chosen in the settings for this date, or null when it was left automatic.</summary>
    Task<int?> GetChosenAccountIdAsync(string operationKey, DateTime postingDate);
    void ClearCache();
}

public sealed class AccountingPostingMappingService : IAccountingPostingMappingService
{
    /// <summary>Saved as this value in SaveMappingsAsync, an automatic operation has its choice removed.</summary>
    public const int AutomaticAccountId = 0;
    public const string InsuranceReceiptAccountKey = "Insurance.ReceiptAccount";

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
        new("Cashier.Opening", "مقابل افتتاح جلسة الصيدلي", "Pharmacist session opening counterpart", "جلسات الصيدلي", "الحساب المقابل عند افتتاح جلسة POS.", AccountingService.OtherPayablesAccountCodeKey, "2130000000", AccountType.Liability),
        new("Cashier.Closing", "مقابل إغلاق جلسة الصيدلي", "Pharmacist session closing counterpart", "جلسات الصيدلي", "الحساب المقابل عند إغلاق جلسة POS.", AccountingService.OtherPayablesAccountCodeKey, "2130000000", AccountType.Liability),
        new("Payroll.Expense", "مصروف الرواتب", "Payroll expense", "الرواتب", "مصروف الرواتب والضمان على المنشأة.", AccountingService.GeneralExpenseAccountCodeKey, "5130000000", AccountType.Expense),
        new("Payroll.Payable", "رواتب مستحقة", "Payroll payable", "الرواتب", "صافي الرواتب المستحقة للموظفين.", AccountingService.AccountsPayableAccountCodeKey, "2110000000", AccountType.Liability),
        new(InsuranceReceiptAccountKey, "صندوق قبض التأمين", "Insurance receipt account", "التأمين", "الحساب الذي يدخل إليه مبلغ سند قبض التأمين. (تلقائي) يعني حسب طريقة الدفع: النقدي إلى الصندوق والبطاقة إلى حسابها. الشيكات تبقى على شيكات برسم التحصيل.", AccountingService.BankAccountCodeKey, "1130000000", AccountType.Asset, true),
        new("Insurance.Deduction", "خصم شركات التأمين", "Insurance company deduction", "التأمين", "الحساب الذي تُسجل عليه المبالغ التي رفضتها شركة التأمين أو خصمتها من المطالبات.", AccountingService.SalesDiscountAccountCodeKey, "4130000000", AccountType.Revenue),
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
        // One query for all fallback settings; fallbacks are resolved in memory (was ~100 round trips).
        var settingKeys = Definitions.Select(x => x.FallbackSettingKey).Distinct().ToList();
        var settings = (await _db.AppSettings.AsNoTracking()
                .Where(x => settingKeys.Contains(x.Key))
                .Select(x => new { x.Key, x.Value })
                .ToListAsync())
            .GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => (string?)g.First().Value, StringComparer.OrdinalIgnoreCase);
        var result = new List<AccountingPostingMappingRow>();
        foreach (var definition in Definitions)
        {
            if (mappings.TryGetValue(definition.Key, out var mapping) && accounts.TryGetValue(mapping.AccountId, out var mappedAccount))
            {
                result.Add(new(definition.Key, definition.ArabicName, definition.EnglishName, definition.Area, definition.Description, mappedAccount.Id,
                    mappedAccount.Code, mappedAccount.ArabicName ?? mappedAccount.Name, false, definition.AutomaticByDefault));
                continue;
            }

            if (definition.AutomaticByDefault)
            {
                result.Add(new(definition.Key, definition.ArabicName, definition.EnglishName, definition.Area, definition.Description, null,
                    string.Empty, string.Empty, true, true));
                continue;
            }

            var fallback = ResolveFallbackAccount(definition, settings, accounts.Values);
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
        var automaticKeys = mappings.Where(x => x.Value == AutomaticAccountId
                && definitions.TryGetValue(x.Key, out var definition) && definition.AutomaticByDefault)
            .Select(x => x.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        mappings = mappings.Where(x => !automaticKeys.Contains(x.Key)).ToDictionary(x => x.Key, x => x.Value);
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
        _db.RemoveRange(existing.Where(x => automaticKeys.Contains(x.OperationKey)));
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

    // Not cached, so a change in the settings applies to the next receipt.
    public async Task<int?> GetChosenAccountIdAsync(string operationKey, DateTime postingDate)
    {
        var fiscalYearId = await _db.FiscalYears.AsNoTracking()
            .Where(x => x.StartDate.Date <= postingDate.Date && x.EndDate.Date >= postingDate.Date)
            .Select(x => (int?)x.Id).FirstOrDefaultAsync();
        return await _db.Set<AccountingPostingMapping>().AsNoTracking()
            .Where(x => x.OperationKey == operationKey && (x.FiscalYearId == fiscalYearId || x.FiscalYearId == null))
            .OrderByDescending(x => x.FiscalYearId.HasValue)
            .Select(x => (int?)x.AccountId).FirstOrDefaultAsync();
    }

    public void ClearCache() => _cache.Clear();

    // Same rule as ResolveConfiguredAccountIdAsync, in memory: configured code, else the default code.
    // A missing account shows as an empty choice instead of failing the whole screen.
    private static Account? ResolveFallbackAccount(
        AccountingPostingMappingDefinition definition,
        IReadOnlyDictionary<string, string?> settings,
        IEnumerable<Account> postingAccounts)
    {
        settings.TryGetValue(definition.FallbackSettingKey, out var configured);
        var code = string.IsNullOrWhiteSpace(configured) ? definition.FallbackCode : configured!.Trim();

        Account? Find(string accountCode) => postingAccounts
            .Where(x => x.Code == accountCode || x.AccountCode == accountCode)
            .OrderBy(x => x.Id)
            .FirstOrDefault();

        return Find(code) ?? (string.Equals(code, definition.FallbackCode, StringComparison.OrdinalIgnoreCase)
            ? null
            : Find(definition.FallbackCode));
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
