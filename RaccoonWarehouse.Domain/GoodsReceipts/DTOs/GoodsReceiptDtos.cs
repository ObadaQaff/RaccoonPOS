using RaccoonWarehouse.Domain.Enums;

namespace RaccoonWarehouse.Domain.GoodsReceipts.DTOs;

public class GoodsReceiptLineWriteDto
{
    public int PurchaseOrderLineId { get; set; }
    public int ProductId { get; set; }
    public int ProductUnitId { get; set; }
    public decimal QuantityShipped { get; set; }
    public decimal QuantityReceived { get; set; }
    public decimal QuantityAccepted { get; set; }
    public decimal QuantityRejected { get; set; }
    public decimal QuantityDamaged { get; set; }
    public decimal FreeQuantity { get; set; }
    public string? BatchNumber { get; set; }
    public DateTime? ExpiryDate { get; set; }
    public string? StorageLocation { get; set; }
    public string? RejectionReason { get; set; }
}

public class GoodsReceiptWriteDto
{
    public int Id { get; set; }
    public string ReceiptNumber { get; set; } = string.Empty;
    public int PurchaseOrderId { get; set; }
    public int? SupplierId { get; set; }
    public int? WarehouseId { get; set; }
    public int? BranchId { get; set; }
    public DateTime ReceiptDate { get; set; }
    public GoodsReceiptStatus Status { get; set; } = GoodsReceiptStatus.Draft;
    public string? Notes { get; set; }
    public ICollection<GoodsReceiptLineWriteDto> Lines { get; set; } = new List<GoodsReceiptLineWriteDto>();
}

public class GoodsReceiptReadDto : GoodsReceiptWriteDto
{
    public DateTime? ConfirmedDate { get; set; }
}

public class ReceivablePurchaseOrderDto
{
    public int Id { get; set; }
    public string OrderNumber { get; set; } = string.Empty;
    public int? SupplierId { get; set; }
    public string? SupplierName { get; set; }
    public DateTime? DocumentDate { get; set; }
    public PurchaseOrderReceiptProgress ReceiptProgress { get; set; }
    public string Display => string.IsNullOrWhiteSpace(SupplierName) ? OrderNumber : $"{OrderNumber} — {SupplierName}";
}

public class GoodsReceiptEntryLineDto
{
    public int PurchaseOrderLineId { get; set; }
    public int ProductId { get; set; }
    public int ProductUnitId { get; set; }
    public string? ProductName { get; set; }
    public string? Barcode { get; set; }
    public string? UnitName { get; set; }
    public decimal OrderedQuantity { get; set; }
    public decimal PreviouslyReceived { get; set; }
    public DateTime? ExpiryDate { get; set; }
    public decimal RemainingQuantity => Math.Max(0m, OrderedQuantity - PreviouslyReceived);
}

public class GoodsReceiptLineViewDto
{
    public string? ProductName { get; set; }
    public string? Barcode { get; set; }
    public string? UnitName { get; set; }
    public decimal QuantityReceived { get; set; }
    public decimal QuantityAccepted { get; set; }
    public decimal QuantityRejected { get; set; }
    public decimal QuantityDamaged { get; set; }
    public decimal FreeQuantity { get; set; }
    public string? BatchNumber { get; set; }
    public DateTime? ExpiryDate { get; set; }
    public string? RejectionReason { get; set; }
}

public class GoodsReceiptListDto
{
    public int Id { get; set; }
    public string ReceiptNumber { get; set; } = string.Empty;
    public int PurchaseOrderId { get; set; }
    public string? OrderNumber { get; set; }
    public string? SupplierName { get; set; }
    public string? ReceivedByName { get; set; }
    public DateTime ReceiptDate { get; set; }
    public GoodsReceiptStatus Status { get; set; }
    public string? Notes { get; set; }
    public int LineCount => Lines.Count;
    public List<GoodsReceiptLineViewDto> Lines { get; set; } = new();
}
