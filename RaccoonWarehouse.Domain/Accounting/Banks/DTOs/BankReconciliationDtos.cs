namespace RaccoonWarehouse.Domain.Accounting.Banks.DTOs
{
    public sealed class LookupItemDto
    {
        public int Id { get; set; }
        public string Label { get; set; } = string.Empty;
    }

    public sealed class BankAccountDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string BankName { get; set; } = string.Empty;
        public string AccountNumber { get; set; } = string.Empty;
        public int GlAccountId { get; set; }
        public string GlAccountLabel { get; set; } = string.Empty;
        public int CurrencyId { get; set; }
        public string CurrencyCode { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
        /// <summary>Book lines before this date are treated as already cleared (not listed as outstanding).</summary>
        public DateTime? ReconciliationStartDate { get; set; }
        public string Label => $"{Name} - {BankName} ({AccountNumber})";
    }

    public sealed class BankStatementDto
    {
        public int Id { get; set; }
        public DateTime StatementDate { get; set; }
        public decimal OpeningBalance { get; set; }
        public decimal ClosingBalance { get; set; }
        public int LineCount { get; set; }
        public int MatchedCount { get; set; }
        public string Label => $"{StatementDate:dd/MM/yyyy}  —  رصيد {ClosingBalance:N3}  ({MatchedCount}/{LineCount} مطابق)";
    }

    public sealed class StatementLineRowDto
    {
        public int Id { get; set; }
        public DateTime TransactionDate { get; set; }
        public string Description { get; set; } = string.Empty;
        public string? Reference { get; set; }
        /// <summary>Deposit (+) / withdrawal (−), bank side.</summary>
        public decimal Amount { get; set; }
        public bool IsMatched { get; set; }
        public string Status { get; set; } = string.Empty;
        public string? MatchedEntryNumber { get; set; }
    }

    public sealed class BookLineRowDto
    {
        public int JournalEntryLineId { get; set; }
        public DateTime EntryDate { get; set; }
        public string EntryNumber { get; set; } = string.Empty;
        public string? Description { get; set; }
        public decimal Debit { get; set; }
        public decimal Credit { get; set; }
        /// <summary>Debit − credit: + deposit in transit, − outstanding payment.</summary>
        public decimal Amount => Debit - Credit;
    }

    public sealed class BankReconciliationReportDto
    {
        public string BankLabel { get; set; } = string.Empty;
        public DateTime StatementDate { get; set; }
        public decimal OpeningBalance { get; set; }
        public decimal ClosingBalance { get; set; }
        public decimal StatementLinesTotal { get; set; }
        /// <summary>Opening + lines − closing (should be 0: the statement was typed/imported completely).</summary>
        public decimal StatementCheckDifference => OpeningBalance + StatementLinesTotal - ClosingBalance;

        public decimal BookBalance { get; set; }
        public decimal DepositsInTransit { get; set; }
        public decimal OutstandingPayments { get; set; }
        public decimal UnbookedBankLines { get; set; }
        public decimal AdjustedBankBalance => ClosingBalance + DepositsInTransit - OutstandingPayments;
        public decimal AdjustedBookBalance => BookBalance + UnbookedBankLines;
        public decimal Difference => AdjustedBankBalance - AdjustedBookBalance;

        public List<StatementLineRowDto> StatementLines { get; set; } = new();
        public List<BookLineRowDto> OutstandingBookLines { get; set; } = new();
    }
}
