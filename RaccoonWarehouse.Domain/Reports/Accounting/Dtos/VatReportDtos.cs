namespace RaccoonWarehouse.Domain.Reports.Accounting.Dtos
{
    /// <summary>Sales tax (GST/VAT) report for a period, built from the ledger of the mapped tax accounts.</summary>
    public sealed class VatReportDto
    {
        public string OutputAccountName { get; set; } = string.Empty;
        public string InputAccountName { get; set; } = string.Empty;

        // Balances (output: credit − debit = owed to the tax department; input: debit − credit = recoverable).
        public decimal OpeningOutput { get; set; }
        public decimal OpeningInput { get; set; }
        public decimal ClosingOutput { get; set; }
        public decimal ClosingInput { get; set; }

        // Period movements from invoices (sales, returns, exchanges, purchases, purchase returns).
        public decimal OutputFromInvoices { get; set; }
        public decimal InputFromInvoices { get; set; }
        public decimal NetPayable => OutputFromInvoices - InputFromInvoices;

        // Period movements from any other entry (manual, opening balances, settlement/payment to the tax department).
        public decimal OutputOther { get; set; }
        public decimal InputOther { get; set; }

        public List<VatRateRowDto> SalesByRate { get; set; } = new();
        public List<VatRateRowDto> PurchasesByRate { get; set; } = new();

        /// <summary>Ledger tax from invoices minus the tax summed from invoice lines (should be 0).</summary>
        public decimal SalesDifference { get; set; }
        public decimal PurchasesDifference { get; set; }

        public List<VatLedgerLineDto> Lines { get; set; } = new();
    }

    public sealed class VatRateRowDto
    {
        public decimal SortKey { get; set; }
        public string RateLabel { get; set; } = string.Empty;
        public decimal Taxable { get; set; }
        public decimal Tax { get; set; }
        public decimal ReturnTaxable { get; set; }
        public decimal ReturnTax { get; set; }
        public decimal NetTaxable => Taxable - ReturnTaxable;
        public decimal NetTax => Tax - ReturnTax;
    }

    public sealed class VatLedgerLineDto
    {
        public int EntryId { get; set; }
        public DateTime EntryDate { get; set; }
        public string EntryNumber { get; set; } = string.Empty;
        public string Side { get; set; } = string.Empty;          // مخرجات / مدخلات
        public string Source { get; set; } = string.Empty;        // فاتورة / قيد آخر
        public string? ReferenceNumber { get; set; }
        public string? Description { get; set; }
        public decimal Debit { get; set; }
        public decimal Credit { get; set; }
    }
}
