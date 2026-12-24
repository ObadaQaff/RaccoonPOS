using AutoMapper;
using RaccoonWarehouse.Core.Interface;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Application.Service.Generic;
using RaccoonWarehouse.Domain.Accounting.Accounts;
using RaccoonWarehouse.Domain.Accounting.Enums;
using RaccoonWarehouse.Domain.Accounting.JournalEntries.DTOs;
using RaccoonWarehouse.Domain.Checks;
using RaccoonWarehouse.Domain.Checks.DTOs;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RaccoonWarehouse.Application.Service.Checks
{
    /// <summary>
    /// What a status change will do, shown to the user before it is confirmed.
    /// </summary>
    public class CheckStatusChangePreview
    {
        public int CheckId { get; set; }
        public string CheckNumber { get; set; } = string.Empty;
        public string BankName { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public DateTime DueDate { get; set; }
        public CheckStatus CurrentStatus { get; set; }
        public CheckStatus TargetStatus { get; set; }
        public bool IsIssued { get; set; }
        public CheckRuleError Error { get; set; }
        public bool HasJournal { get; set; }
        public string? DebitAccountCode { get; set; }
        public string? DebitAccountNameAr { get; set; }
        public string? DebitAccountNameEn { get; set; }
        public string? CreditAccountCode { get; set; }
        public string? CreditAccountNameAr { get; set; }
        public string? CreditAccountNameEn { get; set; }
    }

    public class CheckService : GenericService<Check, CheckWriteDto, CheckReadDto>, ICheckService
    {
        private readonly IUOW _uow;
        private readonly IMapper _mapper;
        private readonly IAccountingService? _accountingService;

        public CheckService(
            ApplicationDbContext context,
            IUOW uow,
            IMapper mapper,
            IAccountingService? accountingService = null) : base(context, uow, mapper)
        {
            _uow = uow;
            _mapper = mapper;
            _accountingService = accountingService;
        }

        public async Task<Result<CheckWriteDto>> UpdateStatusAsync(int checkId, CheckStatus status)
        {
            if (checkId <= 0)
                return Result<CheckWriteDto>.Fail("Check id is required.");

            var check = await _context.Set<Check>().FirstOrDefaultAsync(x => x.Id == checkId);
            if (check == null)
                return Result<CheckWriteDto>.Fail("Check not found.");

            check.Status = status;
            check.UpdatedDate = GetJordanNow();
            await _context.SaveChangesAsync();

            return Result<CheckWriteDto>.Ok(_mapper.Map<CheckWriteDto>(check), "Check status updated successfully.");
        }

        public async Task<Result<CheckStatusChangePreview>> GetStatusChangePreviewAsync(int checkId, CheckStatus targetStatus)
        {
            var context = await LoadStatusChangeContextAsync(checkId, targetStatus);
            if (context == null)
                return Result<CheckStatusChangePreview>.Fail($"Check not found (Id {checkId}).");

            var preview = new CheckStatusChangePreview
            {
                CheckId = context.Check.Id,
                CheckNumber = context.Check.CheckNumber ?? string.Empty,
                BankName = context.Check.BankName ?? string.Empty,
                Amount = context.Check.Amount,
                DueDate = context.Check.DueDate,
                CurrentStatus = context.CurrentStatus,
                TargetStatus = targetStatus,
                IsIssued = context.IsIssued,
                Error = context.Error
            };

            if (context.Error == CheckRuleError.None && context.Plan != null)
            {
                var debit = await ResolveRoleAccountAsync(context.Plan.Debit, context);
                var credit = await ResolveRoleAccountAsync(context.Plan.Credit, context);

                preview.HasJournal = true;
                preview.DebitAccountCode = debit.Code;
                preview.DebitAccountNameAr = string.IsNullOrWhiteSpace(debit.ArabicName) ? debit.Name : debit.ArabicName;
                preview.DebitAccountNameEn = string.IsNullOrWhiteSpace(debit.EnglishName) ? debit.Name : debit.EnglishName;
                preview.CreditAccountCode = credit.Code;
                preview.CreditAccountNameAr = string.IsNullOrWhiteSpace(credit.ArabicName) ? credit.Name : credit.ArabicName;
                preview.CreditAccountNameEn = string.IsNullOrWhiteSpace(credit.EnglishName) ? credit.Name : credit.EnglishName;
            }

            return Result<CheckStatusChangePreview>.Ok(preview);
        }

        public async Task<Result<CheckWriteDto>> ChangeStatusAsync(int checkId, CheckStatus targetStatus, DateTime movementDate)
        {
            var now = GetJordanNow();
            if (movementDate.Date > now.Date)
                return Result<CheckWriteDto>.Fail(CheckWorkflow.ToRuleMessage(CheckRuleError.FutureMovementDate));

            var context = await LoadStatusChangeContextAsync(checkId, targetStatus);
            if (context == null)
                return Result<CheckWriteDto>.Fail($"Check not found (Id {checkId}).");

            if (context.Error != CheckRuleError.None)
                return Result<CheckWriteDto>.Fail(CheckWorkflow.ToRuleMessage(context.Error));

            var check = context.Check;
            var ownsTransaction = _context.Database.IsRelational() && _context.Database.CurrentTransaction == null;
            await using var transaction = ownsTransaction
                ? await _context.Database.BeginTransactionAsync()
                : null;

            if (context.Plan != null)
            {
                if (_accountingService == null)
                    return Result<CheckWriteDto>.Fail("Accounting service is not available.");

                var debit = await ResolveRoleAccountAsync(context.Plan.Debit, context);
                var credit = await ResolveRoleAccountAsync(context.Plan.Credit, context);
                var description = BuildDescription(check, targetStatus);
                var entryDate = movementDate.Date == now.Date ? now : movementDate.Date;

                var debitIsCounterparty = context.Plan.Debit == CheckAccountRole.Counterparty;
                var creditIsCounterparty = context.Plan.Credit == CheckAccountRole.Counterparty;

                var postResult = await _accountingService.PostJournalEntryAsync(new JournalEntryWriteDto
                {
                    EntryDate = entryDate,
                    Description = description,
                    ReferenceType = $"Check.{targetStatus}",
                    ReferenceId = check.Id,
                    Lines = new List<JournalEntryLineWriteDto>
                    {
                        new()
                        {
                            AccountId = debit.Id,
                            Debit = check.Amount,
                            CustomerId = debitIsCounterparty ? context.CustomerId : null,
                            SupplierId = debitIsCounterparty ? context.SupplierId : null,
                            Description = description
                        },
                        new()
                        {
                            AccountId = credit.Id,
                            Credit = check.Amount,
                            CustomerId = creditIsCounterparty ? context.CustomerId : null,
                            SupplierId = creditIsCounterparty ? context.SupplierId : null,
                            Description = description
                        }
                    }
                });

                if (!postResult.Success)
                    return Result<CheckWriteDto>.Fail(postResult.Message ?? "Could not post the check entry.");
            }

            check.Status = targetStatus;
            check.UpdatedDate = now;
            await _context.SaveChangesAsync();

            if (transaction != null)
                await transaction.CommitAsync();

            return Result<CheckWriteDto>.Ok(_mapper.Map<CheckWriteDto>(check), "Check status updated successfully.");
        }

        public async Task<Result<CheckWriteDto>> UpdateDetailsAsync(CheckWriteDto dto)
        {
            if (dto == null)
                return Result<CheckWriteDto>.Fail("Check is required.");

            // The row is looked up by whatever id the screen holds; no assumption about its range.
            var check = await _context.Set<Check>().FirstOrDefaultAsync(x => x.Id == dto.Id);
            if (check == null)
                return Result<CheckWriteDto>.Fail($"Check not found (Id {dto.Id}).");

            if (dto.Amount != check.Amount)
            {
                if (IsAmountLocked(check.Status, check.InvoiceId, check.VoucherId, check.StockDocumentId))
                    return Result<CheckWriteDto>.Fail(CheckWorkflow.ToRuleMessage(CheckRuleError.AmountLocked));

                if (dto.Amount <= 0m)
                    return Result<CheckWriteDto>.Fail("Check amount must be greater than zero.");

                check.Amount = dto.Amount;
            }

            check.CheckNumber = (dto.CheckNumber ?? string.Empty).Trim();
            check.BankName = string.IsNullOrWhiteSpace(dto.BankName) ? "-" : dto.BankName.Trim();
            check.DueDate = dto.DueDate;
            check.Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim();
            check.UpdatedDate = GetJordanNow();
            await _context.SaveChangesAsync();

            return Result<CheckWriteDto>.Ok(_mapper.Map<CheckWriteDto>(check), "Check updated successfully.");
        }

        /// <summary>
        /// The amount is part of the source document's posted entry, so it can only be
        /// changed on a pending check that has no source document.
        /// </summary>
        public static bool IsAmountLocked(CheckStatus status, int? invoiceId, int? voucherId, int? stockDocumentId)
            => status != CheckStatus.Pending || invoiceId.HasValue || voucherId.HasValue || stockDocumentId.HasValue;

        private sealed class StatusChangeContext
        {
            public Check Check { get; init; } = null!;
            public CheckStatus CurrentStatus { get; init; }
            public bool IsIssued { get; init; }
            public CheckRuleError Error { get; init; }
            public CheckPostingPlan? Plan { get; init; }
            public bool CounterpartyIsPayable { get; init; }
            public bool CounterpartyIsReceivable { get; init; }
            public int? CustomerId { get; init; }
            public int? SupplierId { get; init; }
        }

        private async Task<StatusChangeContext?> LoadStatusChangeContextAsync(int checkId, CheckStatus targetStatus)
        {
            var check = await _context.Set<Check>()
                .Include(x => x.Invoice)
                .Include(x => x.Voucher)
                .Include(x => x.StockDocument)
                .FirstOrDefaultAsync(x => x.Id == checkId);
            if (check == null)
                return null;

            var currentStatus = Enum.IsDefined(typeof(CheckStatus), check.Status) ? check.Status : CheckStatus.Pending;
            var isIssued = IsIssued(check);
            var error = CheckWorkflow.Validate(isIssued, currentStatus, targetStatus);

            CheckPostingPlan? plan = null;
            if (error == CheckRuleError.None)
            {
                var depositWasPostedToBank = !isIssued
                    && currentStatus == CheckStatus.Deposited
                    && await DepositWasPostedToBankAsync(check.Id);
                plan = CheckWorkflow.GetPostingPlan(isIssued, currentStatus, targetStatus, depositWasPostedToBank);
            }

            var invoiceType = check.Invoice?.InvoiceType;
            var voucherType = check.Voucher?.VoucherType;
            var stockDocumentType = check.StockDocument?.Type;
            var counterpartyIsPayable = invoiceType is InvoiceType.Purchase or InvoiceType.PurchaseReturn
                || voucherType == VoucherType.Payment
                || stockDocumentType == StockVoucherType.In;
            var counterpartyIsReceivable = !counterpartyIsPayable
                && (check.InvoiceId.HasValue || voucherType == VoucherType.Receipt);

            var customerId = check.Invoice?.CustomerId ?? check.Voucher?.CustomerId;
            var supplierId = check.Invoice?.SupplierId ?? check.Voucher?.SupplierId ?? check.StockDocument?.SupplierId;
            if (counterpartyIsPayable)
                customerId = null;
            else if (customerId.HasValue)
                supplierId = null;

            return new StatusChangeContext
            {
                Check = check,
                CurrentStatus = currentStatus,
                IsIssued = isIssued,
                Error = error,
                Plan = plan,
                CounterpartyIsPayable = counterpartyIsPayable,
                CounterpartyIsReceivable = counterpartyIsReceivable,
                CustomerId = customerId,
                SupplierId = supplierId
            };
        }

        private static bool IsIssued(Check check)
            => CheckWorkflow.IsIssued(check.Invoice?.InvoiceType, check.Voucher?.VoucherType, check.StockDocument?.Type);

        /// <summary>
        /// Checks deposited before the under-collection account was used posted their
        /// deposit straight to the bank. Those must not debit the bank again on clearing.
        /// </summary>
        private async Task<bool> DepositWasPostedToBankAsync(int checkId)
        {
            var underCollection = await ResolveSystemAccountAsync(
                AccountingService.ChecksUnderCollectionAccountCodeKey, "1181000000");
            var referenceType = $"Check.{CheckStatus.Deposited}";

            var depositEntry = await _context.JournalEntries
                .AsNoTracking()
                .Include(x => x.Lines)
                .Where(x => x.ReferenceType == referenceType
                    && x.ReferenceId == checkId
                    && x.Status != JournalEntryStatus.Reversed)
                .OrderByDescending(x => x.CreatedDate)
                .FirstOrDefaultAsync();

            if (depositEntry == null)
                return true;

            return !depositEntry.Lines.Any(x => x.AccountId == underCollection.Id && x.Debit > 0m);
        }

        private Task<Account> ResolveRoleAccountAsync(CheckAccountRole role, StatusChangeContext context) => role switch
        {
            CheckAccountRole.ChecksInHand => ResolveSystemAccountAsync(AccountingService.ChecksInHandAccountCodeKey, "1180000000"),
            CheckAccountRole.ChecksUnderCollection => ResolveSystemAccountAsync(AccountingService.ChecksUnderCollectionAccountCodeKey, "1181000000"),
            CheckAccountRole.Bank => ResolveSystemAccountAsync(AccountingService.BankAccountCodeKey, "1130000000"),
            CheckAccountRole.IssuedChecksPayable => ResolveSystemAccountAsync(AccountingService.IssuedChecksPayableAccountCodeKey, "2140000000"),
            _ => context.CounterpartyIsPayable
                ? ResolveSystemAccountAsync(AccountingService.AccountsPayableAccountCodeKey, "2110000000")
                : context.CounterpartyIsReceivable
                    ? ResolveSystemAccountAsync(AccountingService.AccountsReceivableAccountCodeKey, "1140000000")
                    : ResolveSystemAccountAsync(AccountingService.OtherReceivablesAccountCodeKey, "1170000000")
        };

        private async Task<Account> ResolveSystemAccountAsync(string settingKey, string fallbackCode)
        {
            var code = await _context.AppSettings
                .AsNoTracking()
                .Where(x => x.Key == settingKey)
                .Select(x => x.Value)
                .FirstOrDefaultAsync();

            code = string.IsNullOrWhiteSpace(code) ? fallbackCode : code.Trim();

            var account = await _uow.Accounts.GetByCodeAsync(code, activeOnly: false)
                ?? await _uow.Accounts.GetByCodeAsync(fallbackCode, activeOnly: false);

            if (account == null)
                throw new InvalidOperationException($"System account '{settingKey}' ({code}) was not found.");

            return account;
        }

        private static string BuildDescription(Check check, CheckStatus targetStatus)
        {
            var action = targetStatus switch
            {
                CheckStatus.Deposited => "إيداع شيك",
                CheckStatus.Cleared => "تصفية شيك",
                CheckStatus.Bounced => "شيك راجع",
                CheckStatus.Cancelled => "إلغاء شيك",
                _ => "تغيير حالة شيك"
            };

            var bank = string.IsNullOrWhiteSpace(check.BankName) || check.BankName.Trim() == "-"
                ? string.Empty
                : $" - {check.BankName.Trim()}";

            return $"{action} رقم {check.CheckNumber}{bank} | Check #{check.CheckNumber}";
        }

        private static DateTime GetJordanNow()
        {
            var jordanTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Jordan Standard Time");
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, jordanTimeZone);
        }
    }
    public interface ICheckService : IGenericService<Check, CheckWriteDto, CheckReadDto>
    {
        Task<Result<CheckWriteDto>> UpdateStatusAsync(int checkId, CheckStatus status);
        Task<Result<CheckStatusChangePreview>> GetStatusChangePreviewAsync(int checkId, CheckStatus targetStatus);
        Task<Result<CheckWriteDto>> ChangeStatusAsync(int checkId, CheckStatus targetStatus, DateTime movementDate);
        Task<Result<CheckWriteDto>> UpdateDetailsAsync(CheckWriteDto dto);
    }
}
