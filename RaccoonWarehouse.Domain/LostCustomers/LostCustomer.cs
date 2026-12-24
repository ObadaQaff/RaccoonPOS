using RaccoonWarehouse.Domain.Base;

namespace RaccoonWarehouse.Domain.LostCustomers;

public enum LostCustomerType { MissingProduct = 0, GeneralReason = 1 }
// 0-1 belong to a missing product; 2-6 are the general reasons a customer left.
public enum LostCustomerReason { OutOfStock = 0, ProductNotRegistered = 1, Other = 2, PriceTooHigh = 3, AlternativeRefused = 4, NoPrescription = 5, LongWait = 6 }
public enum LostCustomerStatus { New = 0, Ordered = 1, CustomerNotified = 2, Closed = 3 }

public sealed class LostCustomer : BaseEntity
{
    public LostCustomerType Type { get; set; }
    public LostCustomerReason Reason { get; set; }
    public int? ProductId { get; set; }
    public int? ProductUnitId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public decimal? Quantity { get; set; }
    public string? Message { get; set; }
    public string? Notes { get; set; }
    public int? CreatedBy { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
    // Follow-up: who to call back, what the lost sale was worth, and where the record stands.
    public string? CustomerName { get; set; }
    public string? CustomerPhone { get; set; }
    /// <summary>Sale price when the record was written; lost value = Quantity * UnitPrice.</summary>
    public decimal? UnitPrice { get; set; }
    public LostCustomerStatus Status { get; set; } = LostCustomerStatus.New;
    public int? PurchaseRequestId { get; set; }
    public DateTime? StatusUpdatedDate { get; set; }
    public string? StatusUpdatedByName { get; set; }
}
