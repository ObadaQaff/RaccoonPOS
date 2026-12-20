namespace RaccoonWarehouse.ImportTool;

internal sealed class PurchaseWorkbook
{
    public List<PurchaseInvoiceRow> Invoices { get; } = new();
    public List<PurchaseLineRow> Lines { get; } = new();
}

internal sealed record PurchaseInvoiceRow(
    int RowNumber,
    string InvoiceNumber,
    DateTime? DocumentDate,
    string Supplier,
    string Warehouse,
    string PaymentType,
    bool CostPriceIncludesTax);

internal sealed record PurchaseLineRow(
    int RowNumber,
    string InvoiceNumber,
    string Barcode,
    string Unit,
    decimal Quantity,
    decimal FreeQuantity,
    decimal PurchasePrice,
    decimal SalePrice,
    decimal TaxRate,
    DateTime? ExpiryDate,
    decimal DiscountAmount)
{
    public IReadOnlyList<string> Barcodes { get; init; } = Array.Empty<string>();
    public string ProductName { get; init; } = string.Empty;
    public string ProductCode { get; init; } = string.Empty;
}

internal static class PurchaseWorkbookExtensions
{
    public static PurchaseWorkbook TakeInvoices(this PurchaseWorkbook source, int limit)
    {
        if (limit <= 0)
            throw new ArgumentOutOfRangeException(nameof(limit), "Invoice limit must be greater than zero.");

        var invoiceNumbers = source.Invoices
            .Take(limit)
            .Select(x => x.InvoiceNumber)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = new PurchaseWorkbook();
        result.Invoices.AddRange(source.Invoices.Where(x => invoiceNumbers.Contains(x.InvoiceNumber)));
        result.Lines.AddRange(source.Lines.Where(x => invoiceNumbers.Contains(x.InvoiceNumber)));
        return result;
    }
}

internal enum ValidationSeverity
{
    Error,
    Warning,
    Info
}

internal sealed record ValidationIssue(
    ValidationSeverity Severity,
    string Scope,
    int RowNumber,
    string InvoiceNumber,
    string Field,
    string Message,
    string? Value = null);

internal sealed class ValidationReport
{
    public DateTime GeneratedAt { get; init; } = DateTime.Now;
    public PurchaseImportStage Stage { get; init; } = PurchaseImportStage.All;
    public int InvoiceCount { get; init; }
    public int LineCount { get; init; }
    public IReadOnlyList<ValidationIssue> Issues { get; init; } = Array.Empty<ValidationIssue>();
    public int ErrorCount => Issues.Count(x => x.Severity == ValidationSeverity.Error);
    public int WarningCount => Issues.Count(x => x.Severity == ValidationSeverity.Warning);
}
