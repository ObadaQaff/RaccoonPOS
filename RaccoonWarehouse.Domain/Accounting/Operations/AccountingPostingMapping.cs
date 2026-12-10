using RaccoonWarehouse.Domain.Accounting.Accounts;
using RaccoonWarehouse.Domain.Accounting.Periods;
using RaccoonWarehouse.Domain.Base;

namespace RaccoonWarehouse.Domain.Accounting.Operations;

public sealed class AccountingPostingMapping : BaseEntity
{
    public string OperationKey { get; set; } = string.Empty;
    public int? FiscalYearId { get; set; }
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    public FiscalYear? FiscalYear { get; set; }
}
