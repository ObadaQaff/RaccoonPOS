using RaccoonWarehouse.Domain.Base;
using RaccoonWarehouse.Domain.Users;

namespace RaccoonWarehouse.Domain.Delegates;

/// <summary>A customer may belong to several delegates (e.g. a salesman and a collector).</summary>
public sealed class DelegateCustomer : BaseEntity
{
    public int DelegateId { get; set; }
    public Delegate? Delegate { get; set; }
    public int CustomerId { get; set; }
    public User? Customer { get; set; }
    public string? Notes { get; set; }
    /// <summary>Route days bit mask: Sun=1 Mon=2 Tue=4 Wed=8 Thu=16 Fri=32 Sat=64.</summary>
    public int VisitDays { get; set; }
    public int VisitOrder { get; set; }
}
