namespace RaccoonWarehouse.Domain.Reports.Invoices.Dtos;

public sealed class InvoiceCostRepairPreviewDto
{
    public int InvoiceId { get; set; }
    public string? InvoiceNumber { get; set; }
    public DateTime InvoiceDate { get; set; }
    public int InvoiceLineId { get; set; }
    public int ProductId { get; set; }
    public int ProductUnitId { get; set; }
    public string? ProductName { get; set; }
    public decimal Quantity { get; set; }
    public decimal CurrentUnitCost { get; set; }
    public decimal? SuggestedUnitCost { get; set; }
    public string Status { get; set; } = string.Empty;
    public List<int> StockLotIds { get; set; } = new();
}
