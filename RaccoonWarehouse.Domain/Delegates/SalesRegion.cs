using RaccoonWarehouse.Domain.Base;
using RaccoonWarehouse.Domain.EntityAndDtoStructure;

namespace RaccoonWarehouse.Domain.Delegates;

public sealed class SalesRegion : BaseEntity, ISoftDelete
{
    /// <summary>The zone this region belongs to (two levels only: zone → regions). Null = top level.</summary>
    public int? ParentId { get; set; }
    public string? Code { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsDeleted { get; set; }
}
