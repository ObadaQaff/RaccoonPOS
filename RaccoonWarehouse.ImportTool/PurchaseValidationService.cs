using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.ProductUnits;
using RaccoonWarehouse.Domain.Products;
using RaccoonWarehouse.Domain.Units;
using RaccoonWarehouse.Domain.Users;
using RaccoonWarehouse.Domain.Warehouses;
using RaccoonWarehouse.Domain.Invoices;
using RaccoonWarehouse.Domain.Enums;

namespace RaccoonWarehouse.ImportTool;

internal sealed class PurchaseValidationService
{
    private readonly ApplicationDbContext _db;

    public PurchaseValidationService(ApplicationDbContext db) => _db = db;

    public async Task<ValidationReport> ValidateAsync(PurchaseWorkbook workbook, bool allowCreateMissing = false, PurchaseImportStage stage = PurchaseImportStage.All)
    {
        var issues = new List<ValidationIssue>();
        var invoicesByNumber = workbook.Invoices
            .GroupBy(x => x.InvoiceNumber, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.ToList(), StringComparer.OrdinalIgnoreCase);

        foreach (var duplicate in invoicesByNumber.Where(x => string.IsNullOrWhiteSpace(x.Key) || x.Value.Count > 1))
            issues.Add(new(ValidationSeverity.Error, "Invoice", duplicate.Value[0].RowNumber, duplicate.Key, "InvoiceNumber", "Invoice number is empty or duplicated in the workbook.", duplicate.Key));

        var supplierNames = workbook.Invoices.Select(x => x.Supplier).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var warehouseNames = workbook.Invoices.Select(x => x.Warehouse).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var barcodes = workbook.Lines.Select(x => NormalizeBarcode(x.Barcode)).Where(x => x.Length > 0).Distinct().ToList();
        var unitNames = workbook.Lines.Select(x => x.Unit.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var products = await _db.Set<Product>().AsNoTracking()
            .Include(x => x.ProductUnits!).ThenInclude(x => x.Barcodes)
            .Include(x => x.ProductUnits!).ThenInclude(x => x.Unit)
            .Where(x => !x.IsDeleted)
            .ToListAsync();
        var suppliers = await _db.Set<User>().AsNoTracking().Where(x => x.Role == UserRole.Supplier).ToListAsync();
        var warehouses = await _db.Set<Warehouse>().AsNoTracking().ToListAsync();
        var units = await _db.Set<Unit>().AsNoTracking().ToListAsync();
        var invoiceNumbers = workbook.Invoices.Select(x => x.InvoiceNumber).Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
        var existingInvoiceNumbers = await _db.Set<Invoice>().AsNoTracking()
            .Where(x => x.InvoiceType == InvoiceType.Purchase && invoiceNumbers.Contains(x.InvoiceNumber))
            .Select(x => x.InvoiceNumber)
            .ToHashSetAsync(StringComparer.OrdinalIgnoreCase);

        foreach (var invoice in workbook.Invoices)
        {
            if (string.IsNullOrWhiteSpace(invoice.InvoiceNumber))
                issues.Add(new(ValidationSeverity.Error, "Invoice", invoice.RowNumber, invoice.InvoiceNumber, "InvoiceNumber", "Invoice number is required."));
            else if (existingInvoiceNumbers.Contains(invoice.InvoiceNumber.Trim()))
                issues.Add(new(ValidationSeverity.Warning, "Invoice", invoice.RowNumber, invoice.InvoiceNumber, "InvoiceNumber", "Purchase invoice already exists and will be reported as skipped during execution.", invoice.InvoiceNumber));
            if (string.IsNullOrWhiteSpace(invoice.Supplier))
            {
                // Blank supplier names are permitted for source invoices that do not identify a supplier.
            }
            else if (!suppliers.Any(x => string.Equals(x.Name.Trim(), invoice.Supplier.Trim(), StringComparison.OrdinalIgnoreCase)))
                issues.Add(new(allowCreateMissing ? ValidationSeverity.Warning : ValidationSeverity.Error, "Invoice", invoice.RowNumber, invoice.InvoiceNumber, "Supplier", allowCreateMissing ? "Supplier will be created during import." : "Supplier was not found. It must be created or mapped before import.", invoice.Supplier));
            if (string.IsNullOrWhiteSpace(invoice.Warehouse))
                issues.Add(new(ValidationSeverity.Error, "Invoice", invoice.RowNumber, invoice.InvoiceNumber, "Warehouse", "Warehouse is required."));
            else if (!warehouses.Any(x => string.Equals(x.Name.Trim(), invoice.Warehouse.Trim(), StringComparison.OrdinalIgnoreCase)
                                       || string.Equals(x.Code?.Trim(), invoice.Warehouse.Trim(), StringComparison.OrdinalIgnoreCase)))
                issues.Add(new(allowCreateMissing ? ValidationSeverity.Warning : ValidationSeverity.Error, "Invoice", invoice.RowNumber, invoice.InvoiceNumber, "Warehouse", allowCreateMissing ? "Warehouse will be created during import." : "Warehouse was not found.", invoice.Warehouse));
            if (!Enum.TryParse<PaymentType>(invoice.PaymentType.Trim(), true, out var paymentType))
                issues.Add(new(ValidationSeverity.Error, "Invoice", invoice.RowNumber, invoice.InvoiceNumber, "PaymentType", "PaymentType must be a supported value such as Cash, Credit, Check, Visa, Master, Debit, or MobilePayment.", invoice.PaymentType));
            else if (paymentType == PaymentType.Check)
                issues.Add(new(ValidationSeverity.Error, "Invoice", invoice.RowNumber, invoice.InvoiceNumber, "PaymentType", "Check payment requires a PurchaseChecks sheet with check details; it is not enabled in this phase.", invoice.PaymentType));
            if (!workbook.Lines.Any(x => string.Equals(x.InvoiceNumber, invoice.InvoiceNumber, StringComparison.OrdinalIgnoreCase)))
                issues.Add(new(ValidationSeverity.Error, "Invoice", invoice.RowNumber, invoice.InvoiceNumber, "Lines", "Invoice has no lines."));
        }

        foreach (var line in workbook.Lines)
        {
            if (!invoicesByNumber.ContainsKey(line.InvoiceNumber))
                issues.Add(new(ValidationSeverity.Error, "Line", line.RowNumber, line.InvoiceNumber, "InvoiceNumber", "Line references an invoice that does not exist in PurchaseInvoices.", line.InvoiceNumber));
            if (string.IsNullOrWhiteSpace(line.Barcode))
                issues.Add(new(ValidationSeverity.Error, "Line", line.RowNumber, line.InvoiceNumber, "Barcode", "Barcode is required."));
            if (line.Quantity <= 0)
                issues.Add(new(ValidationSeverity.Error, "Line", line.RowNumber, line.InvoiceNumber, "Quantity", "Quantity must be greater than zero.", line.Quantity.ToString()));
            if (line.PurchasePrice < 0 || line.SalePrice < 0)
                issues.Add(new(ValidationSeverity.Error, "Line", line.RowNumber, line.InvoiceNumber, "Price", "Purchase and sale prices cannot be negative."));
            if (line.ExpiryDate == null)
                issues.Add(new(ValidationSeverity.Error, "Line", line.RowNumber, line.InvoiceNumber, "ExpiryDate", "Expiry date is required by the current purchase invoice rules."));

            var matches = products.Where(product =>
                product.ITEMCODE.HasValue && line.Barcodes.Any(candidate => NormalizeBarcode(candidate) == NormalizeBarcode(product.ITEMCODE.Value.ToString())) ||
                product.ProductUnits!.Any(unit => line.Barcodes.Any(candidate => unit.AlternateBarcode == candidate.Trim() || unit.Barcodes.Any(barcode => barcode.NormalizedBarcode == NormalizeBarcode(candidate)))))
                .ToList();

            if (matches.Count == 0)
            {
                if (allowCreateMissing && !string.IsNullOrWhiteSpace(line.ProductName))
                    issues.Add(new(ValidationSeverity.Warning, "Line", line.RowNumber, line.InvoiceNumber, "Barcode", "Product will be created during import from the CSV product name.", line.Barcode));
                else
                    issues.Add(new(ValidationSeverity.Error, "Line", line.RowNumber, line.InvoiceNumber, "Barcode", "Product was not found by primary or alternate barcode and PRODUCT_NAME is missing.", line.Barcode));
                continue;
            }
            if (matches.Count > 1)
            {
                issues.Add(new(ValidationSeverity.Error, "Line", line.RowNumber, line.InvoiceNumber, "Barcode", "Barcode matches more than one product; automatic selection is unsafe.", line.Barcode));
                continue;
            }

            var product = matches[0];
            var productUnits = product.ProductUnits!.Where(unit =>
                string.Equals(unit.Unit?.Name, line.Unit.Trim(), StringComparison.OrdinalIgnoreCase) ||
                line.Barcodes.Any(candidate => unit.AlternateBarcode == candidate.Trim() || unit.Barcodes.Any(x => x.NormalizedBarcode == NormalizeBarcode(candidate)))).ToList();
            if (productUnits.Count == 0)
                issues.Add(new(allowCreateMissing ? ValidationSeverity.Warning : ValidationSeverity.Error, "Line", line.RowNumber, line.InvoiceNumber, "Unit", allowCreateMissing ? "Unit will be created or mapped during import." : "Unit is not configured for the matched product.", line.Unit));
            else if (productUnits.Count > 1 && string.IsNullOrWhiteSpace(line.Unit))
                issues.Add(new(ValidationSeverity.Error, "Line", line.RowNumber, line.InvoiceNumber, "Unit", "Multiple product units match; Unit must be specified.", line.Unit));
            else if (!string.IsNullOrWhiteSpace(line.Unit) && !units.Any(x => string.Equals(x.Name.Trim(), line.Unit.Trim(), StringComparison.OrdinalIgnoreCase)))
                issues.Add(new(allowCreateMissing ? ValidationSeverity.Warning : ValidationSeverity.Error, "Line", line.RowNumber, line.InvoiceNumber, "Unit", allowCreateMissing ? "Unit will be created during import." : "Unit does not exist in the system.", line.Unit));

            if (line.SalePrice == 0)
                issues.Add(new(ValidationSeverity.Warning, "Line", line.RowNumber, line.InvoiceNumber, "SalePrice", "Sale price is zero; confirm this is intentional.", line.SalePrice.ToString()));
            if (line.FreeQuantity > 0)
                issues.Add(new(ValidationSeverity.Info, "Line", line.RowNumber, line.InvoiceNumber, "FreeQuantity", "Free quantity will be included in purchase costing and stock quantities.", line.FreeQuantity.ToString()));
        }

        var filteredIssues = stage == PurchaseImportStage.All
            ? issues
            : issues.Where(issue => IsIssueInStage(issue, stage)).ToList();
        return new ValidationReport { Stage = stage, InvoiceCount = workbook.Invoices.Count, LineCount = workbook.Lines.Count, Issues = filteredIssues };
    }

    private static bool IsIssueInStage(ValidationIssue issue, PurchaseImportStage stage)
        => stage switch
        {
            PurchaseImportStage.Suppliers => issue.Field == "Supplier",
            PurchaseImportStage.Units => issue.Field == "Unit",
            PurchaseImportStage.Products => issue.Field is "Barcode" or "Unit" or "Price" or "SalePrice" or "ExpiryDate" or "Quantity",
            PurchaseImportStage.Invoices => issue.Scope == "Invoice" && issue.Field is not "Supplier" and not "Warehouse" and not "PaymentType" and not "Lines",
            PurchaseImportStage.Posting => issue.Field is "PaymentType" or "Lines" or "ExpiryDate" or "Quantity" or "Price",
            _ => true
        };

    private static string NormalizeBarcode(string value)
        => new string((value ?? string.Empty).Where(char.IsLetterOrDigit).ToArray()).TrimStart('0') switch
        {
            "" => "0",
            var normalized => normalized
        };
}
