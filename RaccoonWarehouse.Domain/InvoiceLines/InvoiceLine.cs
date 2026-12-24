using RaccoonWarehouse.Domain.Base;
using RaccoonWarehouse.Domain.Invoices;
using RaccoonWarehouse.Domain.Invoices.DTOs;
using RaccoonWarehouse.Domain.Products;
using RaccoonWarehouse.Domain.Products.DTOs;
using RaccoonWarehouse.Domain.ProductUnits;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RaccoonWarehouse.Domain.InvoiceLines
{
    public class InvoiceLine : BaseEntity
    {
        public int InvoiceId { get; set; }
        public Invoice? Invoice { get; set; }
        public string? OriginalInvoiceId { get; set; }


        public int ProductId { get; set; }
        public Product? Product { get; set; }
        public int ProductUnitId { get; set; }
        public ProductUnit? ProductUnit { get; set; }
        public decimal Quantity { get; set; }
        public decimal LineDiscountAmount { get; set; }
        public decimal FreeQuantity { get; set; }
        public string? BonusRatio { get; set; }
        // Normalized bonus percentage. 110% means an additional 0.10 unit on the line.
        public decimal? BonusPercentage { get; set; }
        // Null identifies old/ordinary lines; this snapshot excludes recoverable input VAT.
        public decimal? PurchaseAcquisitionCost { get; set; }
        // Original purchase line for an explicit paid/free purchase return.
        public int? SourcePurchaseLineId { get; set; }

        public decimal QuantityPerUnitSnapshot { get; set; } = 1m;
        public decimal BaseQuantity { get; set; }
        // POS retail sale: piece settings at the time of sale. Null = line without pieces or older line.
        public decimal? RetailPartsPerUnitSnapshot { get; set; }
        public decimal? RetailPiecePriceSnapshot { get; set; }
        public decimal? RetailPieceCostSnapshot { get; set; }
        public decimal UnitPrice { get; set; }

        public decimal LineTotal => Math.Max(0m, Quantity * UnitPrice - LineDiscountAmount);
        public DateTime ExpiryDate { get; set; }   // ✅ تمت إضافته
        public decimal UnitCost { get; set; }          // PurchasePrice at time of invoice
        public decimal CostTotal => Quantity * UnitCost; // optional computed
        public bool TaxExempt { get; set; }
        public decimal TaxRate { get; set; }           // snapshot from product وقت البيع
        public decimal TaxAmount { get; set; }         // الضريبة لهذا السطر
        public decimal LineSubTotal { get; set; }      // Quantity * UnitPrice قبل الضريبة
        public decimal Profit { get; set; }        // (LineSubTotal - Tax? عادة لا) - CostTotal
        public decimal ProfitBeforeTax { get; set; } // (LineSubTotal) - CostTotal

    }
}
