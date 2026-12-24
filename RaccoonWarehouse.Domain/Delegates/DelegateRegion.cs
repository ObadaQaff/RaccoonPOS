using RaccoonWarehouse.Domain.Base;

namespace RaccoonWarehouse.Domain.Delegates;

/// <summary>
/// A delegate works on several regions and a region is worked by several delegates.
/// Linking a delegate to a zone (a region that has child regions) covers all its regions.
/// </summary>
public sealed class DelegateRegion : BaseEntity
{
    public int DelegateId { get; set; }
    public Delegate? Delegate { get; set; }
    public int RegionId { get; set; }
    public SalesRegion? Region { get; set; }
}
