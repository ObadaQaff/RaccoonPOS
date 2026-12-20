using RaccoonWarehouse.Domain.Base;
using RaccoonWarehouse.Domain.EntityAndDtoStructure;

namespace RaccoonWarehouse.Domain.Delegates;

/// <summary>Template: applying it copies its values to the delegate (no live link).</summary>
public sealed class DelegateProfile : BaseEntity, ISoftDelete, IDelegateCapabilities
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool CanPreSell { get; set; }
    public bool CanVanSell { get; set; }
    public bool CanDeliver { get; set; }
    public bool CanCollect { get; set; }
    public bool CanReturn { get; set; }
    public bool CanAddCustomers { get; set; }
    public decimal? MaxDiscountPercent { get; set; }
    public decimal? CashCustodyLimit { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsDeleted { get; set; }
}
