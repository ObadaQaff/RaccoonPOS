using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Checks;
using RaccoonWarehouse.Domain.Checks.DTOs;
using RaccoonWarehouse.Domain.Enums;

namespace RaccoonWarehouse.Application.Service.Checks
{
    /// <summary>
    /// One rule for every place that adds a check or changes its number or bank:
    /// the same check number is not accepted twice for the same bank and the same
    /// side (issued / received). Cancelled checks do not count. Checks already in the
    /// database are left as they are: only a new or changed check is looked at.
    /// </summary>
    public static class CheckDuplicateRule
    {
        private const string NoBank = "-";

        /// <summary>
        /// Bank part of the rule. For the "number only" variant this expression
        /// becomes <c>true</c>; nothing else changes.
        /// </summary>
        private static bool SameBank(string bankA, string bankB)
            => string.Equals(bankA, bankB, StringComparison.OrdinalIgnoreCase);

        public static string NormalizeNumber(string? checkNumber)
            => (checkNumber ?? string.Empty).Trim();

        /// <summary>An empty bank is stored as "-", and "-" is compared like any other bank.</summary>
        public static string NormalizeBank(string? bankName)
            => string.IsNullOrWhiteSpace(bankName) ? NoBank : bankName.Trim();

        /// <summary>True when both pairs are the same check for this rule.</summary>
        public static bool SameCheck(string? numberA, string? bankA, string? numberB, string? bankB)
            => string.Equals(NormalizeNumber(numberA), NormalizeNumber(numberB), StringComparison.OrdinalIgnoreCase)
                && SameBank(NormalizeBank(bankA), NormalizeBank(bankB));

        /// <summary>
        /// Checks a document (invoice, voucher, stock document) is about to add.
        /// Returns the message for the user, or null when nothing is duplicated.
        /// <paramref name="isIssued"/> comes from <see cref="CheckWorkflow"/>.IsIssued with the type
        /// of the document being saved. When an existing document is saved again pass its id:
        /// its own checks are deleted and added again, so they are not duplicates.
        /// One query, and only when at least one check has a number.
        /// </summary>
        public static Task<string?> ValidateNewAsync(
            ApplicationDbContext context,
            IEnumerable<CheckWriteDto>? checks,
            bool isIssued,
            int? invoiceId = null,
            int? voucherId = null,
            int? stockDocumentId = null)
        {
            var incoming = (checks ?? Enumerable.Empty<CheckWriteDto>())
                .Where(x => x != null)
                .Select(x => (Number: NormalizeNumber(x.CheckNumber), Bank: NormalizeBank(x.BankName)))
                .ToList();

            return ValidateNewCoreAsync(context, incoming, isIssued, invoiceId, voucherId, stockDocumentId);
        }

        /// <summary>Same rule for one new check that has no document (opening check).</summary>
        public static Task<string?> ValidateNewAsync(
            ApplicationDbContext context,
            string? checkNumber,
            string? bankName,
            bool isIssued)
            => ValidateNewCoreAsync(
                context,
                new List<(string Number, string Bank)> { (NormalizeNumber(checkNumber), NormalizeBank(bankName)) },
                isIssued,
                null,
                null,
                null);

        /// <summary>
        /// The number or bank of a saved check is being changed (check edit window).
        /// The side is read from the saved check and its source document in the same query.
        /// Call it only when <see cref="SameCheck"/> says the number or bank really changed.
        /// </summary>
        public static async Task<string?> ValidateEditAsync(
            ApplicationDbContext context,
            int checkId,
            string? newCheckNumber,
            string? newBankName)
        {
            var number = NormalizeNumber(newCheckNumber);
            if (number.Length == 0)
                return null;

            var rows = await LoadAsync(context, new List<string> { number }, checkId);
            var edited = rows.FirstOrDefault(row => row.Id == checkId);
            if (edited == null)
                return null;

            var existing = rows
                .Where(row => row.Id != checkId
                    && row.Status != CheckStatus.Cancelled
                    && row.IsIssued == edited.IsIssued
                    && SameCheck(row.CheckNumber, row.BankName, number, newBankName))
                .OrderBy(row => row.Id)
                .FirstOrDefault();

            return existing == null ? null : UsedMessage(existing);
        }

        private static async Task<string?> ValidateNewCoreAsync(
            ApplicationDbContext context,
            List<(string Number, string Bank)> checks,
            bool isIssued,
            int? invoiceId,
            int? voucherId,
            int? stockDocumentId)
        {
            // A check without a number is the caller's own validation, not this rule.
            var incoming = checks.Where(x => x.Number.Length > 0).ToList();
            if (incoming.Count == 0)
                return null;

            for (var first = 0; first < incoming.Count; first++)
            {
                for (var second = first + 1; second < incoming.Count; second++)
                {
                    if (SameCheck(incoming[first].Number, incoming[first].Bank, incoming[second].Number, incoming[second].Bank))
                        return RepeatedMessage(incoming[first].Number);
                }
            }

            var numbers = incoming.Select(x => x.Number).Distinct().ToList();
            var rows = await LoadAsync(context, numbers, null);

            foreach (var check in incoming)
            {
                var same = rows
                    .Where(row => row.Status != CheckStatus.Cancelled
                        && row.IsIssued == isIssued
                        && SameCheck(row.CheckNumber, row.BankName, check.Number, check.Bank))
                    .OrderBy(row => row.Id)
                    .ToList();

                // Already on this document: saving deletes it and adds it again, it is not new.
                if (same.Any(row => IsOnDocument(row, invoiceId, voucherId, stockDocumentId)))
                    continue;

                if (same.Count > 0)
                    return UsedMessage(same[0]);
            }

            return null;
        }

        private static bool IsOnDocument(ExistingCheck row, int? invoiceId, int? voucherId, int? stockDocumentId)
            => (invoiceId.HasValue && row.InvoiceId == invoiceId)
                || (voucherId.HasValue && row.VoucherId == voucherId)
                || (stockDocumentId.HasValue && row.StockDocumentId == stockDocumentId);

        /// <summary>
        /// One round trip: the checks that carry one of the numbers (the database compares
        /// without case), plus the edited check itself. Bank, side and exclusions are compared in memory.
        /// </summary>
        private static Task<List<ExistingCheck>> LoadAsync(ApplicationDbContext context, List<string> numbers, int? editedCheckId)
        {
            var query = context.Set<Check>().AsNoTracking();
            if (editedCheckId.HasValue)
            {
                var id = editedCheckId.Value;
                query = query.Where(x => numbers.Contains(x.CheckNumber) || x.Id == id);
            }
            else
            {
                query = query.Where(x => numbers.Contains(x.CheckNumber));
            }

            return query
                .Select(x => new ExistingCheck
                {
                    Id = x.Id,
                    CheckNumber = x.CheckNumber,
                    BankName = x.BankName,
                    Status = x.Status,
                    InvoiceId = x.InvoiceId,
                    VoucherId = x.VoucherId,
                    StockDocumentId = x.StockDocumentId,
                    OpeningDirection = x.OpeningDirection,
                    InvoiceType = x.Invoice == null ? (InvoiceType?)null : x.Invoice.InvoiceType,
                    InvoiceNumber = x.Invoice == null ? null : x.Invoice.InvoiceNumber,
                    VoucherType = x.Voucher == null ? (VoucherType?)null : x.Voucher.VoucherType,
                    VoucherNumber = x.Voucher == null ? null : x.Voucher.VoucherNumber,
                    StockDocumentType = x.StockDocument == null ? (StockVoucherType?)null : x.StockDocument.Type,
                    StockDocumentNumber = x.StockDocument == null ? null : x.StockDocument.DocumentNumber
                })
                .ToListAsync();
        }

        private static string RepeatedMessage(string number)
            => $"رقم الشيك {number} مكرر داخل نفس المستند. / Check number {number} is repeated in this document.";

        private static string UsedMessage(ExistingCheck existing)
        {
            var number = NormalizeNumber(existing.CheckNumber);
            var bank = NormalizeBank(existing.BankName);
            var (sourceAr, sourceEn) = DescribeSource(existing);
            var sideAr = existing.IsIssued ? "صادر" : "وارد";
            var sideEn = existing.IsIssued ? "issued" : "received";

            return $"رقم الشيك {number} مستخدم من قبل: شيك {sideAr}، البنك: {bank}، {sourceAr}. "
                + $"/ Check number {number} is already used: {sideEn} check, bank: {bank}, {sourceEn}.";
        }

        private static (string Ar, string En) DescribeSource(ExistingCheck check)
        {
            if (check.OpeningDirection.HasValue)
                return ("شيك أول المدة", "opening check");

            if (check.InvoiceId.HasValue)
            {
                var reference = Reference(check.InvoiceNumber, check.InvoiceId.Value);
                return check.InvoiceType switch
                {
                    InvoiceType.Sale => ($"فاتورة بيع رقم {reference}", $"sales invoice no. {reference}"),
                    InvoiceType.Return => ($"مرتجع بيع رقم {reference}", $"sales return no. {reference}"),
                    InvoiceType.Purchase => ($"فاتورة شراء رقم {reference}", $"purchase invoice no. {reference}"),
                    InvoiceType.PurchaseReturn => ($"مرتجع شراء رقم {reference}", $"purchase return no. {reference}"),
                    _ => ($"فاتورة رقم {reference}", $"invoice no. {reference}")
                };
            }

            if (check.VoucherId.HasValue)
            {
                var reference = Reference(check.VoucherNumber, check.VoucherId.Value);
                return check.VoucherType switch
                {
                    VoucherType.Receipt => ($"سند قبض رقم {reference}", $"receipt voucher no. {reference}"),
                    VoucherType.Payment => ($"سند صرف رقم {reference}", $"payment voucher no. {reference}"),
                    _ => ($"سند رقم {reference}", $"voucher no. {reference}")
                };
            }

            if (check.StockDocumentId.HasValue)
            {
                var reference = Reference(check.StockDocumentNumber, check.StockDocumentId.Value);
                return check.StockDocumentType == StockVoucherType.Out
                    ? ($"سند إخراج رقم {reference}", $"stock-out document no. {reference}")
                    : ($"سند إدخال رقم {reference}", $"stock-in document no. {reference}");
            }

            return ("شيك بدون مصدر", "check without a source document");
        }

        /// <summary>The number the user sees; the row id only when the document has no number.</summary>
        private static string Reference(string? number, int id)
            => string.IsNullOrWhiteSpace(number) ? $"(Id {id})" : number.Trim();

        /// <summary>A saved check with only what the rule and its message need.</summary>
        private sealed class ExistingCheck
        {
            public int Id { get; set; }
            public string? CheckNumber { get; set; }
            public string? BankName { get; set; }
            public CheckStatus Status { get; set; }
            public int? InvoiceId { get; set; }
            public int? VoucherId { get; set; }
            public int? StockDocumentId { get; set; }
            public CheckOpeningDirection? OpeningDirection { get; set; }
            public InvoiceType? InvoiceType { get; set; }
            public string? InvoiceNumber { get; set; }
            public VoucherType? VoucherType { get; set; }
            public string? VoucherNumber { get; set; }
            public StockVoucherType? StockDocumentType { get; set; }
            public string? StockDocumentNumber { get; set; }

            /// <summary>Same reading as the rest of the system.</summary>
            public bool IsIssued
                => CheckWorkflow.IsIssued(OpeningDirection, InvoiceType, VoucherType, StockDocumentType);
        }
    }
}
