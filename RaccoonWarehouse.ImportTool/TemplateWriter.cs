using ClosedXML.Excel;

namespace RaccoonWarehouse.ImportTool;

internal static class TemplateWriter
{
    public static void Write(string path)
    {
        var fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        using var workbook = new XLWorkbook();

        var invoices = workbook.Worksheets.Add("PurchaseInvoices");
        AddHeaders(invoices, "InvoiceNumber", "DocumentDate", "Supplier", "Warehouse", "PaymentType", "CostPriceIncludesTax");
        invoices.Cell(2, 1).Value = "SUP-0001";
        invoices.Cell(2, 2).Value = DateTime.Today;
        invoices.Cell(2, 3).Value = "Supplier name";
        invoices.Cell(2, 4).Value = "Main warehouse";
        invoices.Cell(2, 5).Value = "Credit";
        invoices.Cell(2, 6).Value = true;

        var lines = workbook.Worksheets.Add("PurchaseLines");
        AddHeaders(lines, "InvoiceNumber", "Barcode", "Unit", "Quantity", "FreeQuantity", "PurchasePrice", "SalePrice", "TaxRate", "ExpiryDate", "DiscountAmount");
        lines.Cell(2, 1).Value = "SUP-0001";
        lines.Cell(2, 2).Value = "Barcode or alternate barcode";
        lines.Cell(2, 3).Value = "Box";
        lines.Cell(2, 4).Value = 1;
        lines.Cell(2, 5).Value = 0;
        lines.Cell(2, 6).Value = 0;
        lines.Cell(2, 7).Value = 0;
        lines.Cell(2, 8).Value = 16;
        lines.Cell(2, 9).Value = DateTime.Today.AddYears(1);
        lines.Cell(2, 10).Value = 0;

        foreach (var sheet in workbook.Worksheets)
        {
            sheet.Row(1).Style.Font.Bold = true;
            sheet.Row(1).Style.Fill.BackgroundColor = XLColor.LightBlue;
            sheet.SheetView.FreezeRows(1);
            sheet.Columns().AdjustToContents();
        }

        workbook.SaveAs(fullPath);
    }

    private static void AddHeaders(IXLWorksheet sheet, params string[] headers)
    {
        for (var i = 0; i < headers.Length; i++)
            sheet.Cell(1, i + 1).Value = headers[i];
    }
}
