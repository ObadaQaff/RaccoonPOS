using RaccoonWarehouse.Core.EntityAndDtoStructure;
using RaccoonWarehouse.Domain.Products.DTOs;
using RaccoonWarehouse.Domain.ProductUnits.DTOs;
using RaccoonWarehouse.Domain.StockDocuments.DTOs;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

public class StockItemWriteDto : IBaseDto
{
    public int Id { get; set; }

    public int StockDocumentId { get; set; }
    public StockDocumentWriteDto? StockDocument { get; set; }

    public int StockId
    {
        get => StockDocumentId;
        set => StockDocumentId = value;
    }

    public StockDocumentWriteDto? Stock
    {
        get => StockDocument;
        set => StockDocument = value;
    }

    public int ProductId { get; set; }
    public ProductWriteDto? Product { get; set; }

    public int ProductUnitId { get; set; }
    public ProductUnitWriteDto? ProductUnit { get; set; }
    public decimal Quantity { get; set; }
    public decimal QuantityPerUnitSnapshot { get; set; } = 1m;
    public decimal BaseQuantity { get; set; }
    public decimal PurchasePrice { get; set; }
    public decimal SalePrice { get; set; }
    public decimal LineDiscountAmount { get; set; }

    // UI-only text of the discount cell, never saved: LineDiscountAmount stays the stored value.
    // Text ending with '%' is kept ("10%") so the amount can follow the quantity and price;
    // otherwise the cell shows the amount.
    private string? _lineDiscountInput;
    public string? LineDiscountInput
    {
        get => _lineDiscountInput ?? LineDiscountAmount.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
        set => _lineDiscountInput = value?.Trim().EndsWith("%", StringComparison.Ordinal) == true ? value.Trim() : null;
    }

    public decimal FreeQuantity { get; set; }
    public decimal LineTotal => Math.Max(0m, Quantity * PurchasePrice - LineDiscountAmount);
    public DateTime? ExpiryDate { get; set; }
    public ObservableCollection<ProductUnitWriteDto> Units { get; set; } = new();
    public string? ProductSearchText { get; set; } = string.Empty;
    public string ProductName { get; set; }
    public string UnitName { get; set; }

    public virtual DateTime CreatedDate { get; set; }
    public DateTime UpdatedDate { get; set; }
}
