using RaccoonWarehouse.Domain.Base;
using RaccoonWarehouse.Domain.Users;

namespace RaccoonWarehouse.Domain.Delegates;

// Field documents are written by the phone portal (status Submitted) and processed only in POS,
// which alone creates invoices, vouchers, stock movements and journal entries.

public enum DelegateOrderMode { PreSale = 1, VanSale = 2 }

public enum DelegateOrderStatus
{
    Submitted = 1,
    Approved = 2,
    Invoiced = 3,
    Delivered = 4,
    DeliveryFailed = 5,
    Rejected = 6,
    Cancelled = 7
}

public enum DelegateCollectionMethod { Cash = 1, Check = 2 }
public enum DelegateCollectionStatus { Submitted = 1, Posted = 2, Rejected = 3 }
public enum DelegateSettlementStatus { Submitted = 1, Closed = 2 }
public enum DelegateVisitOutcome { Order = 1, Collection = 2, NoOrder = 3, Closed = 4, Other = 5 }
public enum DelegateReturnStatus { Submitted = 1, Approved = 2, Rejected = 3 }
public enum DelegateVanMovementType { Load = 1, Sale = 2, Unload = 3, Return = 4, Adjustment = 5, SaleReversal = 6 }
public enum DelegateCommissionBasis { NetSales = 1, Collections = 2 }

public sealed class DelegateOrder : BaseEntity
{
    public Guid EventId { get; set; }
    public int DelegateId { get; set; }
    public Delegate? Delegate { get; set; }
    public int CustomerId { get; set; }
    public User? Customer { get; set; }
    public DelegateOrderMode Mode { get; set; }
    public DelegateOrderStatus Status { get; set; }
    public bool IsCash { get; set; }
    public decimal DiscountPercent { get; set; }
    public decimal EstimatedTotal { get; set; }
    public string? Notes { get; set; }
    public DateTime? RequestedDate { get; set; }
    public int? AssignedDistributorId { get; set; }
    public Delegate? AssignedDistributor { get; set; }
    public int? InvoiceId { get; set; }
    public string? DecisionNote { get; set; }
    public int? DecidedByUserId { get; set; }
    public DateTime? DecidedAt { get; set; }
    public DateTime? DeliveredAt { get; set; }
    public string? DeliveryNote { get; set; }
    public decimal? Latitude { get; set; }
    public decimal? Longitude { get; set; }
    public ICollection<DelegateOrderLine> Lines { get; set; } = new List<DelegateOrderLine>();
}

public sealed class DelegateOrderLine : BaseEntity
{
    public int OrderId { get; set; }
    public DelegateOrder? Order { get; set; }
    public int ProductId { get; set; }
    public int ProductUnitId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
}

public sealed class DelegateCollection : BaseEntity
{
    public Guid EventId { get; set; }
    public int DelegateId { get; set; }
    public Delegate? Delegate { get; set; }
    public int CustomerId { get; set; }
    public User? Customer { get; set; }
    public decimal Amount { get; set; }
    public DelegateCollectionMethod Method { get; set; }
    public string? CheckNumber { get; set; }
    public string? CheckBank { get; set; }
    public DateTime? CheckDueDate { get; set; }
    public int? OrderId { get; set; }
    public string? Notes { get; set; }
    public DelegateCollectionStatus Status { get; set; }
    public int? VoucherId { get; set; }
    public int? SettlementId { get; set; }
    public string? DecisionNote { get; set; }
    public int? DecidedByUserId { get; set; }
    public DateTime? DecidedAt { get; set; }
    public decimal? Latitude { get; set; }
    public decimal? Longitude { get; set; }
}

public sealed class DelegateSettlement : BaseEntity
{
    public int DelegateId { get; set; }
    public Delegate? Delegate { get; set; }
    public DateTime SettlementDate { get; set; }
    public DelegateSettlementStatus Status { get; set; }
    public decimal ExpectedCash { get; set; }
    public decimal ExpectedChecks { get; set; }
    public decimal? CountedCash { get; set; }
    public decimal? Difference { get; set; }
    public string? RepNote { get; set; }
    public string? OfficeNote { get; set; }
    public int? ClosedByUserId { get; set; }
    public DateTime? ClosedAt { get; set; }
}

public sealed class DelegateVisit : BaseEntity
{
    public Guid EventId { get; set; }
    public int DelegateId { get; set; }
    public Delegate? Delegate { get; set; }
    public int CustomerId { get; set; }
    public User? Customer { get; set; }
    public DateTime VisitedAt { get; set; }
    public DelegateVisitOutcome Outcome { get; set; }
    public string? Notes { get; set; }
    public decimal? Latitude { get; set; }
    public decimal? Longitude { get; set; }
}

public sealed class DelegateReturn : BaseEntity
{
    public Guid EventId { get; set; }
    public int DelegateId { get; set; }
    public Delegate? Delegate { get; set; }
    public int CustomerId { get; set; }
    public User? Customer { get; set; }
    public string Reason { get; set; } = string.Empty;
    public bool ToVan { get; set; }
    public DelegateReturnStatus Status { get; set; }
    public int? ReturnInvoiceId { get; set; }
    public string? DecisionNote { get; set; }
    public int? DecidedByUserId { get; set; }
    public DateTime? DecidedAt { get; set; }
    public ICollection<DelegateReturnLine> Lines { get; set; } = new List<DelegateReturnLine>();
}

public sealed class DelegateReturnLine : BaseEntity
{
    public int ReturnId { get; set; }
    public DelegateReturn? Return { get; set; }
    public int ProductId { get; set; }
    public int ProductUnitId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
}

/// <summary>Van custody ledger in base units. The van balance is the sum per van and product unit.</summary>
public sealed class DelegateVanMovement : BaseEntity
{
    public int VanWarehouseId { get; set; }
    public int? DelegateId { get; set; }
    public int ProductId { get; set; }
    public int ProductUnitId { get; set; }
    public decimal BaseQuantity { get; set; }
    public DelegateVanMovementType MovementType { get; set; }
    public int? ReferenceId { get; set; }
    public string? Notes { get; set; }
    public int? CreatedByUserId { get; set; }
}

public sealed class DelegateCommissionPlan : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
    public ICollection<DelegateCommissionRule> Rules { get; set; } = new List<DelegateCommissionRule>();
}

public sealed class DelegateCommissionRule : BaseEntity
{
    public int PlanId { get; set; }
    public DelegateCommissionPlan? Plan { get; set; }
    public DelegateCommissionBasis Basis { get; set; }
    public decimal RatePercent { get; set; }
    /// <summary>The rule applies only when the period basis total reaches this amount.</summary>
    public decimal MinAmount { get; set; }
}

public sealed class DelegateTarget : BaseEntity
{
    public int DelegateId { get; set; }
    public Delegate? Delegate { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public decimal SalesTarget { get; set; }
    public decimal CollectionTarget { get; set; }
    public int VisitTarget { get; set; }
}
