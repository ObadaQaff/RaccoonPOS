using RaccoonWarehouse.Application.Service.Insurance;
using AutoMapper;
using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Application.Service.Sales;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Core.Interface;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Accounting.Accounts;
using RaccoonWarehouse.Domain.Accounting.Accounts.DTOs;
using RaccoonWarehouse.Domain.Accounting.Enums;
using RaccoonWarehouse.Domain.Accounting.JournalEntries;
using RaccoonWarehouse.Domain.Accounting.JournalEntries.DTOs;
using RaccoonWarehouse.Domain.Accounting.TaxRates;
using RaccoonWarehouse.Domain.Checks;
using RaccoonWarehouse.Domain.Checks.DTOs;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.FinancialTransactions.DTOs;
using RaccoonWarehouse.Domain.InvoiceLines.DTOs;
using RaccoonWarehouse.Domain.Invoices.DTOs;
using RaccoonWarehouse.Domain.Invoices;
using RaccoonWarehouse.Domain.Reports.Accounting.Dtos;
using RaccoonWarehouse.Domain.Reports.Accounting.Filters;
using RaccoonWarehouse.Domain.Settings;
using RaccoonWarehouse.Domain.StockAdjustments.DTOs;
using RaccoonWarehouse.Domain.StockDocuments.DTOs;
using RaccoonWarehouse.Domain.Vouchers.DTOs;
using RaccoonWarehouse.Domain.Vouchers;
using RaccoonWarehouse.Domain.HR;
using RaccoonWarehouse.Domain.Users;
using System.Diagnostics;

namespace RaccoonWarehouse.Application.Service.Accounting
{
    public class AccountingService : IAccountingService
    {
        private sealed record PaymentAllocation(PaymentType PaymentType, decimal Share);

        public const string PostingLockDateKey = "AccountingPostingLockDate";
        public const string CashMainAccountCodeKey = "Accounting.AccountCode.CashMain";
        public const string BankAccountCodeKey = "Accounting.AccountCode.Bank";
        public const string VisaReceivableAccountCodeKey = "Accounting.AccountCode.VisaReceivable";
        public const string MasterReceivableAccountCodeKey = "Accounting.AccountCode.MasterReceivable";
        public const string MobileWalletAccountCodeKey = "Accounting.AccountCode.MobileWallet";
        public const string AccountsReceivableAccountCodeKey = "Accounting.AccountCode.AccountsReceivable";
        public const string InputTaxAccountCodeKey = "Accounting.AccountCode.InputTax";
        public const string InventoryAccountCodeKey = "Accounting.AccountCode.Inventory";
        public const string ChecksInHandAccountCodeKey = "Accounting.AccountCode.ChecksInHand";
        public const string IssuedChecksPayableAccountCodeKey = "Accounting.AccountCode.IssuedChecksPayable";
        public const string ChecksUnderCollectionAccountCodeKey = "Accounting.AccountCode.ChecksUnderCollection";
        public const string OtherReceivablesAccountCodeKey = "Accounting.AccountCode.OtherReceivables";
        public const string OwnerEquityAccountCodeKey = "Accounting.AccountCode.OwnerEquity";
        public const string OpeningBalanceReferenceType = "OpeningBalance";
        public const string AccountsPayableAccountCodeKey = "Accounting.AccountCode.AccountsPayable";
        public const string OutputTaxAccountCodeKey = "Accounting.AccountCode.OutputTax";
        public const string OtherPayablesAccountCodeKey = "Accounting.AccountCode.OtherPayables";
        public const string SalesRevenueAccountCodeKey = "Accounting.AccountCode.SalesRevenue";
        public const string SalesReturnsAccountCodeKey = "Accounting.AccountCode.SalesReturns";
        public const string SalesDiscountAccountCodeKey = "Accounting.AccountCode.SalesDiscount";
        public const string PurchaseDiscountAccountCodeKey = "Accounting.AccountCode.PurchaseDiscount";
        public const string StockGainAccountCodeKey = "Accounting.AccountCode.StockGain";
        public const string CostOfGoodsSoldAccountCodeKey = "Accounting.AccountCode.Cogs";
        public const string GeneralExpenseAccountCodeKey = "Accounting.AccountCode.GeneralExpense";
        public const string StockLossAccountCodeKey = "Accounting.AccountCode.StockLoss";
        public const string PosCashAccountCodeKey = "Accounting.AccountCode.PosCash";
        public const string InternalConsumptionAccountCodeKey = "Accounting.AccountCode.InternalConsumption";

        private readonly ApplicationDbContext _context;
        private readonly IUOW _uow;
        private readonly IMapper _mapper;
        private readonly ICurrencyService _currencyService;
        private readonly IAccountingPostingMappingService _postingMappings;

        public AccountingService(ApplicationDbContext context, IUOW uow, IMapper mapper, ICurrencyService currencyService)
            : this(context, uow, mapper, currencyService, new AccountingPostingMappingService(context))
        {
        }

        public AccountingService(ApplicationDbContext context, IUOW uow, IMapper mapper, ICurrencyService currencyService,
            IAccountingPostingMappingService postingMappings)
        {
            _context = context;
            _uow = uow;
            _mapper = mapper;
            _currencyService = currencyService;
            _postingMappings = postingMappings;
        }

        public async Task<Result<AccountWriteDto>> CreateAccountAsync(AccountWriteDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.Code) || string.IsNullOrWhiteSpace(dto.Name))
            {
                return Result<AccountWriteDto>.Fail("Account code and name are required.");
            }

            var codeExists = await _uow.Accounts.GetAllAsQueryable()
                .AnyAsync(x => x.Code == dto.Code && x.Id != dto.Id);
            if (codeExists)
            {
                return Result<AccountWriteDto>.Fail("Account code already exists.");
            }

            if (dto.ParentAccountId.HasValue)
            {
                var parent = await _uow.Accounts.GetByIdAsync(dto.ParentAccountId.Value);
                if (parent == null)
                {
                    return Result<AccountWriteDto>.Fail("Parent account was not found.");
                }
            }

            var account = _mapper.Map<Account>(dto);
            var now = GetJordanNow();
            account.CreatedDate = now;
            account.UpdatedDate = now;

            await _uow.Accounts.AddAsync(account);
            await _uow.CommitAsync();

            return Result<AccountWriteDto>.Ok(_mapper.Map<AccountWriteDto>(account), "Account created successfully.");
        }

        public async Task<Result<List<AccountReadDto>>> GetAccountsAsync(bool activeOnly = true)
        {
            var query = _uow.Accounts.GetAllAsQueryable()
                .Include(x => x.ParentAccount)
                .AsNoTracking();

            if (activeOnly)
            {
                query = query.Where(x => x.IsActive);
            }

            var accounts = await query.OrderBy(x => x.Code).ToListAsync();
            return Result<List<AccountReadDto>>.Ok(_mapper.Map<List<AccountReadDto>>(accounts));
        }

        public async Task<Result<JournalEntryReadDto>> PostJournalEntryAsync(JournalEntryWriteDto dto)
        {
            var totalTiming = Stopwatch.StartNew();
            var stepTiming = Stopwatch.StartNew();
            if (dto.Lines == null || dto.Lines.Count < 2)
            {
                return Result<JournalEntryReadDto>.Fail("Journal entry must contain at least two lines.");
            }

            var effectiveLines = dto.Lines
                .Where(x => x.Debit > 0 || x.Credit > 0)
                .ToList();

            if (effectiveLines.Count < 2)
            {
                return Result<JournalEntryReadDto>.Fail("Journal entry must contain at least two non-zero lines.");
            }

            if (effectiveLines.Any(x => x.Debit > 0 && x.Credit > 0))
            {
                return Result<JournalEntryReadDto>.Fail("A journal line cannot contain both debit and credit values.");
            }

            var totalDebit = effectiveLines.Sum(x => x.Debit);
            var totalCredit = effectiveLines.Sum(x => x.Credit);
            // Balanced to the fils (3 decimals), not to 2 decimals.
            if (totalDebit <= 0 || totalCredit <= 0 || Math.Round(totalDebit - totalCredit, 3) != 0m)
            {
                return Result<JournalEntryReadDto>.Fail($"القيد غير متوازن: المدين {totalDebit:N3} والدائن {totalCredit:N3}.");
            }

            var accountIds = effectiveLines.Select(x => x.AccountId).Distinct().ToList();
            var accounts = await _uow.Accounts.GetAllAsQueryable()
                .Where(x => accountIds.Contains(x.Id))
                .ToListAsync();

            if (accounts.Count != accountIds.Count)
            {
                return Result<JournalEntryReadDto>.Fail("One or more accounts do not exist.");
            }

            if (accounts.Any(x => !x.IsPosting || !x.IsActive))
            {
                return Result<JournalEntryReadDto>.Fail("Journal lines must use active posting accounts only.");
            }

            // Manual entries (no source document): respect AllowManualEntry and require a party on AR/AP lines.
            // System postings (invoices, vouchers, stock, ...) are not affected.
            var isManualEntry = string.IsNullOrWhiteSpace(dto.ReferenceType);
            var isOpeningEntry = string.Equals(dto.ReferenceType, OpeningBalanceReferenceType, StringComparison.OrdinalIgnoreCase);
            if (isManualEntry)
            {
                var blocked = accounts.Where(x => !x.AllowManualEntry).ToList();
                if (blocked.Count > 0)
                {
                    return Result<JournalEntryReadDto>.Fail(
                        "الحسابات التالية لا تقبل قيوداً يدوية: " + string.Join("، ", blocked.Select(x => $"{x.Code} - {x.Name}")));
                }
            }

            // Manual and opening-balance entries must name the customer/supplier on AR/AP lines.
            if (isManualEntry || isOpeningEntry)
            {
                var receivableId = await PartyLedgerMovements.GetControlAccountIdAsync(_context, UserRole.Customer);
                var payableId = await PartyLedgerMovements.GetControlAccountIdAsync(_context, UserRole.Supplier);
                var missingParty = effectiveLines.FirstOrDefault(x =>
                    (x.AccountId == receivableId || x.AccountId == payableId)
                    && x.PartyUserId == null && x.CustomerId == null && x.SupplierId == null);
                if (missingParty != null)
                {
                    var partyAccount = accounts.First(x => x.Id == missingParty.AccountId);
                    return Result<JournalEntryReadDto>.Fail($"اختر العميل/المورد لسطر حساب الذمم {partyAccount.Code} - {partyAccount.Name}.");
                }
            }

            var now = GetJordanNow();
            var entryDate = dto.EntryDate == default ? now : dto.EntryDate;
            var postingLockDate = await GetPostingLockDateAsync();
            if (postingLockDate.HasValue && entryDate.Date <= postingLockDate.Value.Date)
            {
                return Result<JournalEntryReadDto>.Fail($"Posting is locked through {postingLockDate:yyyy-MM-dd}.");
            }

            var fiscal = await ResolveFiscalPeriodAsync(entryDate);
            if (fiscal.Error != null)
            {
                return Result<JournalEntryReadDto>.Fail(fiscal.Error);
            }

            var taxRateIds = effectiveLines
                .Where(x => x.TaxRateId.HasValue)
                .Select(x => x.TaxRateId!.Value)
                .Distinct()
                .ToList();

            var taxRates = taxRateIds.Count == 0
                ? new Dictionary<int, TaxRate>()
                : await _context.TaxRates
                    .Where(x => taxRateIds.Contains(x.Id) && x.IsActive)
                    .ToDictionaryAsync(x => x.Id);

            if (taxRateIds.Count > 0 && taxRates.Count != taxRateIds.Count)
            {
                return Result<JournalEntryReadDto>.Fail("One or more tax rates were not found or inactive.");
            }

            // Automatic entry of a document that belongs to a warehouse: its revenue and expense lines
            // take the cost center of that warehouse. Manual entries are not touched.
            int? warehouseCostCenterId = null;
            if (!isManualEntry && dto.SourceWarehouseId is int sourceWarehouseId)
            {
                warehouseCostCenterId = await ResolveWarehouseCostCenterIdAsync(sourceWarehouseId);
                if (warehouseCostCenterId.HasValue)
                {
                    var profitAndLossAccountIds = accounts
                        .Where(x => x.AccountType is AccountType.Revenue or AccountType.Expense)
                        .Select(x => x.Id)
                        .ToHashSet();
                    foreach (var line in effectiveLines)
                    {
                        if (!line.CostCenterId.HasValue && profitAndLossAccountIds.Contains(line.AccountId))
                            line.CostCenterId = warehouseCostCenterId;
                    }
                }
            }

            var costCenterIds = effectiveLines
                .Where(x => x.CostCenterId.HasValue)
                .Select(x => x.CostCenterId!.Value)
                .Distinct()
                .ToList();
            if (costCenterIds.Count > 0)
            {
                var activeCostCenterIds = await _context.CostCenters
                    .Where(x => costCenterIds.Contains(x.Id) && x.IsActive)
                    .Select(x => x.Id)
                    .ToListAsync();
                if (activeCostCenterIds.Count != costCenterIds.Count)
                {
                    // The warehouse's own center was stopped or deleted a moment ago: its lines are posted
                    // without a center, so the document is never blocked. Any other missing center is rejected as before.
                    var onlyWarehouseCenterIsMissing = warehouseCostCenterId.HasValue
                        && !activeCostCenterIds.Contains(warehouseCostCenterId.Value)
                        && activeCostCenterIds.Count == costCenterIds.Count - 1;
                    if (!onlyWarehouseCenterIsMissing)
                        return Result<JournalEntryReadDto>.Fail("مركز التكلفة غير موجود أو موقوف.");

                    foreach (var line in effectiveLines)
                    {
                        if (line.CostCenterId == warehouseCostCenterId)
                            line.CostCenterId = null;
                    }
                }
            }

            LogAccountingTiming("journal validation and account loading", totalTiming, stepTiming);

            var entry = new JournalEntry
            {
                // Assigned just before saving, once every validation has passed (avoids burning numbers).
                EntryNumber = string.Empty,
                EntryDate = entryDate,
                Description = AccountingTextLocalizer.ToArabic(dto.Description),
                Status = JournalEntryStatus.Posted,
                ReferenceType = dto.ReferenceType,
                ReferenceId = dto.ReferenceId,
                FiscalYearId = fiscal.YearId,
                AccountingPeriodId = fiscal.PeriodId,
                CreatedDate = now,
                UpdatedDate = now,
                Lines = new List<JournalEntryLine>()
            };

            foreach (var line in effectiveLines)
            {
                decimal debit = line.Debit;
                decimal credit = line.Credit;
                decimal? fxRate = null;
                decimal? foreignAmount = null;

                if (line.CurrencyId.HasValue)
                {
                    fxRate = line.ExchangeRate.HasValue && line.ExchangeRate.Value > 0
                        ? line.ExchangeRate.Value
                        : await _currencyService.GetRateAsync(line.CurrencyId.Value, entryDate);

                    foreignAmount = line.ForeignAmount ?? (line.Debit != 0m ? line.Debit : line.Credit);
                    var convertedAmount = Math.Round(foreignAmount.Value * fxRate.Value, 3, MidpointRounding.AwayFromZero);
                    debit = line.Debit != 0m ? convertedAmount : 0m;
                    credit = line.Credit != 0m ? convertedAmount : 0m;
                }

                entry.Lines.Add(new JournalEntryLine
                {
                    AccountId = line.AccountId,
                    LineNumber = entry.Lines.Count + 1,
                    PartyUserId = line.PartyUserId,
                    CustomerId = line.CustomerId,
                    SupplierId = line.SupplierId,
                    Debit = debit,
                    Credit = credit,
                    CostCenterId = line.CostCenterId,
                    TaxRateId = line.TaxRateId,
                    TaxAmount = line.TaxAmount,
                    CurrencyId = line.CurrencyId,
                    ForeignAmount = foreignAmount,
                    ExchangeRate = fxRate,
                    Description = AccountingTextLocalizer.ToArabic(line.Description),
                    CreatedDate = now,
                    UpdatedDate = now
                });

                if (line.TaxRateId.HasValue)
                {
                    var taxRate = taxRates[line.TaxRateId.Value];
                    var taxAmount = line.TaxAmount ?? 0m;
                    if (taxAmount < 0)
                    {
                        return Result<JournalEntryReadDto>.Fail("Tax amount cannot be negative.");
                    }

                    if (taxAmount > 0)
                    {
                        entry.Lines.Add(new JournalEntryLine
                        {
                            AccountId = taxRate.TaxAccountId,
                            LineNumber = entry.Lines.Count + 1,
                            Debit = debit > 0 ? taxAmount : 0m,
                            Credit = credit > 0 ? taxAmount : 0m,
                            CostCenterId = line.CostCenterId,
                            TaxRateId = line.TaxRateId,
                            TaxAmount = taxAmount,
                            CurrencyId = line.CurrencyId,
                            ForeignAmount = line.ForeignAmount,
                            ExchangeRate = line.ExchangeRate,
                            Description = $"Tax - {line.Description}",
                            CreatedDate = now,
                            UpdatedDate = now
                        });
                    }
                }
            }

            LogAccountingTiming("journal line construction", totalTiming, stepTiming);

            // Re-check the final entry (after tax lines and currency conversion) before saving.
            var finalDebit = entry.Lines.Sum(x => x.Debit);
            var finalCredit = entry.Lines.Sum(x => x.Credit);
            if (Math.Round(finalDebit - finalCredit, 3) != 0m)
            {
                return Result<JournalEntryReadDto>.Fail(
                    $"القيد غير متوازن بعد احتساب الضريبة/العملة: المدين {finalDebit:N3} والدائن {finalCredit:N3}.");
            }

            entry.EntryNumber = string.IsNullOrWhiteSpace(dto.EntryNumber)
                ? await NextEntryNumberAsync(entryDate)
                : dto.EntryNumber;

            await _uow.JournalEntries.AddAsync(entry);
            await _uow.CommitAsync();
            LogAccountingTiming("journal database save", totalTiming, stepTiming);

            var savedEntry = await _uow.JournalEntries.GetAllAsQueryable()
                .Include(x => x.Lines)
                .ThenInclude(x => x.Account)
                .AsNoTracking()
                .FirstAsync(x => x.Id == entry.Id);
            LogAccountingTiming("journal reload", totalTiming, stepTiming);

            var result = _mapper.Map<JournalEntryReadDto>(savedEntry);
            result.TotalDebit = savedEntry.Lines.Sum(x => x.Debit);
            result.TotalCredit = savedEntry.Lines.Sum(x => x.Credit);
            return Result<JournalEntryReadDto>.Ok(result, "Journal entry posted successfully.");
        }

        public async Task<Result<JournalEntryReadDto>> PostPayrollEntryAsync(PayrollPeriod payrollPeriod)
        {
            if (payrollPeriod.Id <= 0)
                return Result<JournalEntryReadDto>.Fail("Payroll period id is required.");
            if (await TryGetExistingEntryAsync("Payroll", payrollPeriod.Id) is { } existing)
                return Result<JournalEntryReadDto>.Ok(existing, "Payroll journal entry already exists.");

            var payrollRows = payrollPeriod.Payrolls?.ToList() ?? new List<EmployeePayroll>();
            if (payrollRows.Count == 0)
                return Result<JournalEntryReadDto>.Fail("Payroll period has no employee rows.");
            if (payrollRows.Any(x => x.NetAmount < 0 || x.GrossAmount < 0 || x.EmployeeSocialSecurity < 0 || x.EmployerSocialSecurity < 0 || x.Deductions < 0))
                return Result<JournalEntryReadDto>.Fail("Payroll contains invalid negative amounts.");

            var grossBeforeEmployer = payrollRows.Sum(x => x.GrossAmount - x.UnpaidAbsence);
            var employerSocialSecurity = payrollRows.Sum(x => x.EmployerSocialSecurity);
            var netPayable = payrollRows.Sum(x => x.NetAmount);
            var employeeSocialSecurity = payrollRows.Sum(x => x.EmployeeSocialSecurity);
            var deductions = payrollRows.Sum(x => x.Deductions);
            var expense = grossBeforeEmployer + employerSocialSecurity;
            if (expense <= 0 || netPayable + employeeSocialSecurity + employerSocialSecurity + deductions <= 0)
                return Result<JournalEntryReadDto>.Fail("Payroll amount must be greater than zero.");

            var salaryExpenseId = await ResolveOperationAccountIdAsync("Payroll.Expense", GeneralExpenseAccountCodeKey, "5130000000", payrollPeriod.PeriodMonth);
            var salaryPayableId = await ResolveOperationAccountIdAsync("Payroll.Payable", AccountsPayableAccountCodeKey, "2110000000", payrollPeriod.PeriodMonth);
            var otherPayablesId = await ResolveSystemAccountIdAsync(OtherPayablesAccountCodeKey, "2130000000");
            var lines = new List<JournalEntryLineWriteDto>
            {
                new() { AccountId = salaryExpenseId, Debit = expense, Description = $"رواتب شهر {payrollPeriod.PeriodMonth:yyyy-MM}" },
                new() { AccountId = salaryPayableId, Credit = netPayable, Description = "صافي رواتب مستحقة للموظفين" }
            };
            if (employeeSocialSecurity + employerSocialSecurity > 0)
                lines.Add(new JournalEntryLineWriteDto { AccountId = otherPayablesId, Credit = employeeSocialSecurity + employerSocialSecurity, Description = "ضمان اجتماعي مستحق" });
            if (deductions > 0)
                lines.Add(new JournalEntryLineWriteDto { AccountId = otherPayablesId, Credit = deductions, Description = "خصومات رواتب مستحقة" });

            return await PostJournalEntryAsync(new JournalEntryWriteDto
            {
                EntryDate = DateTime.Now,
                Description = $"قيد رواتب شهر {payrollPeriod.PeriodMonth:yyyy-MM} / Payroll journal {payrollPeriod.PeriodMonth:yyyy-MM}",
                ReferenceType = "Payroll",
                ReferenceId = payrollPeriod.Id,
                Lines = lines
            });
        }

        public async Task<DateTime?> GetPostingLockDateAsync()
        {
            var value = await _context.AppSettings
                .AsNoTracking()
                .Where(x => x.Key == PostingLockDateKey)
                .Select(x => x.Value)
                .FirstOrDefaultAsync();

            return DateTime.TryParse(value, out var parsed) ? parsed.Date : null;
        }

        public async Task<Result<DateTime?>> SetPostingLockDateAsync(DateTime? lockDate)
        {
            var setting = await _context.AppSettings.FirstOrDefaultAsync(x => x.Key == PostingLockDateKey);
            var now = GetJordanNow();

            if (setting == null)
            {
                setting = new AppSetting
                {
                    Key = PostingLockDateKey,
                    Description = "Prevents posting accounting entries on or before this date.",
                    CreatedDate = now,
                    UpdatedDate = now
                };
                _context.AppSettings.Add(setting);
            }

            setting.Value = lockDate?.Date.ToString("yyyy-MM-dd");
            setting.UpdatedDate = now;
            await _context.SaveChangesAsync();

            return Result<DateTime?>.Ok(lockDate?.Date, lockDate.HasValue
                ? $"Posting lock date updated to {lockDate:yyyy-MM-dd}."
                : "Posting lock date cleared.");
        }

        public async Task EnsureDefaultAccountsAsync()
        {
            await EnsureStandardDefaultAccountsAsync();
            await CleanupLegacyAccountChartAsync();
            return;

            var now = GetJordanNow();
            var defaults = new[]
            {
                new { Code = "1", ParentCode = (string?)null, Name = "الأصول", EnglishName = "Assets", Description = "الحساب الرئيسي للأصول", AccountType = AccountType.Asset, NormalBalanceType = NormalBalanceType.Debit, Level = 1, IsPosting = false, AllowManualEntry = false },
                new { Code = "11", ParentCode = (string?)"1", Name = "الأصول المتداولة", EnglishName = "Current Assets", Description = "الأصول المتداولة", AccountType = AccountType.Asset, NormalBalanceType = NormalBalanceType.Debit, Level = 2, IsPosting = false, AllowManualEntry = false },
                new { Code = "1101", ParentCode = (string?)"11", Name = "الصندوق الرئيسي", EnglishName = "Main Cash", Description = "الصندوق الرئيسي للمنشأة", AccountType = AccountType.Asset, NormalBalanceType = NormalBalanceType.Debit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "1102", ParentCode = (string?)"11", Name = "صندوق نقطة البيع", EnglishName = "POS Cash", Description = "صندوق نقطة البيع", AccountType = AccountType.Asset, NormalBalanceType = NormalBalanceType.Debit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "1103", ParentCode = (string?)"11", Name = "البنك", EnglishName = "Bank", Description = "الحسابات البنكية", AccountType = AccountType.Asset, NormalBalanceType = NormalBalanceType.Debit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "1104", ParentCode = (string?)"11", Name = "الذمم المدينة - الزبائن", EnglishName = "Accounts Receivable - Customers", Description = "ذمم الزبائن", AccountType = AccountType.Asset, NormalBalanceType = NormalBalanceType.Debit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "1105", ParentCode = (string?)"11", Name = "المخزون", EnglishName = "Inventory", Description = "قيمة المخزون", AccountType = AccountType.Asset, NormalBalanceType = NormalBalanceType.Debit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "1106", ParentCode = (string?)"11", Name = "ضريبة المدخلات", EnglishName = "Input Tax", Description = "ضريبة مدخلات المشتريات", AccountType = AccountType.Asset, NormalBalanceType = NormalBalanceType.Debit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "1107", ParentCode = (string?)"11", Name = "ذمم مدينة أخرى", EnglishName = "Other Receivables", Description = "ذمم مدينة أخرى", AccountType = AccountType.Asset, NormalBalanceType = NormalBalanceType.Debit, Level = 3, IsPosting = true, AllowManualEntry = true },

                new { Code = "2", ParentCode = (string?)null, Name = "الالتزامات", EnglishName = "Liabilities", Description = "الحساب الرئيسي للالتزامات", AccountType = AccountType.Liability, NormalBalanceType = NormalBalanceType.Credit, Level = 1, IsPosting = false, AllowManualEntry = false },
                new { Code = "21", ParentCode = (string?)"2", Name = "الالتزامات المتداولة", EnglishName = "Current Liabilities", Description = "الالتزامات المتداولة", AccountType = AccountType.Liability, NormalBalanceType = NormalBalanceType.Credit, Level = 2, IsPosting = false, AllowManualEntry = false },
                new { Code = "2101", ParentCode = (string?)"21", Name = "الذمم الدائنة - الموردين", EnglishName = "Accounts Payable - Suppliers", Description = "ذمم الموردين", AccountType = AccountType.Liability, NormalBalanceType = NormalBalanceType.Credit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "2102", ParentCode = (string?)"21", Name = "ضريبة مستحقة", EnglishName = "Output Tax", Description = "ضريبة مستحقة على المبيعات", AccountType = AccountType.Liability, NormalBalanceType = NormalBalanceType.Credit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "2103", ParentCode = (string?)"21", Name = "ذمم دائنة أخرى", EnglishName = "Other Payables", Description = "ذمم دائنة أخرى", AccountType = AccountType.Liability, NormalBalanceType = NormalBalanceType.Credit, Level = 3, IsPosting = true, AllowManualEntry = true },

                new { Code = "3", ParentCode = (string?)null, Name = "حقوق الملكية", EnglishName = "Equity", Description = "الحساب الرئيسي لحقوق الملكية", AccountType = AccountType.Equity, NormalBalanceType = NormalBalanceType.Credit, Level = 1, IsPosting = false, AllowManualEntry = false },
                new { Code = "31", ParentCode = (string?)"3", Name = "حقوق الملكية", EnglishName = "Owner Equity", Description = "مجموعة حقوق الملكية", AccountType = AccountType.Equity, NormalBalanceType = NormalBalanceType.Credit, Level = 2, IsPosting = false, AllowManualEntry = false },
                new { Code = "3101", ParentCode = (string?)"31", Name = "رأس المال", EnglishName = "Capital", Description = "رأس مال المنشأة", AccountType = AccountType.Equity, NormalBalanceType = NormalBalanceType.Credit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "3102", ParentCode = (string?)"31", Name = "الأرباح المحتجزة", EnglishName = "Retained Earnings", Description = "الأرباح المرحلة", AccountType = AccountType.Equity, NormalBalanceType = NormalBalanceType.Credit, Level = 3, IsPosting = true, AllowManualEntry = true },

                new { Code = "4", ParentCode = (string?)null, Name = "الإيرادات", EnglishName = "Revenue", Description = "الحساب الرئيسي للإيرادات", AccountType = AccountType.Revenue, NormalBalanceType = NormalBalanceType.Credit, Level = 1, IsPosting = false, AllowManualEntry = false },
                new { Code = "41", ParentCode = (string?)"4", Name = "إيرادات التشغيل", EnglishName = "Operating Revenue", Description = "إيرادات النشاط", AccountType = AccountType.Revenue, NormalBalanceType = NormalBalanceType.Credit, Level = 2, IsPosting = false, AllowManualEntry = false },
                new { Code = "4101", ParentCode = (string?)"41", Name = "المبيعات", EnglishName = "Sales", Description = "إيراد المبيعات", AccountType = AccountType.Revenue, NormalBalanceType = NormalBalanceType.Credit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "4102", ParentCode = (string?)"41", Name = "مردودات المبيعات", EnglishName = "Sales Returns", Description = "مردودات المبيعات", AccountType = AccountType.Revenue, NormalBalanceType = NormalBalanceType.Debit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "4103", ParentCode = (string?)"41", Name = "خصومات المبيعات", EnglishName = "Sales Discounts", Description = "خصومات المبيعات", AccountType = AccountType.Revenue, NormalBalanceType = NormalBalanceType.Debit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "4104", ParentCode = (string?)"41", Name = "أرباح تسويات المخزون", EnglishName = "Inventory Adjustment Gains", Description = "أرباح تسويات المخزون", AccountType = AccountType.Revenue, NormalBalanceType = NormalBalanceType.Credit, Level = 3, IsPosting = true, AllowManualEntry = true },

                new { Code = "5", ParentCode = (string?)null, Name = "تكلفة المبيعات", EnglishName = "Cost of Goods Sold", Description = "الحساب الرئيسي لتكلفة المبيعات", AccountType = AccountType.Expense, NormalBalanceType = NormalBalanceType.Debit, Level = 1, IsPosting = false, AllowManualEntry = false },
                new { Code = "51", ParentCode = (string?)"5", Name = "تكلفة المبيعات", EnglishName = "Cost of Sales", Description = "مجموعة تكلفة المبيعات", AccountType = AccountType.Expense, NormalBalanceType = NormalBalanceType.Debit, Level = 2, IsPosting = false, AllowManualEntry = false },
                new { Code = "5101", ParentCode = (string?)"51", Name = "تكلفة البضاعة المباعة", EnglishName = "Cost of Goods Sold", Description = "تكلفة البضاعة المباعة", AccountType = AccountType.Expense, NormalBalanceType = NormalBalanceType.Debit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "5102", ParentCode = (string?)"51", Name = "خسائر التالف", EnglishName = "Damaged Stock Loss", Description = "خسائر التالف والمخزون الهالك", AccountType = AccountType.Expense, NormalBalanceType = NormalBalanceType.Debit, Level = 3, IsPosting = true, AllowManualEntry = true },

                new { Code = "6", ParentCode = (string?)null, Name = "المصروفات", EnglishName = "Expenses", Description = "الحساب الرئيسي للمصروفات", AccountType = AccountType.Expense, NormalBalanceType = NormalBalanceType.Debit, Level = 1, IsPosting = false, AllowManualEntry = false },
                new { Code = "61", ParentCode = (string?)"6", Name = "المصروفات التشغيلية", EnglishName = "Operating Expenses", Description = "مجموعة المصروفات التشغيلية", AccountType = AccountType.Expense, NormalBalanceType = NormalBalanceType.Debit, Level = 2, IsPosting = false, AllowManualEntry = false },
                new { Code = "6101", ParentCode = (string?)"61", Name = "المصروفات العامة", EnglishName = "General Expenses", Description = "المصروفات العامة", AccountType = AccountType.Expense, NormalBalanceType = NormalBalanceType.Debit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "6102", ParentCode = (string?)"61", Name = "استهلاك داخلي", EnglishName = "Internal Consumption", Description = "استهلاك داخلي للمخزون", AccountType = AccountType.Expense, NormalBalanceType = NormalBalanceType.Debit, Level = 3, IsPosting = true, AllowManualEntry = true }
            };

            var accountsByCode = await _uow.Accounts.GetAllAsQueryable()
                .ToDictionaryAsync(x => x.Code);

            foreach (var item in defaults)
            {
                if (!accountsByCode.TryGetValue(item.Code, out var account))
                {
                    account = new Account
                    {
                        Code = item.Code,
                        CreatedDate = now
                    };

                    await _uow.Accounts.AddAsync(account);
                    accountsByCode[item.Code] = account;
                }

                account.Name = item.Name;
                account.ArabicName = item.Name;
                account.EnglishName = item.EnglishName;
                account.Description = item.Description;
                account.AccountType = item.AccountType;
                account.NormalBalanceType = item.NormalBalanceType;
                account.IsPosting = item.IsPosting;
                account.IsActive = true;
                account.IsSystemGenerated = true;
                account.AllowManualEntry = item.AllowManualEntry;
                account.Level = item.Level;
                account.ParentAccount = item.ParentCode is null ? null : accountsByCode[item.ParentCode];
                account.UpdatedDate = now;
            }

            await _uow.CommitAsync();
            await EnsureDefaultAccountSettingsAsync(now);
        }

        public async Task<Result<JournalEntryReadDto>> PostInvoiceEntryAsync(InvoiceWriteDto invoice)
        {
            var totalTiming = Stopwatch.StartNew();
            var stepTiming = Stopwatch.StartNew();
            if (invoice.Id <= 0)
                return Result<JournalEntryReadDto>.Fail("Invoice id is required.");

            if (invoice.Status is InvoiceStatus.OnHold
                or InvoiceStatus.Draft
                or InvoiceStatus.Cancelled
                or InvoiceStatus.Unknown
                or InvoiceStatus.InProcess)
                return Result<JournalEntryReadDto>.Ok(new JournalEntryReadDto(), "Invoice is not in a postable status.");

            if (await TryGetExistingEntryAsync("Invoice", invoice.Id) is { } existing)
                return Result<JournalEntryReadDto>.Ok(existing, "Journal entry already exists for this invoice.");

            var lines = new List<JournalEntryLineWriteDto>();
            var entryDate = invoice.CreatedDate == default ? GetJordanNow() : invoice.CreatedDate;
            var accountIds = await ResolveInvoiceAccountIdsAsync(invoice);
            var paymentAllocations = GetPaymentAllocations(invoice);
            int? insurerAccountId = null;
            // A return of an insurance sale carries the company too, so its share is taken off the same receivable.
            if ((invoice.IsInsuranceSale || invoice.InvoiceType == InvoiceType.Return) && invoice.InsuranceCompanyId.HasValue
                && paymentAllocations.Any(x => x.PaymentType == PaymentType.InsuranceReceivable))
                insurerAccountId = await new PosInsuranceBillingService(_context)
                    .EnsureReceivableAccountAsync(invoice.InsuranceCompanyId.Value);
            var isPurchaseSide = invoice.InvoiceType is InvoiceType.Purchase or InvoiceType.PurchaseReturn;
            var usePosCash = invoice.IsPOS == true || invoice.CashierSessionId.HasValue;
            void AddSettlementDebit(decimal amount, string description)
            {
                var allocatedAmounts = AllocateSettlementAmount(amount, paymentAllocations);
                for (var index = 0; index < paymentAllocations.Count; index++)
                {
                    var payment = paymentAllocations[index];
                    var accountId = payment.PaymentType == PaymentType.InsuranceReceivable
                        ? insurerAccountId ?? throw new InvalidOperationException("Insurance receivable needs a company.")
                        : accountIds[GetSettlementAccountCodeKey(payment.PaymentType, isPurchaseSide, usePosCash)];
                    AddDebit(lines, accountId, allocatedAmounts[index], description,
                        customerId: payment.PaymentType == PaymentType.Credit && !isPurchaseSide ? invoice.CustomerId : null,
                        supplierId: payment.PaymentType == PaymentType.Credit && isPurchaseSide ? invoice.SupplierId : null);
                }
            }
            void AddSettlementCredit(decimal amount, string description)
            {
                var allocatedAmounts = AllocateSettlementAmount(amount, paymentAllocations);
                for (var index = 0; index < paymentAllocations.Count; index++)
                {
                    var payment = paymentAllocations[index];
                    var accountId = payment.PaymentType == PaymentType.InsuranceReceivable
                        ? insurerAccountId ?? throw new InvalidOperationException("Insurance receivable needs a company.")
                        : accountIds[GetSettlementAccountCodeKey(payment.PaymentType, isPurchaseSide, usePosCash)];
                    AddCredit(lines, accountId, allocatedAmounts[index], description,
                        customerId: payment.PaymentType == PaymentType.Credit && !isPurchaseSide ? invoice.CustomerId : null,
                        supplierId: payment.PaymentType == PaymentType.Credit && isPurchaseSide ? invoice.SupplierId : null);
                }
            }
            var salesRevenueId = accountIds[SalesRevenueAccountCodeKey];
            var salesReturnsId = accountIds[SalesReturnsAccountCodeKey];
            var salesDiscountId = accountIds[SalesDiscountAccountCodeKey];
            var inventoryId = accountIds[InventoryAccountCodeKey];
            var cogsId = accountIds[CostOfGoodsSoldAccountCodeKey];
            var outputTaxId = accountIds[OutputTaxAccountCodeKey];
            var inputTaxId = accountIds[InputTaxAccountCodeKey];
            LogAccountingTiming("invoice accounting account resolution", totalTiming, stepTiming);

            switch (invoice.InvoiceType)
            {
                case InvoiceType.Sale:
                    AddSettlementDebit(invoice.TotalAmount, $"Invoice #{invoice.InvoiceNumber} collection");
                    if ((invoice.DiscountAmount ?? 0m) > 0)
                        AddDebit(lines, salesDiscountId, invoice.DiscountAmount!.Value, $"Invoice #{invoice.InvoiceNumber} discount");
                    AddCredit(lines, salesRevenueId, invoice.SubTotal, $"Invoice #{invoice.InvoiceNumber} sales");
                    if (invoice.TotalTax > 0)
                        AddCredit(lines, outputTaxId, invoice.TotalTax, $"Invoice #{invoice.InvoiceNumber} tax");
                    if (invoice.TotalCOGS > 0)
                    {
                        AddDebit(lines, cogsId, invoice.TotalCOGS, $"Invoice #{invoice.InvoiceNumber} cost of goods sold");
                        AddCredit(lines, inventoryId, invoice.TotalCOGS, $"Invoice #{invoice.InvoiceNumber} inventory release");
                    }
                    break;

                case InvoiceType.Return:
                    var mixedLines = invoice.InvoiceLines?.ToList() ?? new List<InvoiceLineWriteDto>();
                    var saleLines = mixedLines.Where(line => line.Quantity > 0).ToList();
                    var returnLines = mixedLines.Where(line => line.Quantity < 0).ToList();

                    var saleSubtotal = saleLines.Sum(line => line.LineSubTotal);
                    var saleTax = saleLines.Sum(line => line.TaxAmount);
                    var saleTotal = saleLines.Sum(line => line.Quantity * line.UnitPrice);
                    var saleCogs = saleLines.Sum(line => line.Quantity * line.UnitCost);

                    var returnSubtotal = Math.Abs(returnLines.Sum(line => line.LineSubTotal));
                    var returnTax = Math.Abs(returnLines.Sum(line => line.TaxAmount));
                    var returnTotal = Math.Abs(returnLines.Sum(line => line.Quantity * line.UnitPrice));
                    var returnCogs = Math.Abs(returnLines.Sum(line => line.Quantity * line.UnitCost));

                    // Some older return invoices store zero line subtotals while still
                    // retaining the return quantity and unit price. Use the gross return
                    // value as the fallback subtotal so the refund has a matching debit.
                    if (returnSubtotal <= 0m && returnTotal > 0m)
                        returnSubtotal = Math.Max(0m, returnTotal - returnTax);

                    var discount = Math.Max(0m, invoice.DiscountAmount ?? 0m);
                    saleSubtotal = Math.Max(0m, saleSubtotal - discount);
                    saleTotal = Math.Max(0m, saleTotal - discount);

                    if (saleTotal > 0)
                        AddSettlementDebit(saleTotal, $"Return invoice #{invoice.InvoiceNumber} new item sale collection");
                    if (saleSubtotal > 0)
                        AddCredit(lines, salesRevenueId, saleSubtotal, $"Return invoice #{invoice.InvoiceNumber} new item sales");
                    if (saleTax > 0)
                        AddCredit(lines, outputTaxId, saleTax, $"Return invoice #{invoice.InvoiceNumber} new item sales tax");
                    if (saleCogs > 0)
                    {
                        AddDebit(lines, cogsId, saleCogs, $"Return invoice #{invoice.InvoiceNumber} new item cost of goods sold");
                        AddCredit(lines, inventoryId, saleCogs, $"Return invoice #{invoice.InvoiceNumber} new item inventory release");
                    }

                    if (returnSubtotal > 0)
                        AddDebit(lines, salesReturnsId, returnSubtotal, $"Sales return #{invoice.InvoiceNumber}");
                    if (returnTax > 0)
                        AddDebit(lines, outputTaxId, returnTax, $"Sales return #{invoice.InvoiceNumber} tax reversal");
                    if (returnTotal > 0)
                        AddSettlementCredit(returnTotal, $"Sales return #{invoice.InvoiceNumber} refund");
                    if (returnCogs > 0)
                    {
                        AddDebit(lines, inventoryId, returnCogs, $"Sales return #{invoice.InvoiceNumber} inventory recovery");
                        AddCredit(lines, cogsId, returnCogs, $"Sales return #{invoice.InvoiceNumber} cost reversal");
                    }
                    break;

                case InvoiceType.Exchange:
                    var exchangeLines = invoice.InvoiceLines?.ToList() ?? new List<InvoiceLineWriteDto>();
                    var exchangeSaleLines = exchangeLines.Where(line => line.Quantity > 0).ToList();
                    var exchangeReturnLines = exchangeLines.Where(line => line.Quantity < 0).ToList();

                    var exchangeSalesSubTotal = exchangeSaleLines.Sum(line => line.LineSubTotal);
                    var exchangeSalesTax = exchangeSaleLines.Sum(line => line.TaxAmount);
                    var exchangeSalesTotal = exchangeSaleLines.Sum(line => line.Quantity * line.UnitPrice);
                    var exchangeSalesCogs = exchangeSaleLines.Sum(line => line.Quantity * line.UnitCost);

                    var exchangeReturnsSubTotal = Math.Abs(exchangeReturnLines.Sum(line => line.LineSubTotal));
                    var exchangeReturnsTax = Math.Abs(exchangeReturnLines.Sum(line => line.TaxAmount));
                    var exchangeReturnsTotal = Math.Abs(exchangeReturnLines.Sum(line => line.Quantity * line.UnitPrice));
                    var exchangeReturnsCogs = Math.Abs(exchangeReturnLines.Sum(line => line.Quantity * line.UnitCost));

                    AddSettlementDebit(exchangeSalesTotal, $"Exchange #{invoice.InvoiceNumber} sale collection");
                    AddCredit(lines, salesRevenueId, exchangeSalesSubTotal, $"Exchange #{invoice.InvoiceNumber} sales");
                    if (exchangeSalesTax > 0)
                        AddCredit(lines, outputTaxId, exchangeSalesTax, $"Exchange #{invoice.InvoiceNumber} sales tax");
                    if (exchangeSalesCogs > 0)
                    {
                        AddDebit(lines, cogsId, exchangeSalesCogs, $"Exchange #{invoice.InvoiceNumber} cost of goods sold");
                        AddCredit(lines, inventoryId, exchangeSalesCogs, $"Exchange #{invoice.InvoiceNumber} inventory release");
                    }

                    AddDebit(lines, salesReturnsId, exchangeReturnsSubTotal, $"Exchange #{invoice.InvoiceNumber} return");
                    if (exchangeReturnsTax > 0)
                        AddDebit(lines, outputTaxId, exchangeReturnsTax, $"Exchange #{invoice.InvoiceNumber} return tax reversal");
                    AddSettlementCredit(exchangeReturnsTotal, $"Exchange #{invoice.InvoiceNumber} return refund");
                    if (exchangeReturnsCogs > 0)
                    {
                        AddDebit(lines, inventoryId, exchangeReturnsCogs, $"Exchange #{invoice.InvoiceNumber} inventory recovery");
                        AddCredit(lines, cogsId, exchangeReturnsCogs, $"Exchange #{invoice.InvoiceNumber} cost reversal");
                    }
                    break;

                case InvoiceType.Purchase:
                    // Invoice.SubTotal is the saved purchase amount before the invoice-level
                    // discount. Keep the existing tax and supplier totals unchanged, but
                    // capitalize the purchase at its net acquisition amount.
                    var purchaseDiscount = Math.Max(0m, invoice.DiscountAmount ?? 0m);
                    var purchaseInventoryAmount = invoice.SubTotal > 0m
                        ? Math.Max(0m, invoice.SubTotal - purchaseDiscount)
                        : Math.Max(0m, invoice.NetSales);
                    AddDebit(lines, inventoryId, purchaseInventoryAmount, $"Purchase invoice #{invoice.InvoiceNumber} inventory");
                    if (invoice.TotalTax > 0)
                        AddDebit(lines, inputTaxId, invoice.TotalTax, $"Purchase invoice #{invoice.InvoiceNumber} input tax");
                    AddSettlementCredit(invoice.TotalAmount, $"Purchase invoice #{invoice.InvoiceNumber} payment");
                    break;

                case InvoiceType.PurchaseReturn:
                    var purchaseReturnTax = Math.Abs(invoice.TotalTax);
                    var purchaseReturnTotal = Math.Abs(invoice.TotalAmount);
                    var purchaseReturnNetSales = Math.Abs(invoice.NetSales);

                    AddSettlementDebit(purchaseReturnTotal, $"Purchase return #{invoice.InvoiceNumber} refund");
                    if (purchaseReturnTax > 0)
                        AddCredit(lines, inputTaxId, purchaseReturnTax, $"Purchase return #{invoice.InvoiceNumber} input tax reversal");
                    var allocatedReturn = invoice.InvoiceLines?.Any(x => x.SourcePurchaseLineId.HasValue) == true;
                    var inventoryReversal = allocatedReturn
                        ? invoice.InvoiceLines!.Sum(x => x.SourcePurchaseLineId.HasValue
                            ? x.PurchaseAcquisitionCost ?? 0m
                            : Math.Abs(x.LineSubTotal))
                        : purchaseReturnNetSales;
                    AddCredit(lines, inventoryId, inventoryReversal, $"Purchase return #{invoice.InvoiceNumber} inventory reversal");
                    // Paid units refund original net purchase price; free units refund nothing.
                    // The difference reverses bonus cost allocation, never supplier liability.
                    var bonusReturnVariance = inventoryReversal - purchaseReturnNetSales;
                    if (bonusReturnVariance > 0m)
                        AddDebit(lines, cogsId, bonusReturnVariance, "Purchase bonus return cost allocation");
                    else if (bonusReturnVariance < 0m)
                        AddCredit(lines, cogsId, -bonusReturnVariance, "Purchase bonus return cost allocation");
                    break;

                default:
                    return Result<JournalEntryReadDto>.Ok(new JournalEntryReadDto(), "Invoice type does not create an accounting entry.");
            }

            LogAccountingTiming("invoice accounting line construction", totalTiming, stepTiming);
            var result = await PostJournalEntryAsync(new JournalEntryWriteDto
            {
                EntryDate = entryDate,
                Description = BuildInvoiceDescription(invoice),
                ReferenceType = "Invoice",
                ReferenceId = invoice.Id,
                SourceWarehouseId = invoice.WarehouseId,
                Lines = lines
            });
            LogAccountingTiming("invoice accounting total", totalTiming, stepTiming);
            return result;
        }

        private static void LogAccountingTiming(string step, Stopwatch totalTiming, Stopwatch stepTiming)
        {
            var stepMilliseconds = stepTiming.ElapsedMilliseconds;
            var totalMilliseconds = totalTiming.ElapsedMilliseconds;
            PosPerformanceLogger.Write(step, stepMilliseconds, totalMilliseconds);
            Debug.WriteLine($"[POS timing] {step}: {stepMilliseconds} ms (total {totalMilliseconds} ms)");
            stepTiming.Restart();
        }

        public async Task<Result<JournalEntryReadDto>> PostVoucherEntryAsync(VoucherWriteDto voucher)
        {
            if (voucher.Id <= 0)
                return Result<JournalEntryReadDto>.Fail("Voucher id is required.");

            if (await TryGetExistingEntryAsync("Voucher", voucher.Id) is { } existing)
                return Result<JournalEntryReadDto>.Ok(existing, "Journal entry already exists for this voucher.");

            if (voucher.Amount <= 0)
                return Result<JournalEntryReadDto>.Ok(new JournalEntryReadDto(), "Voucher amount is zero.");

            if (voucher.VoucherType is not VoucherType.Receipt and not VoucherType.Payment)
                return Result<JournalEntryReadDto>.Ok(new JournalEntryReadDto(), "Voucher type does not create an accounting entry.");

            var settlementAccountId = await ResolveVoucherSettlementAccountIdAsync(voucher);
            var counterpartAccountId = await ResolveVoucherCounterpartAccountIdAsync(voucher);
            var description = BuildVoucherDescription(voucher);
            var lines = new List<JournalEntryLineWriteDto>();

            if (voucher.VoucherType == VoucherType.Receipt)
            {
                AddDebit(lines, settlementAccountId, voucher.Amount, description);
                AddCredit(lines, counterpartAccountId, voucher.Amount, description,
                    customerId: voucher.CustomerId);
            }
            else
            {
                AddDebit(lines, counterpartAccountId, voucher.Amount, description,
                    supplierId: voucher.SupplierId);
                AddCredit(lines, settlementAccountId, voucher.Amount, description);
            }

            return await PostJournalEntryAsync(new JournalEntryWriteDto
            {
                EntryDate = voucher.CreatedDate == default ? GetJordanNow() : voucher.CreatedDate,
                Description = description,
                ReferenceType = "Voucher",
                ReferenceId = voucher.Id,
                SourceWarehouseId = voucher.WarehouseId,
                Lines = lines
            });
        }

        public async Task<Result<JournalEntryReadDto>> PostStockDocumentEntryAsync(StockDocumentWriteDto document)
        {
            if (document.Id <= 0)
                return Result<JournalEntryReadDto>.Fail("Stock document id is required.");

            if (await TryGetExistingEntryAsync("StockDocument", document.Id) is { } existing)
                return Result<JournalEntryReadDto>.Ok(existing, "Journal entry already exists for this stock document.");

            if (document.Items == null || document.Items.Count == 0)
                return Result<JournalEntryReadDto>.Ok(new JournalEntryReadDto(), "Stock document has no items to post.");

            var isCustomerSaleReturn = document.OperationType == StockOutOperationType.CustomerSaleReturn;
            var grossAmount = document.Items.Sum(x => Math.Max(0m,
                x.Quantity * (isCustomerSaleReturn ? x.SalePrice : x.PurchasePrice) - x.LineDiscountAmount));
            var discount = Math.Clamp(document.DiscountAmount ?? 0m, 0m, Math.Max(grossAmount, 0m));
            var totalAmount = grossAmount - discount;
            if (totalAmount <= 0)
                return Result<JournalEntryReadDto>.Ok(new JournalEntryReadDto(), "Stock document amount is zero.");

            var inventoryId = await ResolveSystemAccountIdAsync(InventoryAccountCodeKey, "1150000000");
            var stockGainId = await ResolveSystemAccountIdAsync(StockGainAccountCodeKey, "4140000000");
            var stockLossId = await ResolveSystemAccountIdAsync(StockLossAccountCodeKey, "5120000000");
            var internalConsumptionId = await ResolveSystemAccountIdAsync(InternalConsumptionAccountCodeKey, "5140000000");
            var accountsPayableId = await ResolveSystemAccountIdAsync(AccountsPayableAccountCodeKey, "2110000000");
            var salesReturnsId = await ResolveSystemAccountIdAsync(SalesReturnsAccountCodeKey, "4120000000");
            var cogsId = await ResolveSystemAccountIdAsync(CostOfGoodsSoldAccountCodeKey, "5110000000");
            var description = BuildStockDocumentDescription(document);
            var lines = new List<JournalEntryLineWriteDto>();

            if (document.Type == StockVoucherType.In)
            {
                AddDebit(lines, inventoryId, totalAmount, description);

                var settlementAccountId = document.PaymentType.HasValue
                    ? await ResolveSettlementAccountIdAsync(document.PaymentType, isPurchaseSide: true, usePosCash: false)
                    : document.SupplierId.HasValue ? accountsPayableId : stockGainId;
                AddCredit(
                    lines,
                    settlementAccountId,
                    totalAmount,
                    description,
                    supplierId: document.PaymentType == PaymentType.Credit ? document.SupplierId : null);
            }
            else if (document.Type == StockVoucherType.Out)
            {
                var isSupplierReturn = document.OperationType is StockOutOperationType.PurchaseInvoiceReturn or StockOutOperationType.StockInReturn
                    || string.Equals(
                    document.ReferenceNumber,
                    "STOCK_OUT_REASON:SupplierReturn",
                    StringComparison.OrdinalIgnoreCase);

                if (isCustomerSaleReturn)
                {
                    AddDebit(lines, salesReturnsId, totalAmount, description);
                    if (document.PaymentType == PaymentType.Credit && document.CustomerId.HasValue)
                    {
                        var receivableId = await ResolveSettlementAccountIdAsync(document.PaymentType, isPurchaseSide: false, usePosCash: false);
                        AddCredit(lines, receivableId, totalAmount, description, customerId: document.CustomerId);
                    }
                    else if (document.PaymentType.HasValue)
                    {
                        var settlementAccountId = await ResolveSettlementAccountIdAsync(document.PaymentType, isPurchaseSide: false, usePosCash: false);
                        AddCredit(lines, settlementAccountId, totalAmount, description);
                    }

                    var returnCost = document.Items.Sum(x => Math.Max(0m, x.Quantity * x.PurchasePrice));
                    if (returnCost > 0m)
                    {
                        AddDebit(lines, inventoryId, returnCost, description + " inventory recovery");
                        AddCredit(lines, cogsId, returnCost, description + " cost reversal");
                    }
                }
                else if (isSupplierReturn && document.PaymentType == PaymentType.Credit && document.SupplierId.HasValue)
                {
                    // Returning stock to a supplier on credit reduces the payable balance.
                    AddDebit(lines, accountsPayableId, totalAmount, description, supplierId: document.SupplierId);
                    AddCredit(lines, inventoryId, totalAmount, description);
                }
                else if (isSupplierReturn && document.PaymentType.HasValue)
                {
                    // A non-credit supplier return represents a refund through the selected method.
                    var settlementAccountId = await ResolveSettlementAccountIdAsync(document.PaymentType, isPurchaseSide: true, usePosCash: false);
                    AddDebit(lines, settlementAccountId, totalAmount, description);
                    AddCredit(lines, inventoryId, totalAmount, description);
                }
                else
                {
                    // The expense account follows the reason, not whether a supplier was picked.
                    var expenseAccountId = document.OperationType == StockOutOperationType.InternalUse
                        ? internalConsumptionId
                        : stockLossId;
                    AddDebit(lines, expenseAccountId, totalAmount, description);
                    AddCredit(lines, inventoryId, totalAmount, description);
                }
            }
            else
            {
                return Result<JournalEntryReadDto>.Ok(new JournalEntryReadDto(), "Stock document type does not create an accounting entry.");
            }

            return await PostJournalEntryAsync(new JournalEntryWriteDto
            {
                EntryDate = document.CreatedDate == default ? GetJordanNow() : document.CreatedDate,
                Description = description,
                ReferenceType = "StockDocument",
                ReferenceId = document.Id,
                SourceWarehouseId = document.WarehouseId,
                Lines = lines
            });
        }

        public async Task<Result<JournalEntryReadDto>> PostFinancialTransactionEntryAsync(FinancialPostDto transaction, int persistedTransactionId)
        {
            if (persistedTransactionId <= 0)
                return Result<JournalEntryReadDto>.Fail("Financial transaction id is required.");

            if (ShouldSkipFinancialJournal(transaction.SourceType))
                return Result<JournalEntryReadDto>.Ok(new JournalEntryReadDto(), "Financial transaction source is journaled by another module.");

            if (await TryGetExistingEntryAsync("FinancialTransaction", persistedTransactionId) is { } existing)
                return Result<JournalEntryReadDto>.Ok(existing, "Journal entry already exists for this financial transaction.");

            var cashAccountId = await ResolveCashLikeAccountIdAsync(transaction.Method, transaction.CashierSessionId.HasValue);
            var counterpartAccountId = await ResolveFinancialCounterpartAccountIdAsync(transaction);
            var description = BuildFinancialDescription(transaction, persistedTransactionId);

            var lines = new List<JournalEntryLineWriteDto>();
            if (transaction.Direction == TransactionDirection.In)
            {
                AddDebit(lines, cashAccountId, transaction.Amount, description);
                AddCredit(lines, counterpartAccountId, transaction.Amount, description,
                    customerId: transaction.CustomerId, supplierId: transaction.SupplierId);
            }
            else
            {
                AddDebit(lines, counterpartAccountId, transaction.Amount, description,
                    customerId: transaction.CustomerId, supplierId: transaction.SupplierId);
                AddCredit(lines, cashAccountId, transaction.Amount, description);
            }

            return await PostJournalEntryAsync(new JournalEntryWriteDto
            {
                EntryDate = transaction.TransactionDate == default ? GetJordanNow() : transaction.TransactionDate,
                Description = description,
                ReferenceType = "FinancialTransaction",
                ReferenceId = persistedTransactionId,
                Lines = lines
            });
        }

        public async Task<Result<JournalEntryReadDto>> PostStockAdjustmentEntryAsync(StockAdjustmentWriteDto adjustment)
        {
            if (adjustment.Id <= 0)
                return Result<JournalEntryReadDto>.Fail("Stock adjustment id is required.");

            if (await TryGetExistingEntryAsync("StockAdjustment", adjustment.Id) is { } existing)
                return Result<JournalEntryReadDto>.Ok(existing, "Journal entry already exists for this stock adjustment.");

            if (adjustment.AdjustmentType is StockAdjustmentType.Replace or StockAdjustmentType.CloseAndRecreate)
                return Result<JournalEntryReadDto>.Ok(new JournalEntryReadDto(), "Replacement adjustments do not create value-impacting journal entries.");

            // PurchasePrice is the price of one lot unit (a carton); BaseQuantityDelta is in base units (pieces).
            var lotUnitFactor = adjustment.QuantityPerUnitSnapshot > 0m ? adjustment.QuantityPerUnitSnapshot : 1m;
            var amount = Math.Abs(adjustment.BaseQuantityDelta) * (adjustment.PurchasePrice ?? 0m) / lotUnitFactor;
            if (amount <= 0)
                return Result<JournalEntryReadDto>.Ok(new JournalEntryReadDto(), "Adjustment amount is zero.");

            var inventoryId = await ResolveSystemAccountIdAsync(InventoryAccountCodeKey, "1150000000");
            var stockGainId = await ResolveSystemAccountIdAsync(StockGainAccountCodeKey, "4140000000");
            var stockLossId = await ResolveSystemAccountIdAsync(StockLossAccountCodeKey, "5120000000");
            var description = $"Stock adjustment #{adjustment.Id} - {adjustment.AdjustmentType}";
            var lines = new List<JournalEntryLineWriteDto>();

            if (adjustment.AdjustmentType == StockAdjustmentType.Increase)
            {
                AddDebit(lines, inventoryId, amount, description);
                AddCredit(lines, stockGainId, amount, description);
            }
            else if (adjustment.AdjustmentType == StockAdjustmentType.Decrease)
            {
                AddDebit(lines, stockLossId, amount, description);
                AddCredit(lines, inventoryId, amount, description);
            }
            else
            {
                return Result<JournalEntryReadDto>.Ok(new JournalEntryReadDto(), "Adjustment type does not create an accounting entry.");
            }

            return await PostJournalEntryAsync(new JournalEntryWriteDto
            {
                EntryDate = adjustment.AdjustmentDate == default ? GetJordanNow() : adjustment.AdjustmentDate,
                Description = description,
                ReferenceType = "StockAdjustment",
                ReferenceId = adjustment.Id,
                Lines = lines
            });
        }

        public async Task<Result<(TrialBalanceSummaryDto summary, List<TrialBalanceRowDto> rows)>> GetTrialBalanceAsync(TrialBalanceFilterDto filter)
        {
            if (filter.From > filter.To)
            {
                return Result<(TrialBalanceSummaryDto summary, List<TrialBalanceRowDto> rows)>.Fail("Invalid date range.");
            }

            var accounts = await _uow.Accounts.GetAllAsQueryable()
                .AsNoTracking()
                .OrderBy(x => x.Code)
                .ToListAsync();

            // Balance = fiscal-year base (opening balances or live carry-forward) + movements since the year start.
            var fiscalBase = await FiscalBalanceCalculator.GetBaseAsync(_context, filter.To);
            var yearStart = fiscalBase.YearStart;

            var linesQuery = BuildLedgerLineQuery(filter.IncludePostedOnly)
                .Where(x => x.EntryDate <= filter.To);
            if (yearStart.HasValue)
            {
                var loadFrom = yearStart.Value < filter.From ? yearStart.Value : filter.From;
                linesQuery = linesQuery.Where(x => x.EntryDate >= loadFrom);
            }

            var lines = await linesQuery.ToListAsync();
            var linesByAccount = lines.ToLookup(x => x.AccountId);

            var rows = accounts
                .Select(account =>
                {
                    var accountLines = linesByAccount[account.Id].ToList();
                    var periodDebit = accountLines
                        .Where(x => x.EntryDate >= filter.From && x.EntryDate <= filter.To)
                        .Sum(x => x.Debit);
                    var periodCredit = accountLines
                        .Where(x => x.EntryDate >= filter.From && x.EntryDate <= filter.To)
                        .Sum(x => x.Credit);
                    var closingBalance = fiscalBase.For(account.Id) + accountLines
                        .Where(x => !yearStart.HasValue || x.EntryDate >= yearStart.Value)
                        .Sum(x => x.Debit - x.Credit);
                    var openingBalance = closingBalance - (periodDebit - periodCredit);

                    return new TrialBalanceRowDto
                    {
                        AccountId = account.Id,
                        ParentAccountId = account.ParentAccountId,
                        AccountCode = account.Code,
                        AccountName = account.Name,
                        AccountType = account.AccountType,
                        OpeningBalance = openingBalance,
                        Debit = periodDebit,
                        Credit = periodCredit,
                        ClosingBalance = closingBalance,
                        ClosingDebit = closingBalance > 0 ? closingBalance : 0m,
                        ClosingCredit = closingBalance < 0 ? Math.Abs(closingBalance) : 0m
                    };
                })
                .ToList();

            var rowsById = rows.ToDictionary(x => x.AccountId);
            var visibleAccountIds = new HashSet<int>(
                rows.Where(x => filter.IncludeZeroBalances
                    || x.OpeningBalance != 0m
                    || x.Debit != 0m
                    || x.Credit != 0m
                    || x.ClosingBalance != 0m)
                    .Select(x => x.AccountId));

            if (!filter.IncludeZeroBalances)
            {
                foreach (var row in rows.Where(x => visibleAccountIds.Contains(x.AccountId)).ToList())
                {
                    var parentId = row.ParentAccountId;
                    while (parentId.HasValue && rowsById.TryGetValue(parentId.Value, out var parent))
                    {
                        if (!visibleAccountIds.Add(parent.AccountId))
                            break;

                        parentId = parent.ParentAccountId;
                    }
                }
            }

            rows = rows
                .Where(x => visibleAccountIds.Contains(x.AccountId))
                .OrderBy(x => x.AccountCode)
                .ToList();

            var childrenByParentId = rows
                .Where(x => x.ParentAccountId.HasValue)
                .GroupBy(x => x.ParentAccountId!.Value)
                .ToDictionary(group => group.Key, group => group.ToList());

            void RollUpChildBalances(TrialBalanceRowDto row)
            {
                if (!childrenByParentId.TryGetValue(row.AccountId, out var children))
                    return;

                foreach (var child in children)
                    RollUpChildBalances(child);

                row.OpeningBalance += children.Sum(child => child.OpeningBalance);
                row.Debit += children.Sum(child => child.Debit);
                row.Credit += children.Sum(child => child.Credit);
                row.ClosingBalance = row.OpeningBalance + row.Debit - row.Credit;
                row.ClosingDebit = row.ClosingBalance > 0 ? row.ClosingBalance : 0m;
                row.ClosingCredit = row.ClosingBalance < 0 ? Math.Abs(row.ClosingBalance) : 0m;
            }

            var topLevelRows = rows.Where(x => !x.ParentAccountId.HasValue).ToList();
            foreach (var row in topLevelRows)
                RollUpChildBalances(row);

            var summary = new TrialBalanceSummaryDto
            {
                TotalOpeningBalance = topLevelRows.Sum(x => x.OpeningBalance),
                TotalDebit = topLevelRows.Sum(x => x.Debit),
                TotalCredit = topLevelRows.Sum(x => x.Credit),
                TotalClosingDebit = topLevelRows.Sum(x => x.ClosingDebit),
                TotalClosingCredit = topLevelRows.Sum(x => x.ClosingCredit)
            };

            return Result<(TrialBalanceSummaryDto summary, List<TrialBalanceRowDto> rows)>.Ok((summary, rows));
        }

        public async Task<Result<List<GeneralLedgerAccountDto>>> GetGeneralLedgerAsync(GeneralLedgerFilterDto filter)
        {
            if (filter.From > filter.To)
            {
                return Result<List<GeneralLedgerAccountDto>>.Fail("Invalid date range.");
            }

            if (filter.AccountId.HasValue)
            {
                var selectedAccount = await _uow.Accounts.GetAllAsQueryable()
                    .AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == filter.AccountId.Value);

                if (selectedAccount == null)
                {
                    return Result<List<GeneralLedgerAccountDto>>.Ok(new List<GeneralLedgerAccountDto>());
                }

                var allAccounts = await _uow.Accounts.GetAllAsQueryable()
                    .AsNoTracking()
                    .Select(x => new AccountScopeNode
                    {
                        Id = x.Id,
                        ParentAccountId = x.ParentAccountId
                    })
                    .ToListAsync();

                var scopedAccountIds = filter.AccountIds.Count > 0
                    ? filter.AccountIds
                        .SelectMany(accountId => ResolveAccountScopeIds(accountId, allAccounts))
                        .ToHashSet()
                    : ResolveAccountScopeIds(selectedAccount.Id, allAccounts);
                var scopedAccounts = await _uow.Accounts.GetAllAsQueryable()
                    .AsNoTracking()
                    .Where(x => scopedAccountIds.Contains(x.Id))
                    .ToDictionaryAsync(x => x.Id);
                var scopedBase = await FiscalBalanceCalculator.GetBaseAsync(_context, filter.To);
                var scopedYearStart = scopedBase.YearStart;
                var scopedQuery = BuildLedgerLineQuery(filter.IncludePostedOnly)
                    .Where(x => scopedAccountIds.Contains(x.AccountId))
                    .Where(x => x.EntryDate <= filter.To);
                if (scopedYearStart.HasValue)
                {
                    var loadFrom = scopedYearStart.Value < filter.From ? scopedYearStart.Value : filter.From;
                    scopedQuery = scopedQuery.Where(x => x.EntryDate >= loadFrom);
                }

                var scopedLines = await scopedQuery
                    .OrderBy(x => x.EntryDate)
                    .ThenBy(x => x.EntryNumber)
                    .ToListAsync();

                // Opening at "From" = closing at "To" (year base + movements since the year start) − period movements.
                var scopedClosing = scopedBase.For(scopedAccountIds) + scopedLines
                    .Where(x => !scopedYearStart.HasValue || x.EntryDate >= scopedYearStart.Value)
                    .Sum(x => x.Debit - x.Credit);
                var openingBalance = scopedClosing - scopedLines
                    .Where(x => x.EntryDate >= filter.From && x.EntryDate <= filter.To)
                    .Sum(x => x.Debit - x.Credit);

                var rows = new List<GeneralLedgerRowDto>();
                var runningBalance = openingBalance;

                if (filter.IncludeOpeningBalance)
                {
                    rows.Add(new GeneralLedgerRowDto
                    {
                        EntryDate = filter.From.Date,
                        EntryNumber = "OPENING",
                        Description = "الرصيد الافتتاحي",
                        RunningBalance = runningBalance,
                        IsOpeningBalance = true
                    });
                }

                foreach (var line in scopedLines.Where(x => x.EntryDate >= filter.From && x.EntryDate <= filter.To))
                {
                    runningBalance += line.Debit - line.Credit;
                    rows.Add(new GeneralLedgerRowDto
                    {
                        AccountLabel = scopedAccounts.TryGetValue(line.AccountId, out var openingAccount)
                            ? $"{openingAccount.Code} - {openingAccount.Name}"
                            : string.Empty,
                        JournalEntryId = line.JournalEntryId,
                        EntryDate = line.EntryDate,
                        EntryNumber = line.EntryNumber,
                        Description = AccountingTextLocalizer.ToArabic(string.IsNullOrWhiteSpace(line.LineDescription) ? line.EntryDescription : line.LineDescription!),
                        ReferenceType = line.ReferenceType,
                        ReferenceId = line.ReferenceId,
                        Debit = line.Debit,
                        Credit = line.Credit,
                        RunningBalance = runningBalance
                    });
                }

                if (!rows.Any() && openingBalance == 0m)
                {
                    return Result<List<GeneralLedgerAccountDto>>.Ok(new List<GeneralLedgerAccountDto>());
                }

                await FillInvoiceReferenceNumbersAsync(rows);
                return Result<List<GeneralLedgerAccountDto>>.Ok(new List<GeneralLedgerAccountDto>
                {
                    new GeneralLedgerAccountDto
                    {
                        AccountId = selectedAccount.Id,
                        AccountCode = selectedAccount.Code,
                        AccountName = selectedAccount.Name,
                        AccountType = selectedAccount.AccountType,
                        OpeningBalance = openingBalance,
                        TotalDebit = rows.Where(x => !x.IsOpeningBalance).Sum(x => x.Debit),
                        TotalCredit = rows.Where(x => !x.IsOpeningBalance).Sum(x => x.Credit),
                        ClosingBalance = runningBalance,
                        Rows = rows
                    }
                });
            }

            var accounts = await _uow.Accounts.GetAllAsQueryable()
                .AsNoTracking()
                .OrderBy(x => x.Code)
                .ToListAsync();
            if (!accounts.Any())
            {
                return Result<List<GeneralLedgerAccountDto>>.Ok(new List<GeneralLedgerAccountDto>());
            }

            var accountIds = accounts.Select(x => x.Id).ToList();
            var ledgerBase = await FiscalBalanceCalculator.GetBaseAsync(_context, filter.To);
            var ledgerYearStart = ledgerBase.YearStart;
            var ledgerQuery = BuildLedgerLineQuery(filter.IncludePostedOnly)
                .Where(x => accountIds.Contains(x.AccountId))
                .Where(x => x.EntryDate <= filter.To);
            if (ledgerYearStart.HasValue)
            {
                var loadFrom = ledgerYearStart.Value < filter.From ? ledgerYearStart.Value : filter.From;
                ledgerQuery = ledgerQuery.Where(x => x.EntryDate >= loadFrom);
            }

            var lines = await ledgerQuery.ToListAsync();
            var linesByAccount = lines.ToLookup(x => x.AccountId);

            var ledgers = new List<GeneralLedgerAccountDto>();
            foreach (var account in accounts)
            {
                var accountLines = linesByAccount[account.Id]
                    .OrderBy(x => x.EntryDate)
                    .ThenBy(x => x.EntryNumber)
                    .ToList();

                // Opening at "From" = closing at "To" (year base + movements since the year start) − period movements.
                var accountClosing = ledgerBase.For(account.Id) + accountLines
                    .Where(x => !ledgerYearStart.HasValue || x.EntryDate >= ledgerYearStart.Value)
                    .Sum(x => x.Debit - x.Credit);
                var openingBalance = accountClosing - accountLines
                    .Where(x => x.EntryDate >= filter.From && x.EntryDate <= filter.To)
                    .Sum(x => x.Debit - x.Credit);

                var rows = new List<GeneralLedgerRowDto>();
                var runningBalance = openingBalance;

                if (filter.IncludeOpeningBalance)
                {
                    rows.Add(new GeneralLedgerRowDto
                    {
                        EntryDate = filter.From.Date,
                        EntryNumber = "OPENING",
                        Description = "الرصيد الافتتاحي",
                        RunningBalance = runningBalance,
                        IsOpeningBalance = true
                    });
                }

                foreach (var line in accountLines.Where(x => x.EntryDate >= filter.From && x.EntryDate <= filter.To))
                {
                    runningBalance += line.Debit - line.Credit;
                    rows.Add(new GeneralLedgerRowDto
                    {
                        EntryDate = line.EntryDate,
                        JournalEntryId = line.JournalEntryId,
                        EntryNumber = line.EntryNumber,
                        Description = AccountingTextLocalizer.ToArabic(string.IsNullOrWhiteSpace(line.LineDescription) ? line.EntryDescription : line.LineDescription!),
                        ReferenceType = line.ReferenceType,
                        ReferenceId = line.ReferenceId,
                        Debit = line.Debit,
                        Credit = line.Credit,
                        RunningBalance = runningBalance
                    });
                }

                if (!rows.Any() && openingBalance == 0m)
                {
                    continue;
                }

                ledgers.Add(new GeneralLedgerAccountDto
                {
                    AccountId = account.Id,
                    AccountCode = account.Code,
                    AccountName = account.Name,
                    AccountType = account.AccountType,
                    OpeningBalance = openingBalance,
                    TotalDebit = rows.Where(x => !x.IsOpeningBalance).Sum(x => x.Debit),
                    TotalCredit = rows.Where(x => !x.IsOpeningBalance).Sum(x => x.Credit),
                    ClosingBalance = runningBalance,
                    Rows = rows
                });
            }

            await FillInvoiceReferenceNumbersAsync(ledgers.SelectMany(x => x.Rows));
            return Result<List<GeneralLedgerAccountDto>>.Ok(ledgers);
        }

        private async Task FillInvoiceReferenceNumbersAsync(IEnumerable<GeneralLedgerRowDto> rows)
        {
            var invoiceRows = rows.Where(x => x.ReferenceType == "Invoice" && x.ReferenceId.HasValue).ToList();
            if (invoiceRows.Count == 0)
                return;

            var ids = invoiceRows.Select(x => x.ReferenceId!.Value).Distinct().ToList();
            var numbers = (await _context.Set<Invoice>().AsNoTracking()
                    .Where(x => ids.Contains(x.Id))
                    .Select(x => new { x.Id, x.InvoiceNumber })
                    .ToListAsync())
                .ToDictionary(x => x.Id, x => Convert.ToString(x.InvoiceNumber));

            foreach (var row in invoiceRows)
            {
                if (numbers.TryGetValue(row.ReferenceId!.Value, out var number) && !string.IsNullOrWhiteSpace(number))
                    row.ReferenceNumber = number;
            }
        }

        public async Task<Result<BalanceSheetDto>> GetBalanceSheetAsync(BalanceSheetFilterDto filter)
        {
            var accountsQuery = _uow.Accounts.GetAllAsQueryable().AsNoTracking();
            if (!filter.IncludeInactiveAccounts)
            {
                accountsQuery = accountsQuery.Where(x => x.IsActive);
            }

            var accounts = await accountsQuery.OrderBy(x => x.Code).ToListAsync();

            // Balance = fiscal-year base (prior profit already in retained earnings) + movements since the year start.
            var sheetBase = await FiscalBalanceCalculator.GetBaseAsync(_context, filter.AsOfDate);
            var sheetQuery = BuildLedgerLineQuery(filter.IncludePostedOnly)
                .Where(x => x.EntryDate <= filter.AsOfDate);
            if (sheetBase.YearStart.HasValue)
            {
                var yearStart = sheetBase.YearStart.Value;
                sheetQuery = sheetQuery.Where(x => x.EntryDate >= yearStart);
            }

            var lines = await sheetQuery.ToListAsync();
            var netByAccount = lines
                .GroupBy(x => x.AccountId)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.Debit - x.Credit));

            var balances = accounts.Select(account => new AccountBalanceProjection
            {
                Account = account,
                Balance = sheetBase.For(account.Id)
                    + (netByAccount.TryGetValue(account.Id, out var net) ? net : 0m)
            }).ToList();

            var netIncome = balances
                .Where(x => x.Account.AccountType == AccountType.Revenue || x.Account.AccountType == AccountType.Expense)
                .Sum(x => -x.Balance);

            var dto = new BalanceSheetDto
            {
                AsOfDate = filter.AsOfDate,
                Assets = BuildBalanceSheetSection("الأصول", balances, AccountType.Asset, filter.IncludeZeroBalances, false),
                Liabilities = BuildBalanceSheetSection("الالتزامات", balances, AccountType.Liability, filter.IncludeZeroBalances, true),
                Equity = BuildBalanceSheetSection("حقوق الملكية", balances, AccountType.Equity, filter.IncludeZeroBalances, true)
            };

            if (filter.IncludeZeroBalances || netIncome != 0m)
            {
                dto.Equity.Rows.Add(new BalanceSheetRowDto
                {
                    AccountId = 0,
                    AccountCode = "CURRENT-EARNINGS",
                    AccountName = "أرباح السنة الحالية",
                    Balance = netIncome
                });
                dto.Equity.Total += netIncome;
            }

            return Result<BalanceSheetDto>.Ok(dto);
        }

        public async Task<Result<List<JournalEntryReadDto>>> GetJournalEntriesAsync(JournalEntryFilterDto filter)
        {
            var query = _uow.JournalEntries.GetAllAsQueryable()
                .Include(x => x.Lines)
                    .ThenInclude(x => x.Account)
                .AsNoTracking();

            if (filter.From.HasValue)
            {
                query = query.Where(x => x.EntryDate >= filter.From.Value.Date);
            }

            if (filter.To.HasValue)
            {
                query = query.Where(x => x.EntryDate <= filter.To.Value);
            }

            if (filter.EntryId.HasValue)
            {
                query = query.Where(x => x.Id == filter.EntryId.Value);
            }

            if (filter.Status.HasValue)
            {
                query = query.Where(x => x.Status == filter.Status.Value);
            }

            if (!string.IsNullOrWhiteSpace(filter.ReferenceType))
            {
                query = query.Where(x => x.ReferenceType == filter.ReferenceType);
            }

            if (!string.IsNullOrWhiteSpace(filter.ReferenceSearch))
            {
                var referenceSearch = filter.ReferenceSearch.Trim();
                var checkSearchAlias = referenceSearch.Contains("شيك", StringComparison.OrdinalIgnoreCase)
                    ? "Check"
                    : referenceSearch.Contains("check", StringComparison.OrdinalIgnoreCase)
                        ? "شيك"
                        : null;
                if (int.TryParse(referenceSearch, out var referenceId))
                {
                    query = query.Where(x =>
                        (x.ReferenceType != null && x.ReferenceType.Contains(referenceSearch)) ||
                        (x.ReferenceNumber != null && x.ReferenceNumber.Contains(referenceSearch)) ||
                        x.ReferenceId == referenceId ||
                        (x.Description != null && x.Description.Contains(referenceSearch)) ||
                        (checkSearchAlias != null && x.Description != null && x.Description.Contains(checkSearchAlias)));
                }
                else
                {
                    query = query.Where(x =>
                        (x.ReferenceType != null && x.ReferenceType.Contains(referenceSearch)) ||
                        (x.ReferenceNumber != null && x.ReferenceNumber.Contains(referenceSearch)) ||
                        (x.Description != null && x.Description.Contains(referenceSearch)) ||
                        (checkSearchAlias != null && x.Description != null && x.Description.Contains(checkSearchAlias)));
                }
            }

            if (!string.IsNullOrWhiteSpace(filter.AccountSearch))
            {
                var accountSearch = filter.AccountSearch.Trim();
                var matchingAccountIds = await _uow.Accounts.GetAllAsQueryable()
                    .Where(account => account.Code.Contains(accountSearch) ||
                                      (account.ArabicName != null && account.ArabicName.Contains(accountSearch)) ||
                                      (account.EnglishName != null && account.EnglishName.Contains(accountSearch)) ||
                                      account.Name.Contains(accountSearch))
                    .Select(account => account.Id)
                    .ToListAsync();

                query = matchingAccountIds.Count == 0
                    ? query.Where(_ => false)
                    : query.Where(x => x.Lines.Any(line => matchingAccountIds.Contains(line.AccountId)));
            }

            var entries = await query
                .OrderByDescending(x => x.EntryDate)
                .ThenByDescending(x => x.Id)
                .ToListAsync();

            var result = _mapper.Map<List<JournalEntryReadDto>>(entries);
            await EnrichJournalEntryDetailsAsync(result);
            return Result<List<JournalEntryReadDto>>.Ok(result);
        }

        private async Task EnrichJournalEntryDetailsAsync(List<JournalEntryReadDto> entries)
        {
            var invoiceIds = entries
                .Where(x => string.Equals(x.ReferenceType, "Invoice", StringComparison.OrdinalIgnoreCase) && x.ReferenceId.HasValue)
                .Select(x => x.ReferenceId!.Value)
                .Distinct()
                .ToList();
            var voucherIds = entries
                .Where(x => string.Equals(x.ReferenceType, "Voucher", StringComparison.OrdinalIgnoreCase) && x.ReferenceId.HasValue)
                .Select(x => x.ReferenceId!.Value)
                .Distinct()
                .ToList();

            var invoices = await _context.Set<Invoice>()
                .AsNoTracking()
                .Include(x => x.Payments)
                .Include(x => x.Checks)
                .Where(x => invoiceIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id);
            var vouchers = await _context.Set<Voucher>()
                .AsNoTracking()
                .Include(x => x.Checks)
                .Where(x => voucherIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id);

            var creatorIds = entries
                .Where(x => x.CreatedBy.HasValue)
                .Select(x => x.CreatedBy!.Value)
                .Distinct()
                .ToList();
            var creators = await _context.Set<User>()
                .AsNoTracking()
                .Where(x => creatorIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, x => x.Name);

            // One query for all listed lines, and none when no line has a cost center. Stopped centers keep their name.
            var costCenterIds = entries
                .SelectMany(x => x.Lines)
                .Where(x => x.CostCenterId.HasValue)
                .Select(x => x.CostCenterId!.Value)
                .Distinct()
                .ToList();
            if (costCenterIds.Count > 0)
            {
                var costCenterNames = await _context.CostCenters
                    .AsNoTracking()
                    .Where(x => costCenterIds.Contains(x.Id))
                    .ToDictionaryAsync(x => x.Id, x => x.Name);
                foreach (var line in entries.SelectMany(x => x.Lines))
                {
                    if (line.CostCenterId.HasValue && costCenterNames.TryGetValue(line.CostCenterId.Value, out var costCenterName))
                        line.CostCenterName = costCenterName;
                }
            }

            foreach (var entry in entries)
            {
                if (entry.CreatedBy.HasValue && creators.TryGetValue(entry.CreatedBy.Value, out var creatorName))
                    entry.CreatedByName = creatorName;

                if (entry.ReferenceId is not int referenceId)
                {
                    entry.TotalTax = entry.Lines.Sum(x => x.TaxAmount ?? 0m);
                    entry.FinalTotal = entry.TotalDebit;
                    continue;
                }

                if (string.Equals(entry.ReferenceType, "Invoice", StringComparison.OrdinalIgnoreCase) && invoices.TryGetValue(referenceId, out var invoice))
                {
                    entry.PaymentDetails = (invoice.Payments ?? new List<InvoicePayment>())
                        .Where(x => x.Amount != 0m)
                        .Select(x => new JournalEntryPaymentDetailDto
                        {
                            PaymentType = x.PaymentType,
                            Amount = x.Amount
                        })
                        .ToList();
                    entry.Subtotal = invoice.SubTotal;
                    entry.TotalTax = invoice.TotalTax;
                    entry.FinalTotal = invoice.TotalAmount;
                    entry.Notes = invoice.Notes;
                    entry.CheckDetails = FormatCheckDetails(invoice.Checks);
                }
                else if (string.Equals(entry.ReferenceType, "Voucher", StringComparison.OrdinalIgnoreCase) && vouchers.TryGetValue(referenceId, out var voucher))
                {
                    entry.PaymentDetails = new List<JournalEntryPaymentDetailDto>
                    {
                        new() { PaymentType = voucher.PaymentType, Amount = voucher.Amount }
                    };
                    entry.FinalTotal = voucher.Amount;
                    entry.Notes = voucher.Notes;
                    entry.CheckDetails = FormatCheckDetails(voucher.Checks);
                }
                else
                {
                    entry.TotalTax = entry.Lines.Sum(x => x.TaxAmount ?? 0m);
                    entry.FinalTotal = entry.TotalDebit;
                }
            }
        }

        private static string? FormatCheckDetails(IEnumerable<Check>? checks)
        {
            var details = checks?
                .Where(x => !string.IsNullOrWhiteSpace(x.CheckNumber))
                .Select(x => $"رقم الشيك: {x.CheckNumber} | البنك: {x.BankName} | الاستحقاق: {x.DueDate:yyyy-MM-dd} | الحالة: {x.Status}")
                .ToList();

            return details is { Count: > 0 } ? string.Join("\n", details) : null;
        }

        public Task<Result<JournalEntryReadDto>> ReverseJournalEntryAsync(int journalEntryId, string reason)
            => ReverseJournalEntryCoreAsync(journalEntryId, reason, fromSourceDocument: false);

        public async Task<(int ReceivableId, int PayableId)> GetPartyControlAccountIdsAsync()
        {
            var receivableId = await PartyLedgerMovements.GetControlAccountIdAsync(_context, UserRole.Customer);
            var payableId = await PartyLedgerMovements.GetControlAccountIdAsync(_context, UserRole.Supplier);
            return (receivableId, payableId);
        }

        /// <summary>Posted (not reversed) opening-balance entries.</summary>
        public Task<int> CountOpeningEntriesAsync()
        {
            return _context.JournalEntries
                .AsNoTracking()
                .CountAsync(x => x.Status == JournalEntryStatus.Posted && x.ReferenceType == OpeningBalanceReferenceType);
        }

        /// <summary>
        /// Resolves the fiscal year and accounting period for a posting date, using the same rules as the
        /// dashboard writer: LEGACY-only mode keeps entries unlinked and unblocked; once real fiscal years
        /// exist, the date must fall in one open year and (for real years) one open period.
        /// </summary>
        private async Task<(int? YearId, int? PeriodId, string? Error)> ResolveFiscalPeriodAsync(DateTime date)
        {
            static (int? YearId, int? PeriodId, string? Error) Error(string message) => (null, null, message);

            var d = date.Date;
            var years = await _context.FiscalYears.AsNoTracking().ToListAsync();
            if (years.Count == 0)
                return (null, null, null);

            var real = years
                .Where(x => !x.IsLegacy && x.StartDate.Date <= d && x.EndDate.Date >= d)
                .ToList();
            if (real.Count > 1)
                return Error("التاريخ يقع ضمن أكثر من سنة مالية. راجع السنوات المالية.");

            var year = real.SingleOrDefault()
                ?? years.FirstOrDefault(x => x.IsLegacy && x.StartDate.Date <= d && x.EndDate.Date >= d);

            if (year == null)
            {
                // Only LEGACY exists: keep the current behaviour (no link, no block) so sales never stop.
                if (years.All(x => x.IsLegacy))
                    return (null, null, null);

                return Error($"التاريخ {d:yyyy-MM-dd} لا يقع ضمن أي سنة مالية. أنشئ السنة المالية أولاً.");
            }

            if (year.IsClosed || year.Status != FiscalYearStatus.Open)
                return Error($"السنة المالية {year.Name} مقفلة.");

            var periods = await _context.AccountingPeriods.AsNoTracking()
                .Where(x => x.FiscalYearId == year.Id && x.StartDate.Date <= d && x.EndDate.Date >= d)
                .ToListAsync();

            if (periods.Count > 1)
                return Error("التاريخ يقع ضمن أكثر من فترة محاسبية.");

            if (periods.Count == 1)
            {
                var period = periods[0];
                return period.IsClosed || period.Status != AccountingPeriodStatus.Open
                    ? Error($"الفترة المحاسبية {period.Name} مقفلة.")
                    : (year.Id, period.Id, null);
            }

            // No period covers the date: allowed for LEGACY, required for real years.
            return year.IsLegacy
                ? (year.Id, null, null)
                : Error($"لا توجد فترة محاسبية مفتوحة للتاريخ {d:yyyy-MM-dd}.");
        }

        /// <summary>
        /// Checks, before a source document is saved, that its accounting can be reversed and reposted:
        /// the posted entry's date and today must be open (reversal), and so must the new posting date.
        /// </summary>
        public async Task<Result> EnsureDocumentEditableAsync(string referenceType, int referenceId, DateTime? newPostingDate)
        {
            var entry = await _context.JournalEntries
                .AsNoTracking()
                .Where(x => x.ReferenceType == referenceType
                    && x.ReferenceId == referenceId
                    && x.Status == JournalEntryStatus.Posted)
                .OrderByDescending(x => x.Id)
                .Select(x => new { x.EntryDate })
                .FirstOrDefaultAsync();

            if (entry != null)
            {
                var original = await GetPostingBlockReasonAsync(entry.EntryDate);
                if (original != null)
                    return Result.Fail($"لا يمكن تعديل المستند: قيده بتاريخ {entry.EntryDate:yyyy-MM-dd} — {original}");

                var today = await GetPostingBlockReasonAsync(GetJordanNow());
                if (today != null)
                    return Result.Fail($"لا يمكن تعديل المستند: {today}");
            }

            if (newPostingDate.HasValue && newPostingDate.Value != default)
            {
                var target = await GetPostingBlockReasonAsync(newPostingDate.Value);
                if (target != null)
                    return Result.Fail($"لا يمكن حفظ المستند بتاريخ {newPostingDate.Value:yyyy-MM-dd}: {target}");
            }

            return Result.Ok();
        }

        private async Task<string?> GetPostingBlockReasonAsync(DateTime date)
        {
            var lockDate = await GetPostingLockDateAsync();
            if (lockDate.HasValue && date.Date <= lockDate.Value.Date)
                return $"الترحيل مقفل حتى {lockDate:yyyy-MM-dd}.";

            return (await ResolveFiscalPeriodAsync(date)).Error;
        }

        private static bool IsSourceDocumentReference(string? referenceType)
        {
            if (string.IsNullOrWhiteSpace(referenceType))
                return false;

            var value = referenceType.Trim();
            return value.Equals("Invoice", StringComparison.OrdinalIgnoreCase)
                || value.Equals("Voucher", StringComparison.OrdinalIgnoreCase)
                || value.Equals("StockDocument", StringComparison.OrdinalIgnoreCase)
                || value.Equals("FinancialTransaction", StringComparison.OrdinalIgnoreCase)
                || value.Equals("StockAdjustment", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("Check.", StringComparison.OrdinalIgnoreCase);
        }

        private async Task<Result<JournalEntryReadDto>> ReverseJournalEntryCoreAsync(int journalEntryId, string reason, bool fromSourceDocument)
        {
            if (journalEntryId <= 0)
            {
                return Result<JournalEntryReadDto>.Fail("Journal entry id is required.");
            }

            if (string.IsNullOrWhiteSpace(reason))
            {
                return Result<JournalEntryReadDto>.Fail("Reversal reason is required.");
            }

            var entry = await _uow.JournalEntries.GetAllAsQueryable()
                .Include(x => x.Lines)
                .FirstOrDefaultAsync(x => x.Id == journalEntryId);

            if (entry == null)
            {
                return Result<JournalEntryReadDto>.Fail("Journal entry was not found.");
            }

            if (entry.Status != JournalEntryStatus.Posted)
            {
                return Result<JournalEntryReadDto>.Fail("Only posted journal entries can be reversed.");
            }

            if (string.Equals(entry.ReferenceType, "Reversal", StringComparison.OrdinalIgnoreCase))
            {
                return Result<JournalEntryReadDto>.Fail("Reversal entries cannot be reversed again.");
            }

            if (!fromSourceDocument && IsSourceDocumentReference(entry.ReferenceType))
            {
                return Result<JournalEntryReadDto>.Fail(
                    "هذا القيد ناتج عن مستند (فاتورة/سند/مستند مخزون/حركة مالية/شيك). عدّل أو ألغِ المستند نفسه بدل عكس القيد.");
            }

            var existingReversal = await _uow.JournalEntries.GetAllAsQueryable()
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.ReferenceType == "Reversal" && x.ReferenceId == entry.Id);

            if (existingReversal != null)
            {
                return Result<JournalEntryReadDto>.Fail("This journal entry has already been reversed.");
            }

            var now = GetJordanNow();
            var postingLockDate = await GetPostingLockDateAsync();
            // A reversal removes the original entry from its own period, so the original date must be open too.
            if (postingLockDate.HasValue
                && (entry.EntryDate.Date <= postingLockDate.Value.Date || now.Date <= postingLockDate.Value.Date))
            {
                return Result<JournalEntryReadDto>.Fail(
                    $"لا يمكن العكس: الفترة مقفلة حتى {postingLockDate:yyyy-MM-dd} وتاريخ القيد {entry.EntryDate:yyyy-MM-dd}.");
            }

            // The reversal removes the original from its own period, so that period must still be open.
            var originalFiscal = await ResolveFiscalPeriodAsync(entry.EntryDate);
            if (originalFiscal.Error != null)
            {
                return Result<JournalEntryReadDto>.Fail($"لا يمكن العكس: {originalFiscal.Error}");
            }

            var reversalFiscal = await ResolveFiscalPeriodAsync(now);
            if (reversalFiscal.Error != null)
            {
                return Result<JournalEntryReadDto>.Fail(reversalFiscal.Error);
            }

            entry.Status = JournalEntryStatus.Reversed;
            entry.UpdatedDate = now;

            var reversal = new JournalEntry
            {
                EntryNumber = await NextEntryNumberAsync(now),
                EntryDate = now,
                Description = $"Reversal of {entry.EntryNumber}: {reason.Trim()}",
                Status = JournalEntryStatus.Posted,
                ReferenceType = "Reversal",
                ReferenceId = entry.Id,
                FiscalYearId = reversalFiscal.YearId,
                AccountingPeriodId = reversalFiscal.PeriodId,
                CreatedDate = now,
                UpdatedDate = now,
                Lines = entry.Lines.Select((line, index) => new JournalEntryLine
                {
                    AccountId = line.AccountId,
                    LineNumber = index + 1,
                    PartyUserId = line.PartyUserId,
                    CustomerId = line.CustomerId,
                    SupplierId = line.SupplierId,
                    Debit = line.Credit,
                    Credit = line.Debit,
                    CostCenterId = line.CostCenterId,
                    CurrencyId = line.CurrencyId,
                    ForeignAmount = line.ForeignAmount,
                    ExchangeRate = line.ExchangeRate,
                    Description = $"Reversal - {line.Description ?? entry.Description}",
                    CreatedDate = now,
                    UpdatedDate = now
                }).ToList()
            };

            await _uow.JournalEntries.AddAsync(reversal);
            await _uow.CommitAsync();

            var savedReversal = await _uow.JournalEntries.GetAllAsQueryable()
                .Include(x => x.Lines)
                    .ThenInclude(x => x.Account)
                .AsNoTracking()
                .FirstAsync(x => x.Id == reversal.Id);

            var result = _mapper.Map<JournalEntryReadDto>(savedReversal);
            result.TotalDebit = savedReversal.Lines.Sum(x => x.Debit);
            result.TotalCredit = savedReversal.Lines.Sum(x => x.Credit);
            return Result<JournalEntryReadDto>.Ok(result, "Journal entry reversed successfully.");
        }

        public async Task<Result<JournalEntryReadDto>> ReverseJournalByReferenceAsync(string referenceType, int referenceId, string reason)
        {
            if (string.IsNullOrWhiteSpace(referenceType))
                return Result<JournalEntryReadDto>.Fail("Reference type is required.");

            if (referenceId <= 0)
                return Result<JournalEntryReadDto>.Fail("Reference id is required.");

            var entry = await _context.JournalEntries
                .AsNoTracking()
                .Where(x => x.ReferenceType == referenceType
                    && x.ReferenceId == referenceId
                    && x.Status == JournalEntryStatus.Posted)
                .OrderByDescending(x => x.Id)
                .FirstOrDefaultAsync();

            if (entry == null)
                return Result<JournalEntryReadDto>.Ok(new JournalEntryReadDto(), "No journal entry found for this reference.");

            return await ReverseJournalEntryCoreAsync(entry.Id, reason, fromSourceDocument: true);
        }

        private BalanceSheetSectionDto BuildBalanceSheetSection(
            string title,
            IEnumerable<AccountBalanceProjection> balances,
            AccountType accountType,
            bool includeZeroBalances,
            bool invertSign)
        {
            var rows = balances
                .Where(x => x.Account.AccountType == accountType)
                .Select(x =>
                {
                    decimal balance = x.Balance;
                    if (invertSign)
                    {
                        balance = -balance;
                    }

                    return new BalanceSheetRowDto
                    {
                        AccountId = x.Account.Id,
                        AccountCode = x.Account.Code,
                        AccountName = x.Account.Name,
                        Balance = balance
                    };
                })
                .Where(x => includeZeroBalances || x.Balance != 0m)
                .ToList();

            return new BalanceSheetSectionDto
            {
                Title = title,
                Total = rows.Sum(x => x.Balance),
                Rows = rows
            };
        }

        private IQueryable<LedgerLineProjection> BuildLedgerLineQuery(bool includePostedOnly)
        {
            var query = _context.JournalEntryLines
                .AsNoTracking()
                .Include(x => x.JournalEntry)
                .Select(x => new LedgerLineProjection
                {
                    AccountId = x.AccountId,
                    JournalEntryId = x.JournalEntryId,
                    EntryDate = x.JournalEntry.EntryDate,
                    EntryNumber = x.JournalEntry.EntryNumber,
                    EntryDescription = x.JournalEntry.Description,
                    LineDescription = x.Description,
                    ReferenceType = x.JournalEntry.ReferenceType,
                    ReferenceId = x.JournalEntry.ReferenceId,
                    Debit = x.Debit,
                    Credit = x.Credit,
                    Status = x.JournalEntry.Status
                });

            if (includePostedOnly)
            {
                query = query.Where(x => x.Status == JournalEntryStatus.Posted
                    && x.ReferenceType != "Reversal");
            }

            return query;
        }

        private sealed class LedgerLineProjection
        {
            public int AccountId { get; set; }
            public int JournalEntryId { get; set; }
            public DateTime EntryDate { get; set; }
            public string EntryNumber { get; set; } = string.Empty;
            public string EntryDescription { get; set; } = string.Empty;
            public string? LineDescription { get; set; }
            public string? ReferenceType { get; set; }
            public int? ReferenceId { get; set; }
            public decimal Debit { get; set; }
            public decimal Credit { get; set; }
            public JournalEntryStatus Status { get; set; }
        }

        private sealed class AccountBalanceProjection
        {
            public Account Account { get; set; } = null!;
            public decimal Balance { get; set; }
        }

        // Sequential journal number per entry-date year: JE-2026-000001, JE-2026-000002, ...
        // The counter lives in AppSettings ("JournalEntrySequence:{year}") and is incremented atomically
        // in SQL Server (UPDLOCK/HOLDLOCK), so two terminals never get the same number. It runs on this
        // context's connection and joins the caller's transaction, so a rolled-back save rolls the number back.
        private async Task<string> NextEntryNumberAsync(DateTime entryDate)
        {
            var key = $"JournalEntrySequence:{entryDate.Year}";
            var values = await _context.Database.SqlQuery<string>($@"
IF NOT EXISTS (SELECT 1 FROM dbo.AppSettings WITH (UPDLOCK, HOLDLOCK) WHERE [Key] = {key})
    INSERT INTO dbo.AppSettings ([Key], [Value], [Description], CreatedDate, UpdatedDate)
    VALUES ({key}, N'0', N'Journal entry number sequence', SYSDATETIME(), SYSDATETIME());
UPDATE dbo.AppSettings
SET [Value] = CAST(CAST([Value] AS bigint) + 1 AS nvarchar(50)), UpdatedDate = SYSDATETIME()
OUTPUT inserted.[Value] AS [Value]
WHERE [Key] = {key};").ToListAsync();

            var next = long.Parse(values.Single(), System.Globalization.CultureInfo.InvariantCulture);
            return $"JE-{entryDate.Year}-{next:000000}";
        }

        private async Task<JournalEntryReadDto?> TryGetExistingEntryAsync(string referenceType, int referenceId)
        {
            var entry = await _uow.JournalEntries.GetAllAsQueryable()
                .Include(x => x.Lines)
                    .ThenInclude(x => x.Account)
                .AsNoTracking()
                .Where(x => x.ReferenceType == referenceType && x.ReferenceId == referenceId && x.Status != JournalEntryStatus.Reversed)
                .OrderByDescending(x => x.CreatedDate)
                .FirstOrDefaultAsync();

            return entry == null ? null : _mapper.Map<JournalEntryReadDto>(entry);
        }

        private async Task<int> ResolveSettlementAccountIdAsync(PaymentType? paymentType, bool isPurchaseSide, bool usePosCash)
        {
            if (paymentType == PaymentType.Credit)
                return await ResolveSystemAccountIdAsync(
                    isPurchaseSide ? AccountsPayableAccountCodeKey : AccountsReceivableAccountCodeKey,
                    isPurchaseSide ? "2110000000" : "1140000000");

            if (paymentType == PaymentType.Check && isPurchaseSide)
                return await ResolveSystemAccountIdAsync(IssuedChecksPayableAccountCodeKey, "2140000000");

            return await ResolveCashLikeAccountIdAsync(MapPaymentTypeToMethod(paymentType), usePosCash);
        }

        private async Task<Dictionary<string, int>> ResolveInvoiceAccountIdsAsync(InvoiceWriteDto invoice)
        {
            var isPurchaseSide = invoice.InvoiceType is InvoiceType.Purchase or InvoiceType.PurchaseReturn;
            var usePosCash = invoice.IsPOS == true || invoice.CashierSessionId.HasValue;
            var settlementKeys = invoice.Payments?.Where(payment => payment.Amount > 0m)
                .Select(payment => GetSettlementAccountCodeKey(payment.PaymentType, isPurchaseSide, usePosCash))
                .Distinct()
                .ToList() ?? new List<string>();
            if (settlementKeys.Count == 0)
                settlementKeys.Add(GetSettlementAccountCodeKey(invoice.PaymentType, isPurchaseSide, usePosCash));

            var requiredCodes = new Dictionary<string, string>
            {
                [SalesRevenueAccountCodeKey] = "4110000000",
                [SalesReturnsAccountCodeKey] = "4120000000",
                [SalesDiscountAccountCodeKey] = "4130000000",
                [PurchaseDiscountAccountCodeKey] = "1200000000",
                [InventoryAccountCodeKey] = "1150000000",
                [CostOfGoodsSoldAccountCodeKey] = "5110000000",
                [OutputTaxAccountCodeKey] = "2120000000",
                [InputTaxAccountCodeKey] = "1160000000"
            };

            foreach (var settlementKey in settlementKeys)
            {
                requiredCodes[settlementKey] = settlementKey switch
                {
                    AccountsPayableAccountCodeKey => "2110000000",
                    AccountsReceivableAccountCodeKey => "1140000000",
                    IssuedChecksPayableAccountCodeKey => "2140000000",
                    ChecksInHandAccountCodeKey => "1180000000",
                    CashMainAccountCodeKey => "1110000000",
                    PosCashAccountCodeKey => "1120000000",
                    VisaReceivableAccountCodeKey => "1210000000",
                    MasterReceivableAccountCodeKey => "1210000000",
                    BankAccountCodeKey => "1130000000",
                    MobileWalletAccountCodeKey => "1190000000",
                    _ => "1110000000"
                };
            }

            var accountIds = new Dictionary<string, int>();
            foreach (var pair in requiredCodes)
                accountIds[pair.Key] = await _postingMappings.ResolveAccountIdAsync(
                    ResolveOperationKey(pair.Key), pair.Key, pair.Value, invoice.DocumentDate ?? DateTime.Now);

            return accountIds;
        }

        private static List<PaymentAllocation> GetPaymentAllocations(InvoiceWriteDto invoice)
        {
            var total = Math.Abs(invoice.TotalAmount);
            var payments = invoice.Payments?.Where(payment => payment.Amount > 0m).ToList();
            if (payments == null || payments.Count == 0)
            {
                return new List<PaymentAllocation>
                {
                    new(invoice.PaymentType ?? PaymentType.Cash, 1m)
                };
            }

            if (total == 0m)
                return payments.Select(payment => new PaymentAllocation(payment.PaymentType, 0m)).ToList();

            return payments
                .Select(payment => new PaymentAllocation(payment.PaymentType, payment.Amount / total))
                .ToList();
        }

        private static IReadOnlyList<decimal> AllocateSettlementAmount(
            decimal amount,
            IReadOnlyList<PaymentAllocation> paymentAllocations)
        {
            if (paymentAllocations.Count == 0)
                return Array.Empty<decimal>();

            var allocated = new decimal[paymentAllocations.Count];
            var remaining = decimal.Round(amount, 3, MidpointRounding.AwayFromZero);

            for (var index = 0; index < paymentAllocations.Count; index++)
            {
                if (index == paymentAllocations.Count - 1)
                {
                    allocated[index] = decimal.Round(remaining, 3, MidpointRounding.AwayFromZero);
                    break;
                }

                var shareAmount = decimal.Round(
                    amount * paymentAllocations[index].Share,
                    3,
                    MidpointRounding.AwayFromZero);

                allocated[index] = shareAmount;
                remaining -= shareAmount;
            }

            return allocated;
        }

        private static string GetSettlementAccountCodeKey(PaymentType? paymentType, bool isPurchaseSide, bool usePosCash)
        {
            if (paymentType == PaymentType.Credit)
                return isPurchaseSide ? AccountsPayableAccountCodeKey : AccountsReceivableAccountCodeKey;

            if (paymentType == PaymentType.Check && isPurchaseSide)
                return IssuedChecksPayableAccountCodeKey;

            return MapPaymentTypeToMethod(paymentType) switch
            {
                PaymentMethod.Cash => usePosCash ? PosCashAccountCodeKey : CashMainAccountCodeKey,
                PaymentMethod.Credit => AccountsReceivableAccountCodeKey,
                PaymentMethod.Check => ChecksInHandAccountCodeKey,
                PaymentMethod.Visa => VisaReceivableAccountCodeKey,
                PaymentMethod.Master => MasterReceivableAccountCodeKey,
                PaymentMethod.MobilePayment => MobileWalletAccountCodeKey,
                _ => BankAccountCodeKey
            };
        }

        private async Task<int> ResolveCashLikeAccountIdAsync(PaymentMethod? method, bool usePosCash = false)
        {
            return method switch
            {
                PaymentMethod.Cash => await ResolveSystemAccountIdAsync(usePosCash ? PosCashAccountCodeKey : CashMainAccountCodeKey, usePosCash ? "1120000000" : "1110000000"),
                PaymentMethod.Credit => await ResolveSystemAccountIdAsync(AccountsReceivableAccountCodeKey, "1140000000"),
                PaymentMethod.Check => await ResolveSystemAccountIdAsync(ChecksInHandAccountCodeKey, "1180000000"),
                PaymentMethod.Visa => await ResolveSystemAccountIdAsync(VisaReceivableAccountCodeKey, "1210000000"),
                PaymentMethod.Master => await ResolveSystemAccountIdAsync(MasterReceivableAccountCodeKey, "1210000000"),
                PaymentMethod.MobilePayment => await ResolveSystemAccountIdAsync(MobileWalletAccountCodeKey, "1190000000"),
                _ => await ResolveSystemAccountIdAsync(BankAccountCodeKey, "1130000000")
            };
        }

        private async Task<int> ResolveFinancialCounterpartAccountIdAsync(FinancialPostDto transaction)
        {
            if (transaction.CounterpartAccountId.HasValue)
                return transaction.CounterpartAccountId.Value;

            var reason = transaction.ReasonCode;
            if (string.Equals(reason, FinancialReasonCode.CustomerDebtReceipt, StringComparison.OrdinalIgnoreCase)
                && transaction.CustomerId.HasValue)
                return await ResolveSystemAccountIdAsync(AccountsReceivableAccountCodeKey, "1140000000");
            if (string.Equals(reason, FinancialReasonCode.SupplierDebtPayment, StringComparison.OrdinalIgnoreCase)
                && transaction.SupplierId.HasValue)
                return await ResolveSystemAccountIdAsync(AccountsPayableAccountCodeKey, "2110000000");
            if (string.Equals(reason, FinancialReasonCode.SupplierRefund, StringComparison.OrdinalIgnoreCase)
                && transaction.SupplierId.HasValue)
                return await ResolveSystemAccountIdAsync(AccountsPayableAccountCodeKey, "2110000000");
            if (string.Equals(reason, FinancialReasonCode.OwnerFunding, StringComparison.OrdinalIgnoreCase))
                return await ResolveSystemAccountIdAsync(OwnerEquityAccountCodeKey, "3110000000");
            if (string.Equals(reason, FinancialReasonCode.EmployeeAdvance, StringComparison.OrdinalIgnoreCase))
                return await ResolveSystemAccountIdAsync(OtherReceivablesAccountCodeKey, "1170000000");
            if (string.Equals(reason, FinancialReasonCode.OtherExpense, StringComparison.OrdinalIgnoreCase)
                || string.Equals(reason, FinancialReasonCode.DefaultPayment, StringComparison.OrdinalIgnoreCase))
                return await ResolveSystemAccountIdAsync(GeneralExpenseAccountCodeKey, "5130000000");
            if (string.Equals(reason, FinancialReasonCode.OtherReceipt, StringComparison.OrdinalIgnoreCase)
                || string.Equals(reason, FinancialReasonCode.DefaultReceipt, StringComparison.OrdinalIgnoreCase))
                return await ResolveSystemAccountIdAsync(OtherReceivablesAccountCodeKey, "1170000000");

            return transaction.SourceType switch
            {
                FinancialSourceType.ReceiptVoucher => await ResolveSystemAccountIdAsync(AccountsReceivableAccountCodeKey, "1140000000"),
                FinancialSourceType.PaymentVoucher => await ResolveSystemAccountIdAsync(AccountsPayableAccountCodeKey, "2110000000"),
                FinancialSourceType.Expense => await ResolveSystemAccountIdAsync(GeneralExpenseAccountCodeKey, "5130000000"),
                FinancialSourceType.SessionOpening => await ResolveOperationAccountIdAsync("Cashier.Opening", OtherPayablesAccountCodeKey, "2130000000", transaction.TransactionDate),
                FinancialSourceType.SessionClosing => await ResolveOperationAccountIdAsync("Cashier.Closing", OtherPayablesAccountCodeKey, "2130000000", transaction.TransactionDate),
                FinancialSourceType.Manual when transaction.Direction == TransactionDirection.In => await ResolveSystemAccountIdAsync(OtherReceivablesAccountCodeKey, "1170000000"),
                FinancialSourceType.Manual => await ResolveSystemAccountIdAsync(OtherPayablesAccountCodeKey, "2130000000"),
                _ when transaction.Direction == TransactionDirection.In => await ResolveSystemAccountIdAsync(OtherReceivablesAccountCodeKey, "1170000000"),
                _ => await ResolveSystemAccountIdAsync(GeneralExpenseAccountCodeKey, "5130000000")
            };
        }

        private static bool ShouldSkipFinancialJournal(FinancialSourceType sourceType)
        {
            return sourceType is FinancialSourceType.SaleInvoice
                or FinancialSourceType.PosSaleInvoice
                or FinancialSourceType.PurchaseInvoice
                or FinancialSourceType.SaleReturn
                or FinancialSourceType.PurchaseReturn
                or FinancialSourceType.ReceiptVoucher
                or FinancialSourceType.PaymentVoucher;
        }

        private static string BuildInvoiceDescription(InvoiceWriteDto invoice)
        {
            var channel = invoice.IsPOS == true ? "POS" : "Invoice";
            return AppendCheckDetails($"{channel} {invoice.InvoiceType} #{invoice.InvoiceNumber}", invoice.Checks);
        }

        private static string BuildFinancialDescription(FinancialPostDto transaction, int transactionId)
        {
            return $"{transaction.SourceType} #{transactionId}";
        }

        private static string BuildVoucherDescription(VoucherWriteDto voucher)
        {
            return AppendCheckDetails(
                $"Voucher {voucher.VoucherType} #{voucher.VoucherNumber ?? voucher.Id.ToString()}",
                voucher.Checks);
        }

        private static string AppendCheckDetails(string description, IEnumerable<CheckWriteDto>? checks)
        {
            var checkNumbers = checks?
                .Where(x => !string.IsNullOrWhiteSpace(x.CheckNumber))
                .Select(x => x.CheckNumber.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            return checkNumbers is { Count: > 0 }
                ? $"{description} Check Number {string.Join(", ", checkNumbers)}"
                : description;
        }

        private static string BuildStockDocumentDescription(StockDocumentWriteDto document)
        {
            return $"Stock document {document.Type} #{document.DocumentNumber}";
        }

        private static PaymentMethod? MapPaymentTypeToMethod(PaymentType? paymentType)
        {
            return paymentType switch
            {
                PaymentType.Cash => PaymentMethod.Cash,
                PaymentType.Visa => PaymentMethod.Visa,
                PaymentType.Master => PaymentMethod.Master,
                PaymentType.Debit => PaymentMethod.BankTransfer,
                PaymentType.Check => PaymentMethod.Check,
                PaymentType.MobilePayment => PaymentMethod.MobilePayment,
                PaymentType.Credit => PaymentMethod.Credit,
                PaymentType.InsuranceReceivable => PaymentMethod.Credit,
                _ => PaymentMethod.Cash
            };
        }

        private async Task<int> GetAccountIdByCodeAsync(string code)
        {
            code = NormalizeAccountCode(code);

            var accountId = await _uow.Accounts.GetAllAsQueryable()
                .Where(x => (x.Code == code || x.AccountCode == code) && x.IsActive && x.IsPosting)
                .Select(x => x.Id)
                .FirstOrDefaultAsync();

            if (accountId == 0)
                throw new InvalidOperationException($"Accounting setup is incomplete. Account code '{code}' is missing.");

            return accountId;
        }

        private async Task<int> ResolveSystemAccountIdAsync(string key, string fallbackCode)
        {
            return await _postingMappings.ResolveAccountIdAsync(ResolveOperationKey(key), key, fallbackCode, DateTime.Now);
        }

        private async Task<int> ResolveOperationAccountIdAsync(string operationKey, string fallbackSettingKey, string fallbackCode, DateTime postingDate)
        {
            return await _postingMappings.ResolveAccountIdAsync(operationKey, fallbackSettingKey, fallbackCode, postingDate == default ? DateTime.Now : postingDate);
        }

        private static string ResolveOperationKey(string settingKey) => settingKey switch
        {
            CashMainAccountCodeKey => "Cash.Main",
            PosCashAccountCodeKey => "Sales.Pos.Cash",
            VisaReceivableAccountCodeKey => "Sales.Pos.Visa",
            MasterReceivableAccountCodeKey => "Payments.Master",
            MobileWalletAccountCodeKey => "Sales.Pos.Mobile",
            BankAccountCodeKey => "Sales.Pos.Bank",
            ChecksInHandAccountCodeKey => "Sales.Pos.Check",
            IssuedChecksPayableAccountCodeKey => "Checks.Issued",
            OtherReceivablesAccountCodeKey => "Receivables.Other",
            OwnerEquityAccountCodeKey => "Equity.OwnerFunding",
            SalesRevenueAccountCodeKey => "Sales.Revenue",
            SalesReturnsAccountCodeKey => "Sales.Returns",
            SalesDiscountAccountCodeKey => "Sales.Discount",
            AccountsPayableAccountCodeKey => "Purchases.Payable",
            PurchaseDiscountAccountCodeKey => "Purchases.Discount",
            InventoryAccountCodeKey => "Inventory.Stock",
            CostOfGoodsSoldAccountCodeKey => "Inventory.Cogs",
            StockGainAccountCodeKey => "Inventory.Gain",
            StockLossAccountCodeKey => "Inventory.Loss",
            OutputTaxAccountCodeKey => "Tax.Output",
            InputTaxAccountCodeKey => "Tax.Input",
            AccountsReceivableAccountCodeKey => "Receivables.Customers",
            GeneralExpenseAccountCodeKey => "Expenses.General",
            OtherPayablesAccountCodeKey => "Payables.Other",
            InternalConsumptionAccountCodeKey => "Inventory.InternalConsumption",
            _ => settingKey
        };

        private static string NormalizeAccountCode(string code)
        {
            if (string.IsNullOrWhiteSpace(code))
                return code;

            var trimmed = code.Trim();
            if (AccountCodeHelper.IsFlatAccountCode(trimmed))
                return trimmed;

            return LegacyAccountCodeMap.TryGetValue(trimmed, out var mappedCode)
                ? mappedCode
                : trimmed;
        }

        private async Task EnsureDefaultAccountSettingsAsync(DateTime now)
        {
            var defaults = new Dictionary<string, (string Value, string Description)>
            {
                [CashMainAccountCodeKey] = ("1110000000", "Default cash account code for accounting posting."),
                [BankAccountCodeKey] = ("1130000000", "Default bank account code for accounting posting."),
                [VisaReceivableAccountCodeKey] = ("1210000000", "Default Visa receivable account code for unsettled card payments."),
                [MasterReceivableAccountCodeKey] = ("1210000000", "Default MasterCard receivable account code for unsettled card payments."),
                [MobileWalletAccountCodeKey] = ("1190000000", "Default mobile wallet receivable account code for accounting posting."),
                [AccountsReceivableAccountCodeKey] = ("1140000000", "Default accounts receivable account code for accounting posting."),
                [InputTaxAccountCodeKey] = ("1160000000", "Default input tax account code for accounting posting."),
                [InventoryAccountCodeKey] = ("1150000000", "Default inventory account code for accounting posting."),
                [ChecksInHandAccountCodeKey] = ("1180000000", "Default checks in hand account code for accounting posting."),
                [ChecksUnderCollectionAccountCodeKey] = ("1181000000", "Default checks under collection account code for deposited checks."),
                [IssuedChecksPayableAccountCodeKey] = ("2140000000", "Default issued checks payable account code for accounting posting."),
                [OtherReceivablesAccountCodeKey] = ("1170000000", "Default other receivables account code for accounting posting."),
                [OwnerEquityAccountCodeKey] = ("3110000000", "Default owner equity account code for owner funding receipts."),
                [AccountsPayableAccountCodeKey] = ("2110000000", "Default accounts payable account code for accounting posting."),
                [OutputTaxAccountCodeKey] = ("2120000000", "Default output tax account code for accounting posting."),
                [OtherPayablesAccountCodeKey] = ("2130000000", "Default other payables account code for accounting posting."),
                [SalesRevenueAccountCodeKey] = ("4110000000", "Default sales revenue account code for accounting posting."),
                [SalesReturnsAccountCodeKey] = ("4120000000", "Default sales returns account code for accounting posting."),
                [SalesDiscountAccountCodeKey] = ("4130000000", "Default sales discount account code for accounting posting."),
                [PurchaseDiscountAccountCodeKey] = ("1200000000", "Default purchase discount account used to reduce inventory cost."),
                [StockGainAccountCodeKey] = ("4140000000", "Default stock gain account code for accounting posting."),
                [CostOfGoodsSoldAccountCodeKey] = ("5110000000", "Default cost of goods sold account code for accounting posting."),
                [GeneralExpenseAccountCodeKey] = ("5130000000", "Default general expense account code for accounting posting."),
                [StockLossAccountCodeKey] = ("5120000000", "Default stock loss account code for accounting posting."),
                [PosCashAccountCodeKey] = ("1120000000", "Default POS cash account code for accounting posting."),
                [InternalConsumptionAccountCodeKey] = ("5140000000", "Default internal consumption account code for stock out posting.")
            };

            var legacyDefaultCodes = new HashSet<string>
            {
                "1000", "1100", "1200", "1210", "1300", "1400", "2000", "2100", "2200",
                "4000", "4100", "4200", "4300", "5000", "6000", "6100",
                "0000000001.0000000001.0000000001", "0000000001.0000000001.0000000002", "0000000001.0000000001.0000000003",
                "0000000001.0000000001.0000000004", "0000000001.0000000001.0000000005", "0000000001.0000000001.0000000006",
                "0000000001.0000000001.0000000007", "0000000002.0000000001.0000000001", "0000000002.0000000001.0000000002",
                "0000000002.0000000001.0000000003", "0000000004.0000000001.0000000001", "0000000004.0000000001.0000000002",
                "0000000004.0000000001.0000000003", "0000000004.0000000001.0000000004", "0000000005.0000000001.0000000001",
                "0000000005.0000000001.0000000002", "0000000005.0000000001.0000000003", "0000000005.0000000001.0000000004"
            };

            var existing = await _context.AppSettings
                .Where(x => defaults.Keys.Contains(x.Key))
                .ToDictionaryAsync(x => x.Key, x => x);

            foreach (var pair in defaults)
            {
                if (existing.ContainsKey(pair.Key))
                {
                    var setting = existing[pair.Key];
                    if (string.IsNullOrWhiteSpace(setting.Value) || legacyDefaultCodes.Contains(setting.Value))
                    {
                        setting.Value = pair.Value.Value;
                        setting.Description = pair.Value.Description;
                        setting.UpdatedDate = now;
                    }

                    continue;
                }

                _context.AppSettings.Add(new AppSetting
                {
                    Key = pair.Key,
                    Value = pair.Value.Value,
                    Description = pair.Value.Description,
                    CreatedDate = now,
                    UpdatedDate = now
                });
            }

            await _context.SaveChangesAsync();
        }

        private async Task<int> ResolveVoucherSettlementAccountIdAsync(VoucherWriteDto voucher)
        {
            if (voucher.SettlementAccountId is int settlementAccountId)
                return settlementAccountId;

            var method = MapPaymentTypeToMethod(voucher.PaymentType);
            if (voucher.VoucherType == VoucherType.Payment && method == PaymentMethod.Check)
                return await ResolveSystemAccountIdAsync(IssuedChecksPayableAccountCodeKey, "2140000000");
            return await ResolveCashLikeAccountIdAsync(method, voucher.CashierSessionId.HasValue);
        }

        private async Task<int> ResolveVoucherCounterpartAccountIdAsync(VoucherWriteDto voucher)
        {
            if (voucher.CounterpartAccountId is int counterpartAccountId)
                return counterpartAccountId;

            var reason = voucher.ReasonCode;
            if ((string.Equals(reason, FinancialReasonCode.CustomerDebtReceipt, StringComparison.OrdinalIgnoreCase)
                    || (string.IsNullOrWhiteSpace(reason) && voucher.VoucherType == VoucherType.Receipt))
                && voucher.CustomerId.HasValue)
                return await ResolveSystemAccountIdAsync(AccountsReceivableAccountCodeKey, "1140000000");

            if ((string.Equals(reason, FinancialReasonCode.SupplierDebtPayment, StringComparison.OrdinalIgnoreCase)
                    || (string.IsNullOrWhiteSpace(reason) && voucher.VoucherType == VoucherType.Payment))
                && voucher.SupplierId.HasValue)
                return await ResolveSystemAccountIdAsync(AccountsPayableAccountCodeKey, "2110000000");

            if (string.Equals(reason, FinancialReasonCode.OwnerFunding, StringComparison.OrdinalIgnoreCase))
                return await ResolveSystemAccountIdAsync(OwnerEquityAccountCodeKey, "3110000000");
            if (string.Equals(reason, FinancialReasonCode.EmployeeAdvance, StringComparison.OrdinalIgnoreCase)
                || string.Equals(reason, FinancialReasonCode.OtherReceipt, StringComparison.OrdinalIgnoreCase)
                || string.Equals(reason, FinancialReasonCode.DefaultReceipt, StringComparison.OrdinalIgnoreCase))
                return await ResolveSystemAccountIdAsync(OtherReceivablesAccountCodeKey, "1170000000");
            if (string.Equals(reason, FinancialReasonCode.OtherExpense, StringComparison.OrdinalIgnoreCase)
                || string.Equals(reason, FinancialReasonCode.DefaultPayment, StringComparison.OrdinalIgnoreCase))
                return await ResolveSystemAccountIdAsync(GeneralExpenseAccountCodeKey, "5130000000");

            return voucher.VoucherType switch
            {
                VoucherType.Receipt => await ResolveSystemAccountIdAsync(OtherReceivablesAccountCodeKey, "1170000000"),
                VoucherType.Payment => await ResolveSystemAccountIdAsync(GeneralExpenseAccountCodeKey, "5130000000"),
                _ => await ResolveSystemAccountIdAsync(GeneralExpenseAccountCodeKey, "5130000000")
            };
        }

        private static readonly object WarehouseCostCenterLock = new();
        private static Dictionary<int, int>? _warehouseCostCenters;
        private static DateTime _warehouseCostCentersLoadedAtUtc;

        /// <summary>Call after a warehouse card is saved so the next entry reads its new center.</summary>
        public static void ResetWarehouseCostCenterCache()
        {
            lock (WarehouseCostCenterLock)
            {
                _warehouseCostCenters = null;
            }
        }

        /// <summary>
        /// The active cost center of a warehouse, or null. The map is kept for 60 seconds.
        /// Any failure means "no center": it must never fail the posting of a document.
        /// </summary>
        private async Task<int?> ResolveWarehouseCostCenterIdAsync(int warehouseId)
        {
            try
            {
                Dictionary<int, int>? map;
                lock (WarehouseCostCenterLock)
                {
                    map = _warehouseCostCenters != null
                          && (DateTime.UtcNow - _warehouseCostCentersLoadedAtUtc) < TimeSpan.FromSeconds(60)
                        ? _warehouseCostCenters
                        : null;
                }

                if (map == null)
                {
                    map = await (
                            from warehouse in _context.Set<RaccoonWarehouse.Domain.Warehouses.Warehouse>().AsNoTracking()
                            join center in _context.CostCenters.AsNoTracking()
                                on warehouse.CostCenterId equals (int?)center.Id
                            where center.IsActive
                            select new { warehouse.Id, CostCenterId = center.Id })
                        .ToDictionaryAsync(x => x.Id, x => x.CostCenterId);

                    lock (WarehouseCostCenterLock)
                    {
                        _warehouseCostCenters = map;
                        _warehouseCostCentersLoadedAtUtc = DateTime.UtcNow;
                    }
                }

                return map.TryGetValue(warehouseId, out var costCenterId) ? costCenterId : null;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Accounting] Warehouse cost center was not resolved: {ex.Message}");
                return null;
            }
        }

        private static void AddDebit(
            List<JournalEntryLineWriteDto> lines,
            int accountId,
            decimal amount,
            string description,
            int? customerId = null,
            int? supplierId = null)
        {
            if (amount <= 0)
                return;

            lines.Add(new JournalEntryLineWriteDto
            {
                AccountId = accountId,
                CustomerId = customerId,
                SupplierId = supplierId,
                Debit = amount,
                Credit = 0m,
                Description = description
            });
        }

        private static void AddCredit(
            List<JournalEntryLineWriteDto> lines,
            int accountId,
            decimal amount,
            string description,
            int? customerId = null,
            int? supplierId = null)
        {
            if (amount <= 0)
                return;

            lines.Add(new JournalEntryLineWriteDto
            {
                AccountId = accountId,
                CustomerId = customerId,
                SupplierId = supplierId,
                Debit = 0m,
                Credit = amount,
                Description = description
            });
        }

        private async Task EnsureStandardDefaultAccountsAsync()
        {
            var now = GetJordanNow();
            var seeds = new[]
            {
                new { Code = "1000000000", LegacyCode = "1", ParentCode = (string?)null, NameAr = "الأصول", NameEn = "Assets", Description = "الحساب الرئيسي للأصول", AccountType = AccountType.Asset, NormalBalance = NormalBalanceType.Debit, Level = 1, IsPosting = false, AllowManualEntry = false },
                new { Code = "1100000000", LegacyCode = "11", ParentCode = (string?)"1000000000", NameAr = "الأصول المتداولة", NameEn = "Current Assets", Description = "الأصول المتداولة", AccountType = AccountType.Asset, NormalBalance = NormalBalanceType.Debit, Level = 2, IsPosting = false, AllowManualEntry = false },
                new { Code = "1101000000", LegacyCode = "111", ParentCode = (string?)"1100000000", NameAr = "الصناديق", NameEn = "Cash", Description = "مجموعة الصناديق النقدية", AccountType = AccountType.Asset, NormalBalance = NormalBalanceType.Debit, Level = 3, IsPosting = false, AllowManualEntry = false },
                new { Code = "1102000000", LegacyCode = "112", ParentCode = (string?)"1100000000", NameAr = "البنوك", NameEn = "Banks", Description = "مجموعة الحسابات البنكية", AccountType = AccountType.Asset, NormalBalance = NormalBalanceType.Debit, Level = 3, IsPosting = false, AllowManualEntry = false },
                new { Code = "1103000000", LegacyCode = "113", ParentCode = (string?)"1100000000", NameAr = "الشيكات الواردة", NameEn = "Incoming Cheques", Description = "مجموعة الشيكات الواردة", AccountType = AccountType.Asset, NormalBalance = NormalBalanceType.Debit, Level = 3, IsPosting = false, AllowManualEntry = false },
                new { Code = "1110000000", LegacyCode = "1101", ParentCode = (string?)"1101000000", NameAr = "الصندوق الرئيسي", NameEn = "Main Cash", Description = "الصندوق الرئيسي للمنشأة", AccountType = AccountType.Asset, NormalBalance = NormalBalanceType.Debit, Level = 4, IsPosting = true, AllowManualEntry = true },
                new { Code = "1120000000", LegacyCode = "1102", ParentCode = (string?)"1101000000", NameAr = "صندوق نقطة البيع", NameEn = "POS Cash", Description = "صندوق نقطة البيع", AccountType = AccountType.Asset, NormalBalance = NormalBalanceType.Debit, Level = 4, IsPosting = true, AllowManualEntry = true },
                new { Code = "1130000000", LegacyCode = "1103", ParentCode = (string?)"1102000000", NameAr = "البنك", NameEn = "Bank", Description = "الحسابات البنكية", AccountType = AccountType.Asset, NormalBalance = NormalBalanceType.Debit, Level = 4, IsPosting = true, AllowManualEntry = true },
                new { Code = "1180000000", LegacyCode = "1118", ParentCode = (string?)"1103000000", NameAr = "صندوق الشيكات", NameEn = "Cheque Holding", Description = "الشيكات الواردة قبل الإيداع", AccountType = AccountType.Asset, NormalBalance = NormalBalanceType.Debit, Level = 4, IsPosting = true, AllowManualEntry = true },
                new { Code = "1181000000", LegacyCode = "1119", ParentCode = (string?)"1103000000", NameAr = "شيكات تحت التحصيل", NameEn = "Cheques Under Collection", Description = "الشيكات المودعة قيد التحصيل", AccountType = AccountType.Asset, NormalBalance = NormalBalanceType.Debit, Level = 4, IsPosting = true, AllowManualEntry = true },
                new { Code = "1140000000", LegacyCode = "1104", ParentCode = (string?)"1100000000", NameAr = "الذمم المدينة - الزبائن", NameEn = "Accounts Receivable - Customers", Description = "ذمم الزبائن", AccountType = AccountType.Asset, NormalBalance = NormalBalanceType.Debit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "1150000000", LegacyCode = "1105", ParentCode = (string?)"1100000000", NameAr = "المخزون", NameEn = "Inventory", Description = "قيمة المخزون", AccountType = AccountType.Asset, NormalBalance = NormalBalanceType.Debit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "1160000000", LegacyCode = "1106", ParentCode = (string?)"1100000000", NameAr = "ضريبة المدخلات القابلة للخصم", NameEn = "Recoverable Input Tax", Description = "ضريبة مدخلات المشتريات القابلة للخصم", AccountType = AccountType.Asset, NormalBalance = NormalBalanceType.Debit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "1170000000", LegacyCode = "1107", ParentCode = (string?)"1100000000", NameAr = "ذمم مدينة أخرى", NameEn = "Other Receivables", Description = "ذمم مدينة أخرى", AccountType = AccountType.Asset, NormalBalance = NormalBalanceType.Debit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "1190000000", LegacyCode = "1109", ParentCode = (string?)"1100000000", NameAr = "محافظ إلكترونية تحت التحصيل", NameEn = "Mobile Wallets Receivable", Description = "مبالغ المحافظ الإلكترونية غير المسددة للبنك بعد", AccountType = AccountType.Asset, NormalBalance = NormalBalanceType.Debit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "1200000000", LegacyCode = "1110", ParentCode = (string?)"1100000000", NameAr = "خصومات المشتريات - تخفيض تكلفة المخزون", NameEn = "Purchase Discounts - Inventory Cost Reduction", Description = "حساب مقابل للأصل لتخفيض تكلفة المخزون، وليس إيرادًا", AccountType = AccountType.Asset, NormalBalance = NormalBalanceType.Credit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "1210000000", LegacyCode = "1111", ParentCode = (string?)"1100000000", NameAr = "بطاقات Visa تحت التحصيل", NameEn = "Visa Receivable", Description = "مبالغ Visa غير المسددة للبنك بعد", AccountType = AccountType.Asset, NormalBalance = NormalBalanceType.Debit, Level = 3, IsPosting = true, AllowManualEntry = true },

                new { Code = "2000000000", LegacyCode = "2", ParentCode = (string?)null, NameAr = "الخصوم", NameEn = "Liabilities", Description = "الحساب الرئيسي للخصوم", AccountType = AccountType.Liability, NormalBalance = NormalBalanceType.Credit, Level = 1, IsPosting = false, AllowManualEntry = false },
                new { Code = "2100000000", LegacyCode = "21", ParentCode = (string?)"2000000000", NameAr = "الخصوم المتداولة", NameEn = "Current Liabilities", Description = "الخصوم المتداولة", AccountType = AccountType.Liability, NormalBalance = NormalBalanceType.Credit, Level = 2, IsPosting = false, AllowManualEntry = false },
                new { Code = "2105000000", LegacyCode = "215", ParentCode = (string?)"2100000000", NameAr = "ضرائب مستحقة", NameEn = "Taxes Payable", Description = "مجموعة الضرائب المستحقة", AccountType = AccountType.Liability, NormalBalance = NormalBalanceType.Credit, Level = 3, IsPosting = false, AllowManualEntry = false },
                new { Code = "2110000000", LegacyCode = "2101", ParentCode = (string?)"2100000000", NameAr = "الذمم الدائنة - الموردين", NameEn = "Accounts Payable - Suppliers", Description = "ذمم الموردين", AccountType = AccountType.Liability, NormalBalance = NormalBalanceType.Credit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "2120000000", LegacyCode = "2102", ParentCode = (string?)"2105000000", NameAr = "ضريبة المخرجات", NameEn = "Output Tax", Description = "ضريبة المخرجات المستحقة على المبيعات", AccountType = AccountType.Liability, NormalBalance = NormalBalanceType.Credit, Level = 4, IsPosting = true, AllowManualEntry = true },
                new { Code = "2121000000", LegacyCode = "2105", ParentCode = (string?)"2105000000", NameAr = "ضريبة مبيعات مستحقة التسديد", NameEn = "Sales Tax Payable for Settlement", Description = "حساب تسوية ضريبة المبيعات عند وجود عملية تسوية صريحة", AccountType = AccountType.Liability, NormalBalance = NormalBalanceType.Credit, Level = 4, IsPosting = true, AllowManualEntry = true },
                new { Code = "2130000000", LegacyCode = "2103", ParentCode = (string?)"2100000000", NameAr = "ذمم دائنة أخرى", NameEn = "Other Payables", Description = "ذمم دائنة أخرى", AccountType = AccountType.Liability, NormalBalance = NormalBalanceType.Credit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "2140000000", LegacyCode = "2104", ParentCode = (string?)"2100000000", NameAr = "شيكات صادرة مستحقة", NameEn = "Issued Checks Payable", Description = "الشيكات الصادرة التي لم تتم تصفيتها بعد", AccountType = AccountType.Liability, NormalBalance = NormalBalanceType.Credit, Level = 3, IsPosting = true, AllowManualEntry = true },

                new { Code = "3000000000", LegacyCode = "3", ParentCode = (string?)null, NameAr = "حقوق الملكية", NameEn = "Equity", Description = "الحساب الرئيسي لحقوق الملكية", AccountType = AccountType.Equity, NormalBalance = NormalBalanceType.Credit, Level = 1, IsPosting = false, AllowManualEntry = false },
                new { Code = "3100000000", LegacyCode = "31", ParentCode = (string?)"3000000000", NameAr = "حقوق الملكية", NameEn = "Owner Equity", Description = "مجموعة حقوق الملكية", AccountType = AccountType.Equity, NormalBalance = NormalBalanceType.Credit, Level = 2, IsPosting = false, AllowManualEntry = false },
                new { Code = "3110000000", LegacyCode = "3101", ParentCode = (string?)"3100000000", NameAr = "رأس المال", NameEn = "Capital", Description = "رأس مال المنشأة", AccountType = AccountType.Equity, NormalBalance = NormalBalanceType.Credit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "3120000000", LegacyCode = "3102", ParentCode = (string?)"3100000000", NameAr = "الأرباح المحتجزة", NameEn = "Retained Earnings", Description = "الأرباح المرحلة", AccountType = AccountType.Equity, NormalBalance = NormalBalanceType.Credit, Level = 3, IsPosting = true, AllowManualEntry = true },

                new { Code = "4000000000", LegacyCode = "4", ParentCode = (string?)null, NameAr = "الإيرادات", NameEn = "Revenue", Description = "الحساب الرئيسي للإيرادات", AccountType = AccountType.Revenue, NormalBalance = NormalBalanceType.Credit, Level = 1, IsPosting = false, AllowManualEntry = false },
                new { Code = "4100000000", LegacyCode = "41", ParentCode = (string?)"4000000000", NameAr = "إيرادات التشغيل", NameEn = "Operating Revenue", Description = "إيرادات النشاط", AccountType = AccountType.Revenue, NormalBalance = NormalBalanceType.Credit, Level = 2, IsPosting = false, AllowManualEntry = false },
                new { Code = "4110000000", LegacyCode = "4101", ParentCode = (string?)"4100000000", NameAr = "المبيعات", NameEn = "Sales", Description = "إيراد المبيعات", AccountType = AccountType.Revenue, NormalBalance = NormalBalanceType.Credit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "4120000000", LegacyCode = "4102", ParentCode = (string?)"4100000000", NameAr = "مردودات المبيعات", NameEn = "Sales Returns", Description = "مردودات المبيعات", AccountType = AccountType.Revenue, NormalBalance = NormalBalanceType.Debit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "4130000000", LegacyCode = "4103", ParentCode = (string?)"4100000000", NameAr = "خصومات المبيعات", NameEn = "Sales Discounts", Description = "خصومات المبيعات", AccountType = AccountType.Revenue, NormalBalance = NormalBalanceType.Debit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "4140000000", LegacyCode = "4104", ParentCode = (string?)"4100000000", NameAr = "أرباح تسويات المخزون", NameEn = "Inventory Adjustment Gains", Description = "أرباح تسويات المخزون", AccountType = AccountType.Revenue, NormalBalance = NormalBalanceType.Credit, Level = 3, IsPosting = true, AllowManualEntry = true },

                new { Code = "5000000000", LegacyCode = "5", ParentCode = (string?)null, NameAr = "المصروفات", NameEn = "Expenses", Description = "الحساب الرئيسي للمصروفات", AccountType = AccountType.Expense, NormalBalance = NormalBalanceType.Debit, Level = 1, IsPosting = false, AllowManualEntry = false },
                new { Code = "5100000000", LegacyCode = "51", ParentCode = (string?)"5000000000", NameAr = "المصروفات التشغيلية", NameEn = "Operating Expenses", Description = "مجموعة المصروفات التشغيلية", AccountType = AccountType.Expense, NormalBalance = NormalBalanceType.Debit, Level = 2, IsPosting = false, AllowManualEntry = false },
                new { Code = "5110000000", LegacyCode = "5101", ParentCode = (string?)"5100000000", NameAr = "تكلفة البضاعة المباعة", NameEn = "Cost of Goods Sold", Description = "تكلفة البضاعة المباعة", AccountType = AccountType.Expense, NormalBalance = NormalBalanceType.Debit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "5120000000", LegacyCode = "5102", ParentCode = (string?)"5100000000", NameAr = "خسائر التالف", NameEn = "Damaged Stock Loss", Description = "خسائر التالف والمخزون الهالك", AccountType = AccountType.Expense, NormalBalance = NormalBalanceType.Debit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "5130000000", LegacyCode = "6101", ParentCode = (string?)"5100000000", NameAr = "المصروفات العامة", NameEn = "General Expenses", Description = "المصروفات العامة", AccountType = AccountType.Expense, NormalBalance = NormalBalanceType.Debit, Level = 3, IsPosting = true, AllowManualEntry = true },
                new { Code = "5140000000", LegacyCode = "6102", ParentCode = (string?)"5100000000", NameAr = "استهلاك داخلي", NameEn = "Internal Consumption", Description = "استهلاك داخلي للمخزون", AccountType = AccountType.Expense, NormalBalance = NormalBalanceType.Debit, Level = 3, IsPosting = true, AllowManualEntry = true }
            };

            var existingAccounts = await _context.Accounts.ToListAsync();

            Account? FindMatchingAccount(string code)
            {
                return existingAccounts.FirstOrDefault(x =>
                    string.Equals(NormalizeAccountCode(x.Code), code, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(NormalizeAccountCode(x.AccountCode), code, StringComparison.OrdinalIgnoreCase));
            }

            foreach (var seed in seeds)
            {
                var account = FindMatchingAccount(seed.Code);

                if (account == null)
                {
                    account = new Account();
                    _context.Accounts.Add(account);
                    existingAccounts.Add(account);
                }

                account.Code = seed.Code;
                account.AccountCode = seed.Code;
                account.AccountLevel = seed.Level;
                account.Level = seed.Level;
                account.AccountType = seed.AccountType;
                account.NormalBalanceType = seed.NormalBalance;
                account.IsPosting = seed.IsPosting;
                account.IsActive = true;
                account.AllowManualEntry = seed.AllowManualEntry;
                account.Name = seed.NameAr;
                account.ArabicName = seed.NameAr;
                account.EnglishName = seed.NameEn;
                account.Description = seed.Description;
                account.AccountNature = seed.NormalBalance == NormalBalanceType.Debit ? "Debit" : "Credit";
                account.AccountCategory = seed.AccountType.ToString();
                account.AccountTypeCode = seed.AccountType is AccountType.Revenue or AccountType.Expense ? "PL" : "BS";
            }

            foreach (var seed in seeds)
            {
                var account = FindMatchingAccount(seed.Code);
                if (account == null)
                    continue;

                account.ParentAccount = seed.ParentCode is null
                    ? null
                    : FindMatchingAccount(seed.ParentCode);
            }

            var legacyPurchaseDiscountAccount = FindMatchingAccount("4150000000");
            if (legacyPurchaseDiscountAccount != null)
            {
                legacyPurchaseDiscountAccount.IsActive = false;
                legacyPurchaseDiscountAccount.AllowManualEntry = false;
                legacyPurchaseDiscountAccount.Description = "Legacy purchase discount account retained for historical entries.";
            }

            await EnsureDefaultAccountSettingsAsync(now);
            await _context.SaveChangesAsync();
        }

        private sealed class AccountScopeNode
        {
            public int Id { get; set; }
            public int? ParentAccountId { get; set; }
        }

        private static HashSet<int> ResolveAccountScopeIds(int rootId, List<AccountScopeNode> nodes)
        {
            var lookup = nodes
                .Where(x => x.ParentAccountId.HasValue)
                .GroupBy(x => x.ParentAccountId!.Value)
                .ToDictionary(x => x.Key, x => x.Select(n => n.Id).ToList());

            var result = new HashSet<int>();

            void Visit(int id)
            {
                if (!result.Add(id))
                    return;

                if (lookup.TryGetValue(id, out var children))
                {
                    foreach (var childId in children)
                    {
                        Visit(childId);
                    }
                }
            }

            Visit(rootId);
            return result;
        }

        private static DateTime GetJordanNow()
        {
            var jordanTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Jordan Standard Time");
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, jordanTimeZone);
        }

        private async Task CleanupLegacyAccountChartAsync()
        {
            var allAccounts = await _context.Accounts
                .AsNoTracking()
                .Select(x => new { x.Id, x.Code, x.AccountCode, x.ParentAccountId })
                .ToListAsync();

            var legacyAccountsExist = allAccounts.Any(x => !AccountCodeHelper.IsFlatAccountCode(x.Code));

            if (!legacyAccountsExist)
            {
                return;
            }

            var newAccountIdsByCode = allAccounts
                .Where(x => AccountCodeHelper.IsFlatAccountCode(x.Code))
                .ToDictionary(x => x.Code, x => x.Id, StringComparer.OrdinalIgnoreCase);

            foreach (var (legacyCode, newCode) in LegacyAccountCodeMap)
            {
                if (!newAccountIdsByCode.TryGetValue(newCode, out var newAccountId))
                {
                    continue;
                }

                var legacyAccountIds = allAccounts
                    .Where(x => string.Equals(x.Code, legacyCode, StringComparison.OrdinalIgnoreCase)
                             || string.Equals(x.AccountCode, legacyCode, StringComparison.OrdinalIgnoreCase))
                    .Select(x => x.Id)
                    .ToList();

                foreach (var legacyAccountId in legacyAccountIds)
                {
                    await _context.JournalEntryLines
                        .Where(x => x.AccountId == legacyAccountId)
                        .ExecuteUpdateAsync(s => s.SetProperty(x => x.AccountId, newAccountId));

                    await _context.AccountOpeningBalances
                        .Where(x => x.AccountId == legacyAccountId)
                        .ExecuteUpdateAsync(s => s.SetProperty(x => x.AccountId, newAccountId));

                    await _context.RecurringJournalLines
                        .Where(x => x.AccountId == legacyAccountId)
                        .ExecuteUpdateAsync(s => s.SetProperty(x => x.AccountId, newAccountId));

                    await _context.BankAccounts
                        .Where(x => x.GlAccountId == legacyAccountId)
                        .ExecuteUpdateAsync(s => s.SetProperty(x => x.GlAccountId, newAccountId));

                    await _context.TaxRates
                        .Where(x => x.TaxAccountId == legacyAccountId)
                        .ExecuteUpdateAsync(s => s.SetProperty(x => x.TaxAccountId, newAccountId));
                }
            }

            var legacyIds = allAccounts
                .Where(x => !AccountCodeHelper.IsFlatAccountCode(x.Code))
                .Select(x => x.Id)
                .ToList();

            if (legacyIds.Count > 0)
            {
                await _context.Accounts
                    .Where(x => legacyIds.Contains(x.Id))
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.ParentAccountId, (int?)null));

                await _context.Accounts
                    .Where(x => legacyIds.Contains(x.Id))
                    .ExecuteDeleteAsync();
            }
        }

        private static readonly Dictionary<string, string> LegacyAccountCodeMap = new(StringComparer.OrdinalIgnoreCase)
        {
            ["1"] = "1000000000",
            ["11"] = "1100000000",
            ["1101"] = "1110000000",
            ["1102"] = "1120000000",
            ["1103"] = "1130000000",
            ["1104"] = "1140000000",
            ["1105"] = "1150000000",
            ["1106"] = "1160000000",
            ["1107"] = "1170000000",
            ["2"] = "2000000000",
            ["21"] = "2100000000",
            ["2101"] = "2110000000",
            ["2102"] = "2120000000",
            ["2103"] = "2130000000",
            ["3"] = "3000000000",
            ["31"] = "3100000000",
            ["3101"] = "3110000000",
            ["3102"] = "3120000000",
            ["4"] = "4000000000",
            ["41"] = "4100000000",
            ["4101"] = "4110000000",
            ["4102"] = "4120000000",
            ["4103"] = "4130000000",
            ["4104"] = "4140000000",
            ["5"] = "5000000000",
            ["51"] = "5100000000",
            ["5101"] = "5110000000",
            ["5102"] = "5120000000",
            ["6101"] = "5130000000",
            ["6102"] = "5140000000",
            ["0000000001"] = "1000000000",
            ["0000000001.0000000001"] = "1100000000",
            ["0000000001.0000000001.0000000001"] = "1110000000",
            ["0000000001.0000000001.0000000002"] = "1120000000",
            ["0000000001.0000000001.0000000003"] = "1130000000",
            ["0000000001.0000000001.0000000004"] = "1140000000",
            ["0000000001.0000000001.0000000005"] = "1150000000",
            ["0000000001.0000000001.0000000006"] = "1160000000",
            ["0000000001.0000000001.0000000007"] = "1170000000",
            ["0000000002"] = "2000000000",
            ["0000000002.0000000001"] = "2100000000",
            ["0000000002.0000000001.0000000001"] = "2110000000",
            ["0000000002.0000000001.0000000002"] = "2120000000",
            ["0000000002.0000000001.0000000003"] = "2130000000",
            ["0000000003"] = "3000000000",
            ["0000000003.0000000001"] = "3100000000",
            ["0000000003.0000000001.0000000001"] = "3110000000",
            ["0000000003.0000000001.0000000002"] = "3120000000",
            ["0000000004"] = "4000000000",
            ["0000000004.0000000001"] = "4100000000",
            ["0000000004.0000000001.0000000001"] = "4110000000",
            ["0000000004.0000000001.0000000002"] = "4120000000",
            ["0000000004.0000000001.0000000003"] = "4130000000",
            ["0000000004.0000000001.0000000004"] = "4140000000",
            ["0000000005"] = "5000000000",
            ["0000000005.0000000001"] = "5100000000",
            ["0000000005.0000000001.0000000001"] = "5110000000",
            ["0000000005.0000000001.0000000002"] = "5120000000",
            ["0000000005.0000000001.0000000003"] = "5130000000",
            ["0000000005.0000000001.0000000004"] = "5140000000"
        };
    }

    public interface IAccountingService
    {
        Task<Result<AccountWriteDto>> CreateAccountAsync(AccountWriteDto dto);
        Task<Result<List<AccountReadDto>>> GetAccountsAsync(bool activeOnly = true);
        Task<Result<JournalEntryReadDto>> PostJournalEntryAsync(JournalEntryWriteDto dto);
        Task<DateTime?> GetPostingLockDateAsync();
        Task<Result<DateTime?>> SetPostingLockDateAsync(DateTime? lockDate);
        Task EnsureDefaultAccountsAsync();
        Task<Result<JournalEntryReadDto>> PostInvoiceEntryAsync(InvoiceWriteDto invoice);
        Task<Result<JournalEntryReadDto>> PostVoucherEntryAsync(VoucherWriteDto voucher);
        Task<Result<JournalEntryReadDto>> PostStockDocumentEntryAsync(StockDocumentWriteDto document);
        Task<Result<JournalEntryReadDto>> PostFinancialTransactionEntryAsync(FinancialPostDto transaction, int persistedTransactionId);
        Task<Result<JournalEntryReadDto>> PostStockAdjustmentEntryAsync(StockAdjustmentWriteDto adjustment);
        Task<Result<JournalEntryReadDto>> PostPayrollEntryAsync(PayrollPeriod payrollPeriod);
        Task<Result<(TrialBalanceSummaryDto summary, List<TrialBalanceRowDto> rows)>> GetTrialBalanceAsync(TrialBalanceFilterDto filter);
        Task<Result<List<GeneralLedgerAccountDto>>> GetGeneralLedgerAsync(GeneralLedgerFilterDto filter);
        Task<Result<BalanceSheetDto>> GetBalanceSheetAsync(BalanceSheetFilterDto filter);
        Task<Result<List<JournalEntryReadDto>>> GetJournalEntriesAsync(JournalEntryFilterDto filter);
        Task<Result<JournalEntryReadDto>> ReverseJournalEntryAsync(int journalEntryId, string reason);
        Task<Result> EnsureDocumentEditableAsync(string referenceType, int referenceId, DateTime? newPostingDate);
        Task<Result<JournalEntryReadDto>> ReverseJournalByReferenceAsync(string referenceType, int referenceId, string reason);
        Task<(int ReceivableId, int PayableId)> GetPartyControlAccountIdsAsync();
        Task<int> CountOpeningEntriesAsync();
    }
}
