using RaccoonWarehouse.Domain.Checks;
using RaccoonWarehouse.Domain.Checks.DTOs;
using RaccoonWarehouse.Domain.Enums;

namespace RaccoonWarehouse.Application.Service.Checks
{
    public enum CheckRuleError
    {
        None = 0,
        AlreadyInStatus,
        UnsupportedTarget,
        IssuedCannotBeDeposited,
        OnlyPendingCanBeDeposited,
        DepositBeforeClearing,
        OnlyPendingIssuedCanBeCleared,
        OnlyPendingCanBeCancelled,
        OnlyPendingIssuedCanBeBounced,
        CannotBounceFromCurrentStatus,
        AmountLocked,
        FutureMovementDate
    }

    public enum CheckAccountRole
    {
        ChecksInHand,
        ChecksUnderCollection,
        Bank,
        IssuedChecksPayable,
        Counterparty
    }

    public sealed record CheckPostingPlan(CheckAccountRole Debit, CheckAccountRole Credit);

    /// <summary>
    /// Single place for check rules: direction (issued / received), allowed status
    /// transitions and the two accounts each transition posts to.
    /// </summary>
    public static class CheckWorkflow
    {
        public const string RuleMessagePrefix = "CheckRule.";

        public static string ToRuleMessage(CheckRuleError error) => RuleMessagePrefix + error;

        public static bool TryParseRuleMessage(string? message, out CheckRuleError error)
        {
            error = CheckRuleError.None;
            return !string.IsNullOrWhiteSpace(message)
                && message.StartsWith(RuleMessagePrefix, StringComparison.Ordinal)
                && Enum.TryParse(message.Substring(RuleMessagePrefix.Length), out error);
        }

        /// <summary>
        /// Checks on the purchase side (purchase and purchase return) are our own issued
        /// checks: a purchase return "by check" reduces the check issued on the original
        /// purchase. Checks on the sales side are received checks.
        /// </summary>
        public static bool IsOutgoingInvoiceCheck(InvoiceType invoiceType)
            => invoiceType is InvoiceType.Purchase or InvoiceType.PurchaseReturn;

        /// <summary>True for a check we wrote (issued), false for a check we received.</summary>
        public static bool IsIssued(InvoiceType? invoiceType, VoucherType? voucherType, StockVoucherType? stockDocumentType)
        {
            if (invoiceType.HasValue)
                return IsOutgoingInvoiceCheck(invoiceType.Value);

            if (voucherType.HasValue)
                return IsOutgoingVoucherCheck(voucherType.Value);

            // A stock-in paid by check is a purchase: the check is one we issued.
            return stockDocumentType == StockVoucherType.In;
        }

        /// <summary>Reference type of the journal entry posted when an opening-balance check is entered.</summary>
        public const string OpeningReferenceType = "Check.Opening";

        /// <summary>
        /// Same question for a check row: an opening-balance check carries its own side,
        /// every other check takes it from its source document.
        /// </summary>
        public static bool IsIssued(
            CheckOpeningDirection? openingDirection,
            InvoiceType? invoiceType,
            VoucherType? voucherType,
            StockVoucherType? stockDocumentType)
            => openingDirection.HasValue
                ? openingDirection.Value == CheckOpeningDirection.Issued
                : IsIssued(invoiceType, voucherType, stockDocumentType);

        public const string ProcessedChecksLockedMessage =
            "The checks of this document cannot be changed because one of them is deposited, cleared, bounced or cancelled. "
            + "/ لا يمكن تغيير شيكات هذا المستند لأن أحدها مودع أو مصفّى أو راجع أو ملغى.";

        /// <summary>
        /// True when the document is saved with the same checks it already has
        /// (number, amount and due date), so the stored checks can be kept as they are.
        /// </summary>
        public static bool SameChecks(IEnumerable<Check> existing, IEnumerable<CheckWriteDto>? incoming)
        {
            static string Key(string? number, decimal amount, DateTime dueDate)
                => $"{(number ?? string.Empty).Trim().ToUpperInvariant()}|{Math.Round(amount, 3):0.000}|{dueDate:yyyyMMdd}";

            var existingKeys = existing.Select(x => Key(x.CheckNumber, x.Amount, x.DueDate)).OrderBy(x => x, StringComparer.Ordinal).ToList();
            var incomingKeys = (incoming ?? Enumerable.Empty<CheckWriteDto>())
                .Select(x => Key(x.CheckNumber, x.Amount, x.DueDate)).OrderBy(x => x, StringComparer.Ordinal).ToList();

            return existingKeys.SequenceEqual(incomingKeys, StringComparer.Ordinal);
        }

        public static bool IsOutgoingVoucherCheck(VoucherType voucherType) => voucherType == VoucherType.Payment;

        public static CheckRuleError Validate(bool isIssued, CheckStatus current, CheckStatus target)
        {
            if (current == target)
                return CheckRuleError.AlreadyInStatus;

            switch (target)
            {
                case CheckStatus.Deposited:
                    if (isIssued)
                        return CheckRuleError.IssuedCannotBeDeposited;
                    return current == CheckStatus.Pending
                        ? CheckRuleError.None
                        : CheckRuleError.OnlyPendingCanBeDeposited;

                case CheckStatus.Cleared:
                    if (isIssued)
                        return current == CheckStatus.Pending
                            ? CheckRuleError.None
                            : CheckRuleError.OnlyPendingIssuedCanBeCleared;
                    return current == CheckStatus.Deposited
                        ? CheckRuleError.None
                        : CheckRuleError.DepositBeforeClearing;

                case CheckStatus.Cancelled:
                    return current == CheckStatus.Pending
                        ? CheckRuleError.None
                        : CheckRuleError.OnlyPendingCanBeCancelled;

                case CheckStatus.Bounced:
                    if (isIssued)
                        return current == CheckStatus.Pending
                            ? CheckRuleError.None
                            : CheckRuleError.OnlyPendingIssuedCanBeBounced;
                    return current is CheckStatus.Pending or CheckStatus.Deposited or CheckStatus.Cleared
                        ? CheckRuleError.None
                        : CheckRuleError.CannotBounceFromCurrentStatus;

                default:
                    return CheckRuleError.UnsupportedTarget;
            }
        }

        /// <summary>
        /// Accounts posted by a valid transition, or null when it posts nothing.
        /// <paramref name="depositWasPostedToBank"/> is true for checks deposited before
        /// the under-collection account was used: their deposit already debited the bank.
        /// </summary>
        public static CheckPostingPlan? GetPostingPlan(
            bool isIssued,
            CheckStatus current,
            CheckStatus target,
            bool depositWasPostedToBank)
        {
            if (isIssued)
            {
                return target switch
                {
                    CheckStatus.Cleared => new CheckPostingPlan(CheckAccountRole.IssuedChecksPayable, CheckAccountRole.Bank),
                    CheckStatus.Bounced or CheckStatus.Cancelled => new CheckPostingPlan(CheckAccountRole.IssuedChecksPayable, CheckAccountRole.Counterparty),
                    _ => null
                };
            }

            switch (target)
            {
                case CheckStatus.Deposited:
                    return new CheckPostingPlan(CheckAccountRole.ChecksUnderCollection, CheckAccountRole.ChecksInHand);

                case CheckStatus.Cleared:
                    return depositWasPostedToBank
                        ? null
                        : new CheckPostingPlan(CheckAccountRole.Bank, CheckAccountRole.ChecksUnderCollection);

                case CheckStatus.Bounced:
                case CheckStatus.Cancelled:
                    var credit = current switch
                    {
                        CheckStatus.Cleared => CheckAccountRole.Bank,
                        CheckStatus.Deposited => depositWasPostedToBank
                            ? CheckAccountRole.Bank
                            : CheckAccountRole.ChecksUnderCollection,
                        _ => CheckAccountRole.ChecksInHand
                    };
                    return new CheckPostingPlan(CheckAccountRole.Counterparty, credit);

                default:
                    return null;
            }
        }
    }
}
