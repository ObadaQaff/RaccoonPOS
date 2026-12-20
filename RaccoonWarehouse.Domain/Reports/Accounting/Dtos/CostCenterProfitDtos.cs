namespace RaccoonWarehouse.Domain.Reports.Accounting.Dtos
{
    /// <summary>Profit and loss per cost center for a period (revenue and expense accounts only).</summary>
    public sealed class CostCenterProfitReportDto
    {
        public List<CostCenterProfitRowDto> Rows { get; set; } = new();
        public List<CostCenterAccountRowDto> Accounts { get; set; } = new();
        public decimal TotalRevenue { get; set; }
        public decimal TotalExpenses { get; set; }
        public decimal TotalNet => TotalRevenue - TotalExpenses;
        public decimal UnassignedRevenue { get; set; }
        public decimal UnassignedExpenses { get; set; }
    }

    public sealed class CostCenterProfitRowDto
    {
        /// <summary>Null = lines without a cost center ("غير موزع").</summary>
        public int? CostCenterId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public int Level { get; set; }
        public bool IsActive { get; set; } = true;
        /// <summary>Totals include all sub-centers.</summary>
        public decimal Revenue { get; set; }
        public decimal Expenses { get; set; }
        public decimal Net => Revenue - Expenses;
        public decimal? MarginPercent => Revenue == 0m ? null : Math.Round(Net / Revenue * 100m, 2);
        /// <summary>This center and its sub-centers (used to filter the accounts grid).</summary>
        public HashSet<int> ScopeIds { get; set; } = new();
    }

    public sealed class CostCenterAccountRowDto
    {
        public int? CostCenterId { get; set; }
        public string CostCenterName { get; set; } = string.Empty;
        public string AccountCode { get; set; } = string.Empty;
        public string AccountName { get; set; } = string.Empty;
        public string TypeLabel { get; set; } = string.Empty;   // إيراد / مصروف
        /// <summary>Revenue: credit − debit. Expense: debit − credit.</summary>
        public decimal Amount { get; set; }
    }
}
