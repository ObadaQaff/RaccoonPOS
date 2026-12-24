using RaccoonWarehouse.Core.EntityAndDtoStructure;
using RaccoonWarehouse.Domain.Products;
using RaccoonWarehouse.Domain.Products.DTOs;
using RaccoonWarehouse.Domain.Units;
using RaccoonWarehouse.Domain.Units.DTOs;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RaccoonWarehouse.Domain.ProductUnits.DTOs
{
    public class ProductUnitWriteDto : IBaseDto
    {
        public int Id { get; set; }
        public string? AlternateBarcode { get; set; }
        public List<string> AlternateBarcodes { get; set; } = new();
        public decimal SalePrice { get; set; }
        public decimal UnTaxedPrice { get; set; }
        public decimal PurchasePrice { get; set; }
        public decimal AverageCostIncludingTax { get; set; }
        public decimal AverageCostWithoutTax { get; set; }
        public decimal LastCostIncludingTax { get; set; }
        public decimal LastCostWithoutTax { get; set; }
        public decimal CostWithoutTax { get; set; }
        public decimal QuantityPerUnit { get; set; }
        public bool AllowFractionalSale { get; set; }
        public decimal FractionalPartsPerUnit { get; set; }
        public string? FractionalPartName { get; set; }
        public decimal? FractionalSalePrice { get; set; }
        public decimal? FractionalSaleCost { get; set; }
        public ProductWriteDto? Product { get; set; }
        public int ProductId { get; set; }
        public UnitWriteDto? Unit { get; set; }
        public int UnitId { get; set; }
        public bool IsBaseUnit { get; set; }
        public bool IsDefaultSaleUnit { get; set; }
        public bool IsDefaultPurchaseUnit { get; set; }
        public bool IsMain
        {
            get => IsBaseUnit;
            set => IsBaseUnit = value;
        }

        public string DisplayName => Unit?.Name ?? UnitId.ToString();
        public DateTime CreatedDate { get; set; }
        public DateTime UpdatedDate { get; set; }
    }
}
