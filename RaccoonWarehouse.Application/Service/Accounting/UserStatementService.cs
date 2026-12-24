using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Accounting.JournalEntries;
using RaccoonWarehouse.Domain.Accounting.Accounts;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Invoices;
using RaccoonWarehouse.Domain.PurchaseOrders;
using RaccoonWarehouse.Domain.Reports.Accounting.Dtos;
using RaccoonWarehouse.Domain.Reports.Accounting.Filters;
using RaccoonWarehouse.Domain.Users;
using RaccoonWarehouse.Domain.Vouchers;

namespace RaccoonWarehouse.Application.Service.Accounting
{
    public class UserStatementService : IUserStatementService{
        private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;

        public UserStatementService(IDbContextFactory<ApplicationDbContext> contextFactory)
        {
            _contextFactory = contextFactory;
        }

        public async Task<decimal> GetCurrentBalanceAsync(int userId)
        {
            var result = await GetAsync(new UserStatementFilterDto
            {
                UserId = userId,
                From = DateTime.SpecifyKind(new DateTime(1900, 1, 1), DateTimeKind.Unspecified),
                // Everything recorded so far: no UTC day cut (local entries after midnight were missed).
                To = DateTime.MaxValue.Date
            });

            return result.Success && result.Data != null ? result.Data.ClosingBalance : 0m;
        }

        public async Task<Result> ValidateCreditLimitAsync(int userId, decimal additionalAmount)
        {
            if (additionalAmount <= 0m)
                return Result.Ok();

            await using var context = await _contextFactory.CreateDbContextAsync();
            var user = await context.Set<User>()
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == userId);

            if (user == null)
                return Result.Fail("User was not found.");

            if (user.Role != UserRole.Customer)
                return Result.Ok();

            if (user.CreditStatus is CreditStatus.Blocked or CreditStatus.Suspended)
                return Result.Fail("The customer credit account is blocked.");

            var limit = user.CreditLimit;
            if (limit <= 0m)
                return Result.Ok();

            var currentBalance = await GetCurrentBalanceAsync(userId);
            var currentDebt = Math.Max(0m, -currentBalance);
            var projectedBalance = currentDebt + additionalAmount;

            if (projectedBalance > limit)
            {
                return Result.Fail($"The customer credit limit was exceeded. Current balance: {currentBalance:N2}, limit: {limit:N2}, projected: {projectedBalance:N2}.");
            }

            return Result.Ok();
        }

        public async Task<Result<UserStatementReportDto>> GetAsync(UserStatementFilterDto filter)
        {
            if (filter.UserId <= 0)
                return Result<UserStatementReportDto>.Fail("User id is required.");

            if (filter.From > filter.To)
                return Result<UserStatementReportDto>.Fail("Invalid date range.");

            await using var context = await _contextFactory.CreateDbContextAsync();
            var user = await context.Set<User>()
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == filter.UserId);

            if (user == null)
                return Result<UserStatementReportDto>.Fail("User was not found.");

            var statementRole = filter.Role ?? user.Role;
            var customerControlAccountId = await GetPartyControlAccountIdAsync(context, UserRole.Customer);
            var supplierControlAccountId = await GetPartyControlAccountIdAsync(context, UserRole.Supplier);

            var baseQuery = context.Set<JournalEntryLine>()
                .AsNoTracking()
                .Include(x => x.JournalEntry)
                .Where(x => x.JournalEntry.Status == Domain.Accounting.Enums.JournalEntryStatus.Posted
                    && x.JournalEntry.ReferenceType != "Reversal");

            baseQuery = baseQuery.Where(x => filter.IncludeAllPartyRelationships
                ? x.CustomerId == filter.UserId || x.SupplierId == filter.UserId || x.PartyUserId == filter.UserId ||
                  (x.CustomerId == null && x.SupplierId == null && x.PartyUserId == null &&
                   x.JournalEntry.ReferenceType == "Invoice" &&
                   x.JournalEntry.ReferenceId.HasValue &&
                   ((x.AccountId == customerControlAccountId &&
                     context.Set<Invoice>().Any(invoice =>
                         invoice.Id == x.JournalEntry.ReferenceId.Value &&
                         invoice.PaymentType == PaymentType.Credit &&
                         invoice.CustomerId == filter.UserId)) ||
                    (x.AccountId == supplierControlAccountId &&
                    context.Set<Invoice>().Any(invoice =>
                         invoice.Id == x.JournalEntry.ReferenceId.Value &&
                         invoice.PaymentType == PaymentType.Credit &&
                         invoice.SupplierId == filter.UserId))))
                : statementRole == UserRole.Customer
                ? x.CustomerId == filter.UserId || x.PartyUserId == filter.UserId ||
                  (x.CustomerId == null && x.SupplierId == null && x.PartyUserId == null &&
                   x.AccountId == customerControlAccountId &&
                   x.JournalEntry.ReferenceType == "Invoice" &&
                   x.JournalEntry.ReferenceId.HasValue &&
                   context.Set<Invoice>().Any(invoice =>
                       invoice.Id == x.JournalEntry.ReferenceId.Value &&
                       invoice.PaymentType == PaymentType.Credit &&
                       invoice.CustomerId == filter.UserId))
                : x.SupplierId == filter.UserId || x.PartyUserId == filter.UserId ||
                  (x.CustomerId == null && x.SupplierId == null && x.PartyUserId == null &&
                   x.AccountId == supplierControlAccountId &&
                   x.JournalEntry.ReferenceType == "Invoice" &&
                   x.JournalEntry.ReferenceId.HasValue &&
                   context.Set<Invoice>().Any(invoice =>
                       invoice.Id == x.JournalEntry.ReferenceId.Value &&
                       invoice.PaymentType == PaymentType.Credit &&
                       invoice.SupplierId == filter.UserId)));

            var openingBalance = await baseQuery
                .Where(x => x.JournalEntry.EntryDate < filter.From)
                .SumAsync(x => x.Credit - x.Debit);

            var rows = await baseQuery
                .Where(x => x.JournalEntry.EntryDate >= filter.From && x.JournalEntry.EntryDate <= filter.To)
                .OrderBy(x => x.JournalEntry.EntryDate)
                .ThenBy(x => x.JournalEntry.Id)
                .ThenBy(x => x.LineNumber)
                .ThenBy(x => x.Id)
                .Select(x => new
                {
                    x.JournalEntry.EntryDate,
                    x.JournalEntry.EntryNumber,
                    x.JournalEntry.ReferenceNumber,
                    x.JournalEntry.ReferenceType,
                    x.JournalEntry.ReferenceId,
                    EntryDescription = x.JournalEntry.Description,
                    LineDescription = x.Description,
                    x.Debit,
                    x.Credit
                })
                .ToListAsync();

            // Paid invoices usually have no customer/supplier id on their cash or
            // bank settlement line. Keep the accounting balance based on party
            // journal lines, but add a zero-balance activity row for every related
            // invoice that has a posted journal entry.
            var postedInvoiceReferences = await context.Set<JournalEntry>()
                .AsNoTracking()
                .Where(x => x.Status == Domain.Accounting.Enums.JournalEntryStatus.Posted
                    && x.ReferenceType == "Invoice"
                    && x.ReferenceId.HasValue
                    && x.EntryDate >= filter.From
                    && x.EntryDate <= filter.To)
                .Select(x => new { InvoiceId = x.ReferenceId!.Value, x.EntryNumber, x.EntryDate })
                .ToListAsync();

            var postedInvoiceIds = postedInvoiceReferences
                .Select(x => x.InvoiceId)
                .Distinct()
                .ToList();

            var relatedInvoices = postedInvoiceIds.Count == 0
                ? new List<Invoice>()
                : await context.Set<Invoice>()
                    .AsNoTracking()
                    .Where(invoice => postedInvoiceIds.Contains(invoice.Id)
                        && (filter.IncludeAllPartyRelationships
                            ? invoice.CustomerId == filter.UserId || invoice.SupplierId == filter.UserId
                            : statementRole == UserRole.Customer
                                ? invoice.CustomerId == filter.UserId
                                : invoice.SupplierId == filter.UserId))
                    .ToListAsync();

            var invoiceById = relatedInvoices.ToDictionary(x => x.Id);
            var invoiceReferenceById = postedInvoiceReferences
                .GroupBy(x => x.InvoiceId)
                .ToDictionary(x => x.Key, x => x.OrderBy(y => y.EntryDate).First());

            var postedVoucherIds = rows
                .Where(x => x.ReferenceType?.Equals("Voucher", StringComparison.OrdinalIgnoreCase) == true && x.ReferenceId.HasValue)
                .Select(x => x.ReferenceId!.Value)
                .Distinct()
                .ToList();

            var relatedVouchers = postedVoucherIds.Count == 0
                ? new List<Voucher>()
                : await context.Set<Voucher>()
                    .AsNoTracking()
                    .Where(voucher => postedVoucherIds.Contains(voucher.Id)
                        && (filter.IncludeAllPartyRelationships
                            ? voucher.CustomerId == filter.UserId || voucher.SupplierId == filter.UserId
                            : statementRole == UserRole.Customer
                                ? voucher.CustomerId == filter.UserId
                                : voucher.SupplierId == filter.UserId))
                    .ToListAsync();

            var voucherById = relatedVouchers.ToDictionary(x => x.Id);

            var resultRows = new List<UserStatementRowDto>();
            var totalTransactionAmount = relatedInvoices.Sum(invoice => Math.Abs(invoice.TotalAmount));
            var totalPurchaseOrderAmount = 0m;

            foreach (var row in rows)
            {
                invoiceById.TryGetValue(row.ReferenceType?.Equals("Invoice", StringComparison.OrdinalIgnoreCase) == true
                    ? row.ReferenceId ?? 0
                    : 0, out var relatedInvoice);
                voucherById.TryGetValue(row.ReferenceType?.Equals("Voucher", StringComparison.OrdinalIgnoreCase) == true
                    ? row.ReferenceId ?? 0
                    : 0, out var relatedVoucher);

                resultRows.Add(new UserStatementRowDto
                {
                    EntryDate = row.EntryDate,
                    EntryNumber = row.EntryNumber,
                    Description = AccountingTextLocalizer.ToArabic(string.IsNullOrWhiteSpace(row.LineDescription) ? row.EntryDescription : row.LineDescription!),
                    Reference = string.IsNullOrWhiteSpace(row.ReferenceNumber)
                        ? AccountingTextLocalizer.ReferenceLabel(row.ReferenceType, row.ReferenceId)
                        : AccountingTextLocalizer.ToArabic(row.ReferenceNumber),
                    ReferenceType = row.ReferenceType,
                    ReferenceId = row.ReferenceId,
                    Debit = row.Debit,
                    Credit = row.Credit,
                    DocumentAmount = relatedInvoice != null
                        ? Math.Abs(relatedInvoice.TotalAmount)
                        : relatedVoucher != null
                            ? Math.Abs(relatedVoucher.Amount)
                            : null,
                    PaymentMethod = relatedInvoice?.PaymentType?.ToString() ?? relatedVoucher?.PaymentType.ToString(),
                    DocumentType = relatedInvoice?.InvoiceType.ToString() ?? relatedVoucher?.VoucherType.ToString()
                });
            }

            var representedInvoiceIds = resultRows
                .Where(x => x.ReferenceType?.Equals("Invoice", StringComparison.OrdinalIgnoreCase) == true)
                .Select(x => x.ReferenceId)
                .Where(x => x.HasValue)
                .Select(x => x!.Value)
                .ToHashSet();

            foreach (var invoice in relatedInvoices.Where(x => !representedInvoiceIds.Contains(x.Id)))
            {
                if (!invoiceReferenceById.TryGetValue(invoice.Id, out var journalReference))
                    continue;

                resultRows.Add(new UserStatementRowDto
                {
                    EntryDate = journalReference.EntryDate,
                    EntryNumber = journalReference.EntryNumber,
                    Description = $"حركة فاتورة {InvoiceTypeLabel(invoice.InvoiceType)} #{invoice.InvoiceNumber} (بدون أثر على الرصيد)",
                    Reference = string.IsNullOrWhiteSpace(invoice.ReferenceNumber)
                        ? invoice.InvoiceNumber
                        : invoice.ReferenceNumber!,
                    ReferenceType = "Invoice",
                    ReferenceId = invoice.Id,
                    DocumentAmount = Math.Abs(invoice.TotalAmount),
                    PaymentMethod = invoice.PaymentType?.ToString(),
                    DocumentType = invoice.InvoiceType.ToString(),
                    IsDocumentSummary = true
                });
            }

            // Documents of this party that have no posted journal entry yet (accounting posting pending).
            // Journaled documents are already represented by their ledger lines above, so they are never
            // added again here (a cash sale has no party line and must not show as debt).
            // Pending credit documents and vouchers affect the balance; pending cash documents are info rows.
            // Pending rows dated before "From" go into the opening balance so the closing balance never
            // depends on the chosen start date.
            var pendingInvoices = await context.Set<Invoice>()
                .AsNoTracking()
                .Where(invoice => (invoice.Status == null
                        || invoice.Status == InvoiceStatus.Completed
                        || invoice.Status == InvoiceStatus.Posted
                        || invoice.Status == InvoiceStatus.Returned)
                    && (filter.IncludeAllPartyRelationships
                        ? invoice.CustomerId == filter.UserId || invoice.SupplierId == filter.UserId
                        : statementRole == UserRole.Customer
                            ? invoice.CustomerId == filter.UserId
                            : invoice.SupplierId == filter.UserId)
                    && (invoice.DocumentDate ?? invoice.CreatedDate) <= filter.To
                    && !context.Set<JournalEntry>().Any(entry =>
                        entry.Status == Domain.Accounting.Enums.JournalEntryStatus.Posted
                        && entry.ReferenceType == "Invoice"
                        && entry.ReferenceId == invoice.Id))
                .ToListAsync();

            foreach (var invoice in pendingInvoices)
            {
                var invoiceDate = invoice.DocumentDate ?? invoice.CreatedDate;
                var isCustomerInvoice = invoice.CustomerId == filter.UserId &&
                    (filter.IncludeAllPartyRelationships || statementRole == UserRole.Customer);
                var isSupplierInvoice = invoice.SupplierId == filter.UserId &&
                    (filter.IncludeAllPartyRelationships || statementRole == UserRole.Supplier);
                var amount = Math.Abs(invoice.TotalAmount);
                var debit = 0m;
                var credit = 0m;

                if (isCustomerInvoice && invoice.InvoiceType is InvoiceType.Sale or InvoiceType.Exchange)
                    debit = amount;
                else if (isCustomerInvoice && invoice.InvoiceType == InvoiceType.Return)
                    credit = amount;
                else if (isSupplierInvoice && invoice.InvoiceType == InvoiceType.Purchase)
                    credit = amount;
                else if (isSupplierInvoice && invoice.InvoiceType == InvoiceType.PurchaseReturn)
                    debit = amount;
                else
                    continue;

                if (invoice.PaymentType != PaymentType.Credit)
                {
                    // Paid document: no receivable/payable, listed for information only.
                    debit = 0m;
                    credit = 0m;
                }

                if (invoiceDate < filter.From)
                {
                    openingBalance += credit - debit;
                    continue;
                }

                resultRows.Add(new UserStatementRowDto
                {
                    EntryDate = invoiceDate,
                    EntryNumber = invoice.InvoiceNumber,
                    Description = $"بانتظار الترحيل المحاسبي — فاتورة {InvoiceTypeLabel(invoice.InvoiceType)} #{invoice.InvoiceNumber}",
                    Reference = invoice.ReferenceNumber ?? invoice.InvoiceNumber,
                    ReferenceType = "Invoice",
                    ReferenceId = invoice.Id,
                    DocumentAmount = amount,
                    PaymentMethod = invoice.PaymentType?.ToString(),
                    DocumentType = invoice.InvoiceType.ToString(),
                    IsDocumentSummary = true,
                    Debit = debit,
                    Credit = credit
                });
            }

            var pendingVouchers = await context.Set<Voucher>()
                .AsNoTracking()
                .Where(voucher => voucher.PostingStatus == Domain.Accounting.Enums.AccountingPostingStatus.Posted
                    && (filter.IncludeAllPartyRelationships
                        ? voucher.CustomerId == filter.UserId || voucher.SupplierId == filter.UserId
                        : statementRole == UserRole.Customer
                            ? voucher.CustomerId == filter.UserId
                            : voucher.SupplierId == filter.UserId)
                    && (voucher.VoucherDate ?? voucher.CreatedDate) <= filter.To
                    && !context.Set<JournalEntry>().Any(entry =>
                        entry.Status == Domain.Accounting.Enums.JournalEntryStatus.Posted
                        && entry.ReferenceType == "Voucher"
                        && entry.ReferenceId == voucher.Id))
                .ToListAsync();

            foreach (var voucher in pendingVouchers)
            {
                var isCustomerReceipt = voucher.CustomerId == filter.UserId && voucher.VoucherType == VoucherType.Receipt;
                var isSupplierPayment = voucher.SupplierId == filter.UserId && voucher.VoucherType == VoucherType.Payment;
                if (!isCustomerReceipt && !isSupplierPayment)
                    continue;

                var voucherDate = voucher.VoucherDate ?? voucher.CreatedDate;
                var debit = isSupplierPayment ? Math.Abs(voucher.Amount) : 0m;
                var credit = isCustomerReceipt ? Math.Abs(voucher.Amount) : 0m;
                if (voucherDate < filter.From)
                {
                    openingBalance += credit - debit;
                    continue;
                }

                var voucherNumber = voucher.VoucherNumber ?? voucher.Id.ToString();
                resultRows.Add(new UserStatementRowDto
                {
                    EntryDate = voucherDate,
                    EntryNumber = voucherNumber,
                    Description = $"بانتظار الترحيل المحاسبي — سند {(voucher.VoucherType == VoucherType.Receipt ? "قبض" : "صرف")} #{voucherNumber}",
                    Reference = voucher.ReferenceNumber ?? voucherNumber,
                    ReferenceType = "Voucher",
                    ReferenceId = voucher.Id,
                    DocumentAmount = Math.Abs(voucher.Amount),
                    PaymentMethod = voucher.PaymentType.ToString(),
                    DocumentType = voucher.VoucherType.ToString(),
                    IsDocumentSummary = true,
                    Debit = debit,
                    Credit = credit
                });
            }

            // Purchase orders are operational commitments, not accounting entries.
            // Show them in the supplier statement as zero-balance activity so the
            // supplier history is complete without changing receivables/payables.
            if (statementRole == UserRole.Supplier || filter.IncludeAllPartyRelationships)
            {
                var purchaseOrders = await context.Set<PurchaseOrder>()
                    .AsNoTracking()
                    .Where(order => order.SupplierId == filter.UserId
                        && (order.DocumentDate ?? order.CreatedDate) >= filter.From
                        && (order.DocumentDate ?? order.CreatedDate) <= filter.To)
                    .ToListAsync();

                totalPurchaseOrderAmount = purchaseOrders.Sum(order => Math.Abs(order.TotalAmount));

                foreach (var order in purchaseOrders)
                {
                    var orderDate = order.DocumentDate ?? order.CreatedDate;
                    resultRows.Add(new UserStatementRowDto
                    {
                        EntryDate = orderDate,
                        EntryNumber = order.OrderNumber,
                        Description = $"أمر شراء #{order.OrderNumber} ({order.Status}) — بدون أثر على الرصيد",
                        Reference = order.OrderNumber,
                        ReferenceType = "PurchaseOrder",
                        ReferenceId = order.Id,
                        DocumentAmount = Math.Abs(order.TotalAmount),
                        PaymentMethod = order.PaymentType?.ToString(),
                        DocumentType = $"PurchaseOrder ({order.Status})",
                        IsDocumentSummary = true
                    });
                }
            }

            resultRows = resultRows
                .OrderBy(x => x.EntryDate)
                .ThenBy(x => x.EntryNumber)
                .ThenBy(x => x.ReferenceId ?? 0)
                .ToList();

            var runningBalance = openingBalance;
            var totalDebit = 0m;
            var totalCredit = 0m;
            foreach (var resultRow in resultRows)
            {
                runningBalance += resultRow.Credit - resultRow.Debit;
                totalDebit += resultRow.Debit;
                totalCredit += resultRow.Credit;
                resultRow.RunningBalance = runningBalance;
            }

            var report = new UserStatementReportDto
            {
                UserId = user.Id,
                UserName = user.Name,
                Role = user.Role,
                OpeningBalance = openingBalance,
                TotalDebit = totalDebit,
                TotalCredit = totalCredit,
                ClosingBalance = runningBalance,
                TotalTransactionAmount = totalTransactionAmount,
                TotalPurchaseOrderAmount = totalPurchaseOrderAmount,
                Rows = resultRows
            };

            return Result<UserStatementReportDto>.Ok(report);
        }

        private static string InvoiceTypeLabel(InvoiceType type) => type switch
        {
            InvoiceType.Sale => "بيع",
            InvoiceType.Return => "مرتجع مبيعات",
            InvoiceType.Exchange => "استبدال",
            InvoiceType.Purchase => "شراء",
            InvoiceType.PurchaseReturn => "مرتجع مشتريات",
            _ => type.ToString()
        };

        private async Task<int> GetPartyControlAccountIdAsync(ApplicationDbContext context, UserRole role)
        {
            var isSupplier = role == UserRole.Supplier;
            var settingKey = isSupplier
                ? AccountingService.AccountsPayableAccountCodeKey
                : AccountingService.AccountsReceivableAccountCodeKey;
            var defaultCode = isSupplier ? "2110000000" : "1140000000";
            var legacyCode = isSupplier ? "2101" : "1104";
            var configuredCode = await context.AppSettings
                .AsNoTracking()
                .Where(x => x.Key == settingKey)
                .Select(x => x.Value)
                .FirstOrDefaultAsync();

            var candidates = new[] { configuredCode?.Trim(), defaultCode, legacyCode }
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct()
                .ToList();

            return await context.Set<Account>()
                .AsNoTracking()
                .Where(x => candidates.Contains(x.Code))
                .OrderBy(x => x.Code == configuredCode ? 0 : x.Code == defaultCode ? 1 : 2)
                .Select(x => x.Id)
                .FirstOrDefaultAsync();
        }
    }
}
