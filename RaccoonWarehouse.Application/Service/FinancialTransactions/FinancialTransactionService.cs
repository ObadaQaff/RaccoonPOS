using AutoMapper;
using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Application.Service.Generic;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Core.Interface;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.FinancialTransactions;
using RaccoonWarehouse.Domain.FinancialTransactions.DTOs;
using RaccoonWarehouse.Domain.InvoiceLines;
using RaccoonWarehouse.Domain.Invoices;
using RaccoonWarehouse.Domain.Reports.Financial.Dtos;
using RaccoonWarehouse.Domain.Reports.Financial.Filters;
using RaccoonWarehouse.Domain.Reports.Sales.Dtos;
using RaccoonWarehouse.Domain.Users;
using RaccoonWarehouse.Domain.Vouchers;
using RaccoonWarehouse.Domain.Accounting.Enums;
using RaccoonWarehouse.Domain.Accounting.JournalEntries;
using RaccoonWarehouse.Domain.Settings;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RaccoonWarehouse.Application.Service.FinancialTransactions
{
    public class FinancialTransactionService : GenericService<FinancialTransaction, FinancialTransactionWriteDto, FinancialTransactionReadDto>,
                                                      IFinancialTransactionService
    {
        private readonly IUOW _uow;
        private readonly IMapper _mapper;
        private IUserSession _userSession;
        private readonly IAccountingService? _accountingService;
        private readonly IPermissionService _permissions;

        public FinancialTransactionService(ApplicationDbContext context, IUOW uow, IMapper mapper,
            IUserSession userSession, IAccountingService? accountingService, IPermissionService permissions) : base(context, uow, mapper)
        {
            _userSession = userSession;
            _uow = uow;
            _mapper = mapper;
            _accountingService = accountingService;
            _permissions = permissions;
        }
        public async Task<Result<FinancialTransactionReadDto>> PostAsync(FinancialPostDto dto)
        {
            if (dto.CashierSessionId.HasValue
                && !_permissions.HasPermission("Sales.PointOfSale.CashOperations", PermissionLevel.Manage))
                return Result<FinancialTransactionReadDto>.Fail("Permission denied for POS cash operations.");

            // 1) Validations
            if (dto.Amount <= 0)
                return Result<FinancialTransactionReadDto>.Fail("Amount must be greater than zero.");
            /*
                        if (dto.SourceType != FinancialSourceType.Manual && dto.SourceId is null)
                            return Result<FinancialTransactionReadDto>.Fail("SourceId is required for non-manual transactions.");
            */
            // 2) Build Entity (لا تعتمد على Generic CreateAsync)
            var entity = _mapper.Map<FinancialTransaction>(dto);

            entity.TransactionNumber = GenerateTransactionNumber(dto); // اعملها برا
            entity.Status = FinancialTransactionStatus.Posted;

            var jordanTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Jordan Standard Time");
            var now = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, jordanTimeZone);

            entity.CreatedDate = now;
            entity.UpdatedDate = now;

            // 3) Save
            var repo = _uow.GetRepository<FinancialTransaction>();
            await repo.AddAsync(entity);
            await _uow.CommitAsync();

            if (_accountingService != null)
            {
                var journalResult = await _accountingService.PostFinancialTransactionEntryAsync(dto, entity.Id);
                if (!journalResult.Success)
                {
                    await repo.DeleteAsync(entity.Id);
                    return Result<FinancialTransactionReadDto>.Fail($"Transaction posting was rolled back because accounting journal failed: {journalResult.Message}");
                }
            }

            var readDto = _mapper.Map<FinancialTransactionReadDto>(entity);
            return Result<FinancialTransactionReadDto>.Ok(readDto, "Transaction posted successfully.");
        }

        public async Task<Result> VoidAsync(int transactionId, string reason)
        {
            var repo = _uow.GetRepository<FinancialTransaction>();
            var entity = await repo.GetByIdAsync(transactionId);

            if (entity == null)
                return Result.Fail("Transaction not found.");

            if (entity.Status == FinancialTransactionStatus.Voided)
                return Result.Fail("Transaction already voided.");

            entity.Status = FinancialTransactionStatus.Voided;
            entity.Notes = string.IsNullOrWhiteSpace(entity.Notes)
                ? $"VOID: {reason}"
                : $"{entity.Notes}\nVOID: {reason}";

            var jordanTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Jordan Standard Time");
            entity.UpdatedDate = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, jordanTimeZone);

            await repo.UpdateAsync(entity);
            await _uow.CommitAsync();

            if (_accountingService != null)
            {
                var reverseResult = await _accountingService.ReverseJournalByReferenceAsync(
                    "FinancialTransaction",
                    transactionId,
                    $"Void financial transaction #{transactionId}: {reason}");

                if (!reverseResult.Success)
                {
                    entity.Status = FinancialTransactionStatus.Posted;
                    entity.UpdatedDate = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, jordanTimeZone);
                    await repo.UpdateAsync(entity);
                    await _uow.CommitAsync();
                    return Result.Fail($"Transaction void was rolled back because accounting reversal failed: {reverseResult.Message}");
                }
            }

            return Result.Ok("Transaction voided successfully.");
        }



        public async Task<Result> VoidBySourceAsync(
    FinancialSourceType sourceType,
    int sourceId,
    string reason)
        {
            var repo = _uow.GetRepository<FinancialTransaction>();

            var transactions = repo
                .GetAllAsQueryable()
                .Where(x =>
                    x.SourceType == sourceType &&
                    x.SourceId == sourceId &&
                    x.Status == FinancialTransactionStatus.Posted)
                .ToList();

            if (!transactions.Any())
                return Result.Ok("No transactions found to void.");

            // Check every transaction's entry can be reversed before voiding any of them.
            if (_accountingService != null)
            {
                foreach (var transaction in transactions)
                {
                    var editable = await _accountingService.EnsureDocumentEditableAsync("FinancialTransaction", transaction.Id, null);
                    if (!editable.Success)
                        return Result.Fail(editable.Message);
                }
            }

            var jordanTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Jordan Standard Time");

            foreach (var entity in transactions)
            {
                entity.Status = FinancialTransactionStatus.Voided;

                entity.Notes = string.IsNullOrWhiteSpace(entity.Notes)
                    ? $"VOID: {reason}"
                    : $"{entity.Notes}\nVOID: {reason}";

                entity.UpdatedDate =
                    TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, jordanTimeZone);

                await repo.UpdateAsync(entity);
            }

            await _uow.CommitAsync();

            if (_accountingService != null)
            {
                foreach (var entity in transactions)
                {
                    var reverseResult = await _accountingService.ReverseJournalByReferenceAsync(
                        "FinancialTransaction",
                        entity.Id,
                        $"Void {sourceType} source #{sourceId}: {reason}");

                    if (!reverseResult.Success)
                    {
                        foreach (var rollbackEntity in transactions)
                        {
                            rollbackEntity.Status = FinancialTransactionStatus.Posted;
                            rollbackEntity.UpdatedDate = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, jordanTimeZone);
                            await repo.UpdateAsync(rollbackEntity);
                        }

                        await _uow.CommitAsync();
                        return Result.Fail($"Transaction voids were rolled back because accounting reversal failed: {reverseResult.Message}");
                    }
                }
            }

            return Result.Ok("Transactions voided successfully.");
        }

        private string GenerateTransactionNumber(FinancialPostDto dto)
        {
            // مثال: حسب الاتجاه + المصدر + وقت
            var prefix = dto.Direction == TransactionDirection.In ? "IN" : "OUT";
            return $"{prefix}-{dto.SourceType}-{DateTime.Now:yyyyMMdd-HHmmss}";
        }


        public async Task<decimal> GetExpectedCashForSessionAsync(int cashierSessionId)
        {
            var repo = _uow.GetRepository<FinancialTransaction>();

            var transactions = repo
                .GetAllAsQueryable()
                .Where(t =>
                    t.CashierSessionId == cashierSessionId &&
                    t.Method == PaymentMethod.Cash &&
                    t.Status == FinancialTransactionStatus.Posted);

            var expected = transactions
                .Sum(t => t.Direction == TransactionDirection.In
                    ? t.Amount
                    : -t.Amount);

            return await Task.FromResult(expected);
        }



        // ===================== REPORTS =====================
        public async Task<Result<(FinancialSummaryDto summary, List<SalesReportRowDto> rows)>>
     GetSalesReportAsync(FinancialSummaryFilterDto filter, InvoiceType? type = null)
        {
            if (filter.From > filter.To)
                return Result<(FinancialSummaryDto, List<SalesReportRowDto>)>.Fail("Invalid date range.");

            var invoiceRepo = _uow.GetRepository<Invoice>();
            var lineRepo = _uow.GetRepository<InvoiceLine>();

            var invoicesQ = invoiceRepo.GetAllAsQueryable()
                .Where(x => x.CreatedDate >= filter.From && x.CreatedDate <= filter.To);

            if (filter.CustomerId.HasValue)
                invoicesQ = invoicesQ.Where(x => x.CustomerId == filter.CustomerId.Value);

            if (type.HasValue)
                invoicesQ = invoicesQ.Where(x => x.InvoiceType == type.Value);
            else if (filter.IncludeReturns)
                invoicesQ = invoicesQ.Where(x => x.InvoiceType == InvoiceType.Sale || x.InvoiceType == InvoiceType.Return);
            else
                invoicesQ = invoicesQ.Where(x => x.InvoiceType == InvoiceType.Sale);

            // ✅ rows
            var invoiceIds = await invoicesQ.Select(x => x.Id).ToListAsync();

            var lines = await lineRepo.GetAllAsQueryable()
                .Where(l => invoiceIds.Contains(l.InvoiceId))
                .ToListAsync();

            var linesByInvoice = lines.GroupBy(l => l.InvoiceId)
                .ToDictionary(g => g.Key, g => new
                {
                    Cogs = g.Sum(x => x.Quantity * x.UnitCost),
                    SubTotal = g.Sum(x => x.LineSubTotal),
                    Tax = g.Sum(x => x.TaxAmount)
                });

            var invoices = await invoicesQ
                .Include(x => x.User) // customer
                .ToListAsync();

            var rows = invoices.Select(inv =>
            {
                var discount = inv.DiscountAmount ?? 0m;

                linesByInvoice.TryGetValue(inv.Id, out var agg);
                var subTotal = agg?.SubTotal ?? inv.SubTotal;     // prefer lines, fallback invoice
                var tax = agg?.Tax ?? inv.TotalTax;
                var cogs = agg?.Cogs ?? inv.TotalCOGS;

                var total = (subTotal + tax) - discount;
                var profit = (subTotal - discount) - cogs;

                return new SalesReportRowDto
                {
                    InvoiceId = inv.Id,
                    InvoiceNumber = inv.InvoiceNumber,
                    Date = inv.CreatedDate,
                    CustomerName = inv.User?.Name ?? "—",

                    SubTotal = subTotal,
                    TotalTax = tax,
                    Discount = discount,
                    Total = total,

                    Cogs = cogs,
                    Profit = profit,

                    InvoiceType = inv.InvoiceType.ToString(),
                    PaymentMethod = inv.PaymentType?.ToString() ?? "—",
                    Status = inv.Status?.ToString() ?? "—"
                };
            }).OrderByDescending(r => r.Date).ToList();

            // ✅ summary
            var totalSales = rows.Where(r => r.InvoiceType == InvoiceType.Sale.ToString()).Sum(r => r.SubTotal);
            var totalTax = rows.Where(r => r.InvoiceType == InvoiceType.Sale.ToString()).Sum(r => r.TotalTax);
            var totalDiscounts = rows.Where(r => r.InvoiceType == InvoiceType.Sale.ToString()).Sum(r => r.Discount);

            var totalReturns = filter.IncludeReturns
                ? rows.Where(r => r.InvoiceType == InvoiceType.Return.ToString()).Sum(r => r.SubTotal)
                : 0m;

            var netSales = (totalSales - totalReturns) - totalDiscounts; // قبل الضريبة
            var totalCogs = rows.Where(r => r.InvoiceType == InvoiceType.Sale.ToString()).Sum(r => r.Cogs);
            var grossProfit = netSales - totalCogs;
            var margin = netSales == 0 ? 0 : Math.Round((grossProfit / netSales) * 100m, 2);

            var countInvoices = rows.Count(r => r.InvoiceType == InvoiceType.Sale.ToString());
            var avg = countInvoices == 0 ? 0 : Math.Round(netSales / countInvoices, 2);

            var summary = new FinancialSummaryDto
            {
                TotalSales = totalSales,
                TotalTax = totalTax,
                TotalDiscounts = totalDiscounts,
                TotalReturns = totalReturns,
                NetSales = netSales,

                TotalCOGS = totalCogs,
                GrossProfit = grossProfit,
                GrossProfitMargin = margin,

                NumberOfInvoices = countInvoices,
                AverageInvoiceValue = avg
            };

            return Result<(FinancialSummaryDto, List<SalesReportRowDto>)>.Ok((summary, rows));
        }



        public async Task<(CashFlowSummaryDto summary, List<CashFlowRowDto> rows)> GetCashFlowAsync(CashFlowFilterDto filter)
        {
            if (filter.From > filter.To)
                throw new ArgumentException("Invalid date range");

            var from = filter.From.Date;
            var to = filter.To.Date.AddDays(1).AddTicks(-1);

            var repo = _uow.GetRepository<FinancialTransaction>();

            var q = repo.GetAllAsQueryable()
                .Where(x => x.TransactionDate >= from && x.TransactionDate <= to);

            // ✅ ignore voided unless included
            if (!filter.IncludeVoided)
                q = q.Where(x => x.Status != FinancialTransactionStatus.Voided); // عدّل اسم الحقل إذا عندك مختلف

            if (filter.CashierId.HasValue)
                q = q.Where(x => x.CashierId == filter.CashierId.Value);

            if (filter.CashierSessionId.HasValue)
                q = q.Where(x => x.CashierSessionId == filter.CashierSessionId.Value);

            if (filter.Method.HasValue)
                q = q.Where(x => x.Method == filter.Method.Value);

            if (filter.Direction.HasValue)
                q = q.Where(x => x.Direction == filter.Direction.Value);

            if (filter.SourceType.HasValue)
                q = q.Where(x => x.SourceType == filter.SourceType.Value);

            // Includes (اختياري) لو عندك علاقات للكاشير
            q = q.Include(x => x.Cashier);

            var list = await q.OrderByDescending(x => x.TransactionDate).ToListAsync();

            var rows = list.Select(x =>
            {
                var amount = x.Amount;

                // ✅ normalize:
                // - لو Amount عندك دائمًا موجب: اتجاه يحدد In/Out
                // - لو Amount عندك ممكن سالب: نعدلها
                var abs = Math.Abs(amount);

                var inAmount = x.Direction == TransactionDirection.In ? abs : 0m;
                var outAmount = x.Direction == TransactionDirection.Out ? abs : 0m;

                return new CashFlowRowDto
                {
                    Id = x.Id,
                    Date = x.TransactionDate,
                    Direction = x.Direction,
                    Method = x.Method,

                    AmountIn = inAmount,
                    AmountOut = outAmount,

                    SourceType = x.SourceType,
                    SourceId = x.SourceId,

                    CashierName = x.Cashier?.Name ?? "—",
                    Notes = x.Notes,
                    IsVoided = x.Status == FinancialTransactionStatus.Voided
                };
            }).ToList();

            var summary = new CashFlowSummaryDto
            {
                TotalIn = rows.Sum(r => r.AmountIn),
                TotalOut = rows.Sum(r => r.AmountOut),

                CountIn = rows.Count(r => r.AmountIn > 0),
                CountOut = rows.Count(r => r.AmountOut > 0),

                CashNet = rows.Where(r => r.Method == PaymentMethod.Cash).Sum(r => r.Net),
                VisaNet = rows.Where(r => r.Method == PaymentMethod.Visa).Sum(r => r.Net),
            };

            return (summary, rows);
        }

        public async Task<(CashFlowSummaryDto summary, List<CashFlowRowDto> rows)> GetVoucherPaymentsReceiptsAsync(CashFlowFilterDto filter)
        {
            if (filter.From > filter.To)
                throw new ArgumentException("Invalid date range");

            var from = filter.From.Date;
            var to = filter.To.Date.AddDays(1).AddTicks(-1);
            var voucherRepo = _uow.GetRepository<Voucher>();
            var query = voucherRepo.GetAllAsQueryable()
                .Where(x => x.VoucherType == VoucherType.Receipt || x.VoucherType == VoucherType.Payment)
                .Where(x => (x.VoucherDate ?? x.CreatedDate) >= from && (x.VoucherDate ?? x.CreatedDate) <= to);

            if (filter.Direction.HasValue)
            {
                var wantedType = filter.Direction == TransactionDirection.In ? VoucherType.Receipt : VoucherType.Payment;
                query = query.Where(x => x.VoucherType == wantedType);
            }

            if (filter.Method.HasValue)
            {
                var paymentType = filter.Method.Value switch
                {
                    PaymentMethod.Cash => PaymentType.Cash,
                    PaymentMethod.Credit => PaymentType.Credit,
                    PaymentMethod.BankTransfer => PaymentType.Debit,
                    PaymentMethod.Check => PaymentType.Check,
                    PaymentMethod.MobilePayment => PaymentType.MobilePayment,
                    PaymentMethod.Master => PaymentType.Master,
                    PaymentMethod.Visa => PaymentType.Visa,
                    _ => (PaymentType?)null
                };
                if (paymentType.HasValue)
                    query = query.Where(x => x.PaymentType == paymentType.Value);
            }

            if (filter.SourceType.HasValue)
            {
                var wantedType = filter.SourceType == FinancialSourceType.ReceiptVoucher ? VoucherType.Receipt :
                    filter.SourceType == FinancialSourceType.PaymentVoucher ? VoucherType.Payment : (VoucherType?)null;
                if (wantedType.HasValue)
                    query = query.Where(x => x.VoucherType == wantedType.Value);
                else
                    query = query.Where(x => false);
            }

            if (filter.UserId.HasValue && filter.UserId.Value > 0)
                query = query.Where(x => x.CustomerId == filter.UserId.Value || x.SupplierId == filter.UserId.Value);

            var vouchers = await query.AsNoTracking()
                .OrderByDescending(x => x.VoucherDate ?? x.CreatedDate)
                .ToListAsync();

            var userIds = vouchers
                .SelectMany(x => new[] { x.CustomerId, x.SupplierId })
                .Where(x => x.HasValue)
                .Select(x => x!.Value)
                .Distinct()
                .ToList();
            var userNames = userIds.Count == 0
                ? new Dictionary<int, string>()
                : await _uow.GetRepository<User>().AsQueryable()
                    .Where(x => userIds.Contains(x.Id))
                    .ToDictionaryAsync(x => x.Id, x => x.Name);

            var rows = vouchers.Select(voucher =>
            {
                var date = voucher.VoucherDate ?? voucher.CreatedDate;
                var isReceipt = voucher.VoucherType == VoucherType.Receipt;
                var amount = Math.Abs(voucher.Amount);
                return new CashFlowRowDto
                {
                    Id = voucher.Id,
                    Date = date,
                    Direction = isReceipt ? TransactionDirection.In : TransactionDirection.Out,
                    Method = MapVoucherPaymentType(voucher.PaymentType),
                    AmountIn = isReceipt ? amount : 0m,
                    AmountOut = isReceipt ? 0m : amount,
                    SourceType = isReceipt ? FinancialSourceType.ReceiptVoucher : FinancialSourceType.PaymentVoucher,
                    SourceId = voucher.Id,
                    UserName = voucher.CustomerId.HasValue && userNames.TryGetValue(voucher.CustomerId.Value, out var customerName)
                        ? customerName
                        : voucher.SupplierId.HasValue && userNames.TryGetValue(voucher.SupplierId.Value, out var supplierName)
                            ? supplierName
                            : null,
                    DocumentNumber = voucher.VoucherNumber,
                    CashierName = null,
                    Notes = voucher.Notes,
                    IsVoided = false
                };
            }).ToList();

            var summary = new CashFlowSummaryDto
            {
                TotalIn = rows.Sum(x => x.AmountIn),
                TotalOut = rows.Sum(x => x.AmountOut),
                CountIn = rows.Count(x => x.AmountIn > 0),
                CountOut = rows.Count(x => x.AmountOut > 0),
                CashNet = rows.Where(x => x.Method == PaymentMethod.Cash).Sum(x => x.Net),
                VisaNet = rows.Where(x => x.Method == PaymentMethod.Visa).Sum(x => x.Net)
            };

            return (summary, rows);
        }

        private static PaymentMethod MapVoucherPaymentType(PaymentType paymentType) => paymentType switch
        {
            PaymentType.Cash => PaymentMethod.Cash,
            PaymentType.Credit => PaymentMethod.Credit,
            PaymentType.Debit => PaymentMethod.BankTransfer,
            PaymentType.Check => PaymentMethod.Check,
            PaymentType.MobilePayment => PaymentMethod.MobilePayment,
            PaymentType.Master => PaymentMethod.Master,
            PaymentType.Visa => PaymentMethod.Visa,
            _ => PaymentMethod.Cash
        };
    


        public async Task<(ProfitLossSummaryDto summary, List<ProfitLossRowDto> rows)> GetProfitLossAsync(ProfitLossFilterDto filter)
        {
            if (filter.From > filter.To)
                throw new ArgumentException("Invalid date range");

            var from = filter.From.Date;
            var to = filter.To.Date.AddDays(1).AddTicks(-1);

            // Read the posted ledger, like the trial balance: posted entries only, reversals excluded.
            var defaults = new Dictionary<string, string>
            {
                [AccountingService.SalesRevenueAccountCodeKey] = "4110000000",
                [AccountingService.SalesReturnsAccountCodeKey] = "4120000000",
                [AccountingService.SalesDiscountAccountCodeKey] = "4130000000",
                [AccountingService.CostOfGoodsSoldAccountCodeKey] = "5110000000"
            };
            var keys = defaults.Keys.ToList();
            var configured = await _uow.GetRepository<AppSetting>().GetAllAsQueryable()
                .Where(x => keys.Contains(x.Key))
                .ToDictionaryAsync(x => x.Key, x => x.Value);
            string Code(string key) => configured.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : defaults[key];

            var salesCode = Code(AccountingService.SalesRevenueAccountCodeKey);
            var returnsCode = Code(AccountingService.SalesReturnsAccountCodeKey);
            var discountCode = Code(AccountingService.SalesDiscountAccountCodeKey);
            var cogsCode = Code(AccountingService.CostOfGoodsSoldAccountCodeKey);

            var postedStatus = JournalEntryStatus.Posted;
            var lines = _uow.GetRepository<JournalEntryLine>().GetAllAsQueryable()
                .Where(x => x.JournalEntry.Status == postedStatus
                         && x.JournalEntry.ReferenceType != "Reversal"
                         && x.JournalEntry.EntryDate >= from && x.JournalEntry.EntryDate <= to
                         && (x.Account.AccountType == AccountType.Revenue || x.Account.AccountType == AccountType.Expense));

            if (filter.CashierId.HasValue || filter.CashierSessionId.HasValue)
            {
                var invoices = _uow.GetRepository<Invoice>().GetAllAsQueryable();
                if (filter.CashierId.HasValue)
                    invoices = invoices.Where(i => i.CasherId == filter.CashierId.Value);
                if (filter.CashierSessionId.HasValue)
                    invoices = invoices.Where(i => i.CashierSessionId == filter.CashierSessionId.Value);
                var invoiceIds = invoices.Select(i => i.Id);
                lines = lines.Where(x => x.JournalEntry.ReferenceType == "Invoice"
                                      && x.JournalEntry.ReferenceId.HasValue
                                      && invoiceIds.Contains(x.JournalEntry.ReferenceId.Value));
            }

            var accounts = await lines
                .GroupBy(x => new { x.AccountId, x.Account.Code, x.Account.Name, x.Account.AccountType })
                .Select(g => new { g.Key.Code, g.Key.Name, g.Key.AccountType, Debit = g.Sum(x => x.Debit), Credit = g.Sum(x => x.Credit) })
                .ToListAsync();

            decimal CreditBalance(string code) => accounts.Where(a => a.Code == code).Sum(a => a.Credit - a.Debit);
            decimal DebitBalance(string code) => accounts.Where(a => a.Code == code).Sum(a => a.Debit - a.Credit);

            var totalSales = CreditBalance(salesCode);
            var totalReturns = filter.IncludeReturns ? DebitBalance(returnsCode) : 0m;
            var totalDiscounts = DebitBalance(discountCode);
            var netSales = totalSales - totalReturns - totalDiscounts;
            var totalCogs = DebitBalance(cogsCode);
            var grossProfit = netSales - totalCogs;

            var mainCodes = new HashSet<string> { salesCode, returnsCode, discountCode, cogsCode };
            var otherIncome = accounts
                .Where(a => a.AccountType == AccountType.Revenue && !mainCodes.Contains(a.Code))
                .Select(a => new { a.Code, a.Name, Amount = a.Credit - a.Debit })
                .Where(a => a.Amount != 0).OrderBy(a => a.Code).ToList();
            var expenses = accounts
                .Where(a => a.AccountType == AccountType.Expense && !mainCodes.Contains(a.Code))
                .Select(a => new { a.Code, a.Name, Amount = a.Debit - a.Credit })
                .Where(a => a.Amount != 0).OrderBy(a => a.Code).ToList();

            var totalOtherIncome = otherIncome.Sum(a => a.Amount);
            var totalExpenses = expenses.Sum(a => a.Amount);
            var netProfit = grossProfit + totalOtherIncome - totalExpenses;

            decimal grossMargin = netSales == 0 ? 0 : Math.Round((grossProfit / netSales) * 100m, 2);
            decimal netMargin = netSales == 0 ? 0 : Math.Round((netProfit / netSales) * 100m, 2);

            var summary = new ProfitLossSummaryDto
            {
                TotalSales = totalSales,
                TotalReturns = totalReturns,
                TotalDiscounts = totalDiscounts,
                NetSales = netSales,
                TotalCOGS = totalCogs,
                GrossProfit = grossProfit,
                TotalExpenses = totalExpenses,
                NetProfit = netProfit,
                GrossMarginPercent = grossMargin,
                NetMarginPercent = netMargin
            };

            var rows = new List<ProfitLossRowDto>
            {
                new ProfitLossRowDto{ Section="Revenue", Item="Sales Before Tax", Amount=totalSales },
                new ProfitLossRowDto{ Section="Revenue", Item="Returns", Amount= -totalReturns },
                new ProfitLossRowDto{ Section="Revenue", Item="Discounts", Amount= -totalDiscounts },
                new ProfitLossRowDto{ Section="Revenue", Item="Net Sales", Amount= netSales },

                new ProfitLossRowDto{ Section="COGS", Item="COGS", Amount= -totalCogs },
                new ProfitLossRowDto{ Section="COGS", Item="Gross Profit", Amount= grossProfit },
            };

            foreach (var a in otherIncome)
                rows.Add(new ProfitLossRowDto { Section = "Other Income", Item = $"{a.Code} - {a.Name}", Amount = a.Amount });

            foreach (var a in expenses)
                rows.Add(new ProfitLossRowDto { Section = "Expenses", Item = $"{a.Code} - {a.Name}", Amount = -a.Amount });

            rows.Add(new ProfitLossRowDto { Section = "Expenses", Item = "Total Expenses", Amount = -totalExpenses });
            rows.Add(new ProfitLossRowDto { Section = "Other", Item = "Net Profit", Amount = netProfit });

            return (summary, rows);
        }

        public async Task<List<CreditSalesReportRowDto>> GetCreditSalesReportAsync(DateTime from, DateTime to, int? customerId = null, string? status = null)
        {
            var fromDate = from.Date;
            var toDate = to.Date.AddDays(1).AddTicks(-1);

            var invoiceRepo = _uow.GetRepository<Invoice>();
            var transactionRepo = _uow.GetRepository<FinancialTransaction>();

            var invoicesQ = invoiceRepo.GetAllAsQueryable()
                .Include(x => x.User)
                .Where(x => x.CreatedDate >= fromDate && x.CreatedDate <= toDate)
                .Where(x => x.Status == InvoiceStatus.Completed || x.Status == InvoiceStatus.Posted)
                .Where(x => x.InvoiceType == InvoiceType.Sale && x.PaymentType == PaymentType.Credit);

            if (customerId.HasValue)
                invoicesQ = invoicesQ.Where(x => x.CustomerId == customerId.Value);

            var invoices = await invoicesQ.ToListAsync();
            var invoiceIds = invoices.Select(x => x.Id).ToList();

            var receipts = await transactionRepo.GetAllAsQueryable()
                .Where(x => invoiceIds.Contains(x.SourceId ?? 0))
                .Where(x => x.Direction == TransactionDirection.In)
                .Where(x => x.Status == FinancialTransactionStatus.Posted)
                .Where(x => x.SourceType == FinancialSourceType.SaleInvoice || x.SourceType == FinancialSourceType.PosSaleInvoice)
                .GroupBy(x => x.SourceId!.Value)
                .Select(g => new
                {
                    InvoiceId = g.Key,
                    Paid = g.Sum(x => Math.Abs(x.Amount))
                })
                .ToListAsync();

            var paidByInvoice = receipts.ToDictionary(x => x.InvoiceId, x => x.Paid);

            var rows = invoices
                .Select(inv =>
                {
                    var paid = paidByInvoice.TryGetValue(inv.Id, out var value) ? value : 0m;
                    var total = inv.TotalAmount;
                    var remaining = Math.Max(total - paid, 0m);

                    var rowStatus = remaining == 0m
                        ? "مسدد بالكامل"
                        : paid == 0m
                            ? "غير مسدد"
                            : "مسدد جزئي";

                    return new CreditSalesReportRowDto
                    {
                        InvoiceId = inv.Id,
                        InvoiceNumber = inv.InvoiceNumber,
                        Date = inv.CreatedDate,
                        CustomerId = inv.CustomerId,
                        CustomerName = inv.User?.Name ?? "—",
                        InvoiceTotal = total,
                        AmountPaid = paid,
                        RemainingAmount = remaining,
                        Status = rowStatus
                    };
                })
                .OrderByDescending(x => x.Date)
                .ToList();

            if (!string.IsNullOrWhiteSpace(status))
            {
                rows = status switch
                {
                    "all" or "الكل" or "All" => rows,
                    "unpaid" or "غير مسدد" or "Unpaid" => rows.Where(x => string.Equals(x.Status, "غير مسدد", StringComparison.Ordinal)).ToList(),
                    "partial" or "مسدد جزئي" or "Partially Paid" => rows.Where(x => string.Equals(x.Status, "مسدد جزئي", StringComparison.Ordinal)).ToList(),
                    "paid" or "مسدد بالكامل" or "Fully Paid" => rows.Where(x => string.Equals(x.Status, "مسدد بالكامل", StringComparison.Ordinal)).ToList(),
                    _ => rows.Where(x => string.Equals(x.Status, status, StringComparison.Ordinal)).ToList()
                };
            }

            return rows;
        }

        public async Task<List<DiscountSummaryRowDto>> GetDiscountSummaryAsync(DateTime from, DateTime to)
        {
            var fromDate = from.Date;
            var toDate = to.Date.AddDays(1).AddTicks(-1);

            var invoiceRepo = _uow.GetRepository<Invoice>();
            var lineRepo = _uow.GetRepository<InvoiceLine>();

            var invoices = await invoiceRepo.GetAllAsQueryable()
                .Where(x => x.CreatedDate >= fromDate && x.CreatedDate <= toDate)
                .Where(x => x.InvoiceType == InvoiceType.Sale)
                .Where(x => x.Status == null ||
                            x.Status == InvoiceStatus.Completed ||
                            x.Status == InvoiceStatus.Posted)
                .Select(x => new { x.Id, x.SubTotal, Discount = x.DiscountAmount ?? 0m })
                .ToListAsync();

            if (!invoices.Any())
                return new List<DiscountSummaryRowDto>();

            var invoiceIds = invoices.Select(x => x.Id).ToList();
            var invoiceMap = invoices.ToDictionary(x => x.Id, x => x);

            var lines = await lineRepo.GetAllAsQueryable()
                .Include(x => x.Product)
                .Where(x => invoiceIds.Contains(x.InvoiceId))
                .ToListAsync();

            var rows = lines
                .GroupBy(line => new
                {
                    line.ProductId,
                    ProductName = line.Product != null ? line.Product.Name : string.Empty,
                    Barcode = line.Product != null ? line.Product.ITEMCODE.ToString() : string.Empty
                })
                .Select(group =>
                {
                    var totalDiscount = group.Sum(line =>
                    {
                        if (!invoiceMap.TryGetValue(line.InvoiceId, out var invoice))
                            return 0m;

                        var allocatedInvoiceDiscount = invoice.SubTotal > 0
                            ? (line.LineSubTotal / invoice.SubTotal) * invoice.Discount
                            : 0m;
                        return line.LineDiscountAmount + allocatedInvoiceDiscount;
                    });

                    return new DiscountSummaryRowDto
                    {
                        ProductId = group.Key.ProductId,
                        ItemID = group.Key.Barcode,
                        ItemName = group.Key.ProductName ?? string.Empty,
                        Barcode = group.Key.Barcode,
                        QuantitySold = group.Sum(x => x.Quantity),
                        TotalDiscount = totalDiscount
                    };
                })
                .Where(x => x.QuantitySold > 0 || x.TotalDiscount > 0)
                .OrderByDescending(x => x.TotalDiscount)
                .ThenBy(x => x.ItemName)
                .ToList();

            return rows;
        }
    }
}


    public interface IFinancialTransactionService : IGenericService<FinancialTransaction, FinancialTransactionWriteDto, FinancialTransactionReadDto>
    {
            Task<Result<FinancialTransactionReadDto>> PostAsync(FinancialPostDto dto);
            Task<Result> VoidAsync(int transactionId, string reason);
            Task<Result> VoidBySourceAsync(
                FinancialSourceType sourceType,
                int sourceId,
                string reason);

            Task<decimal> GetExpectedCashForSessionAsync(int cashierSessionId);
            Task<Result<(FinancialSummaryDto summary, List<SalesReportRowDto> rows)>>
                GetSalesReportAsync(FinancialSummaryFilterDto filter, InvoiceType? type = null);

            Task<(CashFlowSummaryDto summary, List<CashFlowRowDto> rows)> GetCashFlowAsync(CashFlowFilterDto filter);
            Task<(CashFlowSummaryDto summary, List<CashFlowRowDto> rows)> GetVoucherPaymentsReceiptsAsync(CashFlowFilterDto filter);


            Task<(ProfitLossSummaryDto summary, List<ProfitLossRowDto> rows)> GetProfitLossAsync(ProfitLossFilterDto filter);

            Task<List<CreditSalesReportRowDto>> GetCreditSalesReportAsync(DateTime from, DateTime to, int? customerId = null, string? status = null);
            Task<List<DiscountSummaryRowDto>> GetDiscountSummaryAsync(DateTime from, DateTime to);


}


