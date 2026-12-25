using AutoMapper;
using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Application.Service.Generic;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Core.Interface;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Accounting.Enums;
using RaccoonWarehouse.Domain.Checks;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Users;
using RaccoonWarehouse.Domain.Vouchers;
using RaccoonWarehouse.Domain.Vouchers.DTOs;

namespace RaccoonWarehouse.Application.Service.Vouchers
{
    public class VoucherService : GenericService<Voucher, VoucherWriteDto, VoucherReadDto>, IVoucherService
    {
        private readonly IUOW _uow;
        private readonly IMapper _mapper;
        private readonly IAccountingService? _accountingService;
        private readonly IPermissionService _permissions;

        public VoucherService(ApplicationDbContext context, IUOW uow, IMapper mapper,
            IAccountingService? accountingService, IPermissionService permissions) : base(context, uow, mapper)
        {
            _uow = uow;
            _mapper = mapper;
            _accountingService = accountingService;
            _permissions = permissions;
        }

        private bool CanManageVoucher(VoucherType type) => type switch
        {
            VoucherType.Receipt => _permissions.HasPermission("Accounting.Receipts", PermissionLevel.Admin),
            VoucherType.Payment => _permissions.HasPermission("Accounting.Payments", PermissionLevel.Admin),
            _ => true
        };

        public override async Task<Result<VoucherWriteDto>> CreateAsync(VoucherWriteDto dto)
        {
            if (!CanManageVoucher(dto.VoucherType))
                return Result<VoucherWriteDto>.Fail("Permission denied for this voucher type.");
            try
            {
                if (dto.Id <= 0)
                {
                    if (!int.TryParse(dto.VoucherNumber, out var voucherNumber) || voucherNumber < 100 || voucherNumber > 99999)
                        return Result<VoucherWriteDto>.Fail("Voucher number must contain 3 to 5 digits / رقم السند يجب أن يتكون من 3 إلى 5 أرقام.");

                    var voucherNumberExists = await _uow.Vouchers.GetAllAsQueryable()
                        .AnyAsync(voucher => voucher.VoucherNumber == dto.VoucherNumber);
                    if (voucherNumberExists)
                        return Result<VoucherWriteDto>.Fail("Voucher number already exists / رقم السند موجود مسبقاً.");
                }

                var duplicateCheck = await RaccoonWarehouse.Application.Service.Checks.CheckDuplicateRule.ValidateNewAsync(
                    _context,
                    dto.Checks,
                    RaccoonWarehouse.Application.Service.Checks.CheckWorkflow.IsIssued(null, null, dto.VoucherType, null));
                if (duplicateCheck != null)
                    return Result<VoucherWriteDto>.Fail(duplicateCheck);

                var now = GetJordanNow();
                dto.CreatedDate = dto.CreatedDate == default ? now : dto.CreatedDate;
                dto.UpdatedDate = now;

                var voucher = _mapper.Map<Voucher>(dto);
                voucher.CreatedDate = dto.CreatedDate;
                voucher.UpdatedDate = dto.UpdatedDate;
                voucher.Checks = BuildChecks(dto, voucher, now);

                await _uow.Vouchers.AddAsync(voucher);
                await _uow.CommitAsync();

                dto.Id = voucher.Id;

                if (_accountingService != null)
                {
                    var journalResult = await _accountingService.PostVoucherEntryAsync(dto);
                    if (!journalResult.Success)
                    {
                        await _uow.Vouchers.DeleteAsync(voucher.Id);
                        await _uow.CommitAsync();
                        return Result<VoucherWriteDto>.Fail($"Voucher creation was rolled back because accounting posting failed: {journalResult.Message}");
                    }

                    voucher.PostingStatus = journalResult.Data?.Id > 0
                        ? AccountingPostingStatus.Posted
                        : AccountingPostingStatus.NotPosted;
                    await _uow.Vouchers.UpdateAsync(voucher);
                    await _uow.CommitAsync();
                }

                return Result<VoucherWriteDto>.Ok(dto);
            }
            catch (Exception ex)
            {
                return Result<VoucherWriteDto>.Fail("خطأ أثناء إضافة السند: " + ex.Message);
            }
        }

        public override async Task<Result<VoucherWriteDto>> UpdateAsync(VoucherWriteDto dto)
        {
            try
            {
                if (dto.Id <= 0)
                    return Result<VoucherWriteDto>.Fail("Voucher id is required.");

                var voucher = await _uow.Vouchers.GetAllAsQueryable()
                    .Include(x => x.Checks)
                    .FirstOrDefaultAsync(x => x.Id == dto.Id);

                if (voucher == null)
                    return Result<VoucherWriteDto>.Fail("Voucher not found.");
                if (!CanManageVoucher(voucher.VoucherType) || !CanManageVoucher(dto.VoucherType))
                    return Result<VoucherWriteDto>.Fail("Permission denied for this voucher type.");

                // A check that already moved (deposited, cleared, bounced, cancelled) has its own
                // posted entries; the voucher may only be saved with the same checks, which are kept.
                var existingChecks = voucher.Checks?.ToList() ?? new List<Check>();
                var keepProcessedChecks = existingChecks.Any(x => x.Status != RaccoonWarehouse.Domain.Enums.CheckStatus.Pending);
                if (keepProcessedChecks && !RaccoonWarehouse.Application.Service.Checks.CheckWorkflow.SameChecks(existingChecks, dto.Checks))
                    return Result<VoucherWriteDto>.Fail(RaccoonWarehouse.Application.Service.Checks.CheckWorkflow.ProcessedChecksLockedMessage);

                // Only when the checks are replaced; checks already on this voucher are not duplicates.
                if (!keepProcessedChecks)
                {
                    var duplicateCheck = await RaccoonWarehouse.Application.Service.Checks.CheckDuplicateRule.ValidateNewAsync(
                        _context,
                        dto.Checks,
                        RaccoonWarehouse.Application.Service.Checks.CheckWorkflow.IsIssued(null, null, dto.VoucherType, null),
                        voucherId: voucher.Id);
                    if (duplicateCheck != null)
                        return Result<VoucherWriteDto>.Fail(duplicateCheck);
                }

                var now = GetJordanNow();
                var hadPostedAccounting = voucher.PostingStatus == AccountingPostingStatus.Posted;

                // Check before saving that the voucher's entry can be reversed and reposted.
                if (_accountingService != null && hadPostedAccounting)
                {
                    var editable = await _accountingService.EnsureDocumentEditableAsync("Voucher", voucher.Id, voucher.CreatedDate);
                    if (!editable.Success)
                        return Result<VoucherWriteDto>.Fail(editable.Message);
                }

                dto.CreatedDate = voucher.CreatedDate;
                dto.UpdatedDate = now;

                _mapper.Map(dto, voucher);
                voucher.CreatedDate = dto.CreatedDate;
                voucher.UpdatedDate = dto.UpdatedDate;

                if (keepProcessedChecks)
                {
                    voucher.Checks = existingChecks;
                }
                else
                {
                    if (voucher.Checks != null && voucher.Checks.Count > 0)
                        _context.Set<Check>().RemoveRange(voucher.Checks);

                    voucher.Checks = BuildChecks(dto, voucher, now);
                }

                await _uow.Vouchers.UpdateAsync(voucher);
                await _uow.CommitAsync();

                if (_accountingService != null)
                {
                    if (hadPostedAccounting)
                    {
                        var reverseResult = await _accountingService.ReverseJournalByReferenceAsync(
                            "Voucher",
                            voucher.Id,
                            $"Repost voucher #{voucher.VoucherNumber ?? voucher.Id.ToString()} after update");

                        if (!reverseResult.Success)
                            return Result<VoucherWriteDto>.Fail($"Voucher update was blocked because accounting reversal failed: {reverseResult.Message}");
                    }

                    var repostResult = await _accountingService.PostVoucherEntryAsync(dto);
                    if (!repostResult.Success)
                        return Result<VoucherWriteDto>.Fail($"Voucher data was updated but accounting repost failed: {repostResult.Message}");

                    voucher.PostingStatus = repostResult.Data?.Id > 0
                        ? AccountingPostingStatus.Posted
                        : AccountingPostingStatus.NotPosted;
                    await _uow.Vouchers.UpdateAsync(voucher);
                    await _uow.CommitAsync();
                }

                return Result<VoucherWriteDto>.Ok(dto, "Voucher updated successfully.");
            }
            catch (Exception ex)
            {
                return Result<VoucherWriteDto>.Fail("خطأ أثناء تعديل السند: " + ex.Message);
            }
        }

        public async Task<List<VoucherReadDto>> SearchVouchersAsync(
            string? voucherNumber,
            string? customerName,
            DateTime? dateFrom,
            DateTime? dateTo,
            PaymentType? paymentType,
            VoucherType? type,
            int? cashierSessionId = null,
            bool includeChecks = true,
            int? maxResults = null)
        {
            var query = _uow.Vouchers.GetAllAsQueryable().AsNoTracking();

            if (includeChecks)
                query = query.Include(v => v.Checks);

            if (type.HasValue)
                query = query.Where(d => d.VoucherType == type.Value);

            if (paymentType.HasValue)
                query = query.Where(d => d.PaymentType == paymentType.Value);

            if (!string.IsNullOrWhiteSpace(voucherNumber))
            {
                var numberSearch = voucherNumber.Trim();
                query = query.Where(d => d.VoucherNumber != null && d.VoucherNumber.Contains(numberSearch));
            }

            if (!string.IsNullOrWhiteSpace(customerName))
            {
                var accountSearch = customerName.Trim();
                query = query.Where(d =>
                    (d.VoucherNumber != null && d.VoucherNumber.Contains(accountSearch)) ||
                    (d.ReferenceNumber != null && d.ReferenceNumber.Contains(accountSearch)) ||
                    (d.Notes != null && d.Notes.Contains(accountSearch)) ||
                    (d.CustomerId.HasValue && _context.Set<User>().Any(u => u.Id == d.CustomerId.Value && u.Name.Contains(accountSearch))) ||
                    (d.SupplierId.HasValue && _context.Set<User>().Any(u => u.Id == d.SupplierId.Value && u.Name.Contains(accountSearch))) ||
                    (d.CreatedBy.HasValue && _context.Set<User>().Any(u => u.Id == d.CreatedBy.Value && u.Name.Contains(accountSearch))));
            }

            if (dateFrom.HasValue)
                query = query.Where(d => d.CreatedDate >= dateFrom.Value);

            if (dateTo.HasValue)
                query = query.Where(d => d.CreatedDate <= dateTo.Value);

            if (cashierSessionId.HasValue)
                query = query.Where(d => d.CashierSessionId == cashierSessionId.Value);

            query = query.OrderByDescending(d => d.CreatedDate).ThenByDescending(d => d.Id);

            if (maxResults is > 0)
                query = query.Take(maxResults.Value);

            var result = await query.ToListAsync();
            return _mapper.Map<List<VoucherReadDto>>(result);
        }

        private static List<Check> BuildChecks(VoucherWriteDto dto, Voucher voucher, DateTime now)
        {
            if (dto.Checks == null || dto.Checks.Count == 0)
                return new List<Check>();

            return dto.Checks.Select(c => new Check
            {
                CheckNumber = c.CheckNumber,
                BankName = c.BankName,
                DueDate = c.DueDate,
                Amount = c.Amount,
                Notes = c.Notes,
                Voucher = voucher,
                CreatedDate = now,
                UpdatedDate = now
            }).ToList();
        }

        private static DateTime GetJordanNow()
        {
            var jordanTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Jordan Standard Time");
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, jordanTimeZone);
        }
    }

    public interface IVoucherService : IGenericService<Voucher, VoucherWriteDto, VoucherReadDto>
    {
        Task<List<VoucherReadDto>> SearchVouchersAsync(
            string? voucherNumber,
            string? customerName,
            DateTime? dateFrom,
            DateTime? dateTo,
            PaymentType? paymentType,
            VoucherType? type,
            int? cashierSessionId = null,
            bool includeChecks = true,
            int? maxResults = null);
    }
}
