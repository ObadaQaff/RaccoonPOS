using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Application.Service.FinancialTransactions;
using RaccoonWarehouse.Application.Service.Vouchers;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Accounting.Accounts;
using RaccoonWarehouse.Domain.Accounting.Enums;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.FinancialTransactions.DTOs;
using RaccoonWarehouse.Domain.Insurance;
using RaccoonWarehouse.Domain.Vouchers.DTOs;
using System.Data;

namespace RaccoonWarehouse.Application.Service.Insurance;

/// <summary>Saves an insurer receipt as one unit: voucher, cash movement, ledger entry and claims. All of it or none of it.</summary>
public sealed class InsuranceReceiptService
{
    private readonly ApplicationDbContext _db;
    private readonly IVoucherService _vouchers;
    private readonly IFinancialTransactionService _financial;
    private readonly IInsuranceManagementService _insurance;
    private readonly IAccountingPostingMappingService _accounts;

    public InsuranceReceiptService(ApplicationDbContext db, IVoucherService vouchers,
        IFinancialTransactionService financial, IInsuranceManagementService insurance,
        IAccountingPostingMappingService accounts)
    {
        _db = db;
        _vouchers = vouchers;
        _financial = financial;
        _insurance = insurance;
        _accounts = accounts;
    }

    /// <summary>Only claims the insurer has approved can be paid (same rule as RecordPaymentAsync).</summary>
    public static bool IsPayable(InsuranceClaimSummaryDto claim) => claim.OutstandingAmount > 0m
        && claim.Status is InsuranceClaimStatus.Approved or InsuranceClaimStatus.PartiallyApproved
            or InsuranceClaimStatus.PartiallyPaid or InsuranceClaimStatus.PartiallySettled;

    public async Task<Result<int>> SaveAsync(int companyId, VoucherWriteDto voucher, FinancialPostDto movement)
    {
        await using var transaction = _db.Database.IsRelational() && _db.Database.CurrentTransaction == null
            ? await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable) : null;

        async Task<Result<int>> UndoAsync(string message)
        {
            if (transaction != null) await transaction.RollbackAsync();
            _db.ChangeTracker.Clear();
            return Result<int>.Fail(message);
        }

        try
        {
            var receivableId = await new PosInsuranceBillingService(_db).EnsureReceivableAccountAsync(companyId);
            // The voucher entry must credit this insurer, not the general "other receivables" account.
            voucher.CounterpartAccountId = receivableId;
            voucher.CustomerId = null;
            var accountError = await ApplyChosenAccountAsync(voucher, movement, receivableId);
            if (accountError != null) return await UndoAsync(accountError);
            var saved = await _vouchers.CreateAsync(voucher);
            if (!saved.Success || saved.Data == null) return await UndoAsync(saved.Message);

            movement.SourceId = saved.Data.Id;
            movement.CounterpartAccountId = receivableId;
            var posted = await _financial.PostAsync(movement);
            if (!posted.Success || posted.Data == null) return await UndoAsync(posted.Message);

            var payment = await _insurance.RecordPaymentAsync(new InsuranceClaimPaymentWriteDto
            {
                InsuranceCompanyId = companyId,
                ReceiptNumber = voucher.VoucherNumber ?? string.Empty,
                PaymentDate = voucher.CreatedDate,
                Amount = voucher.Amount,
                FinancialTransactionId = posted.Data.Id,
                Notes = voucher.Notes,
                Allocations = new List<InsuranceClaimPaymentAllocationDto>()
            });
            if (!payment.Success) return await UndoAsync(payment.Message);

            if (transaction != null) await transaction.CommitAsync();
            return Result<int>.Ok(saved.Data.Id);
        }
        catch (Exception ex)
        {
            return await UndoAsync(ex.Message);
        }
    }

    // The account chosen in Accounting settings replaces the payment method's account.
    // Checks keep theirs: depositing and clearing them moves the money out of "checks in hand".
    private async Task<string?> ApplyChosenAccountAsync(VoucherWriteDto voucher, FinancialPostDto movement, int receivableId)
    {
        if (voucher.PaymentType == PaymentType.Check) return null;
        var chosen = await _accounts.GetChosenAccountIdAsync(AccountingPostingMappingService.InsuranceReceiptAccountKey, voucher.CreatedDate);
        if (chosen is not int accountId) return null;

        var account = await _db.Set<Account>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == accountId);
        if (account == null || !account.IsActive || !account.IsPosting || account.AccountType != AccountType.Asset || accountId == receivableId)
            return "حساب (صندوق قبض التأمين) في إعدادات المحاسبة غير صالح. اختر حساب أصول فعالًا وقابلًا للترحيل.";

        voucher.SettlementAccountId = accountId;
        // Money that goes to another account never enters the open POS drawer, so the session must not expect it.
        var drawerId = await _accounts.ResolveAccountIdAsync("Sales.Pos.Cash", AccountingService.PosCashAccountCodeKey, "1120000000", voucher.CreatedDate);
        if (accountId != drawerId)
        {
            voucher.CashierSessionId = null;
            movement.CashierSessionId = null;
        }
        return null;
    }
}
