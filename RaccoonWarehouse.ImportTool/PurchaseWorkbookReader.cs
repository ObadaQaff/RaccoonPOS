using ClosedXML.Excel;
using Microsoft.VisualBasic.FileIO;
using System.Globalization;
using System.Text;

namespace RaccoonWarehouse.ImportTool;

internal static class PurchaseWorkbookReader
{
    public static PurchaseWorkbook Read(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("Excel file was not found.", path);

        if (Path.GetExtension(path).Equals(".csv", StringComparison.OrdinalIgnoreCase))
            return ReadCsv(path);

        using var workbook = new XLWorkbook(path);
        var result = new PurchaseWorkbook();
        ReadInvoices(workbook.Worksheets.TryGetWorksheet("PurchaseInvoices", out var invoicesSheet)
            ? invoicesSheet : throw new InvalidOperationException("Missing sheet: PurchaseInvoices."), result);
        ReadLines(workbook.Worksheets.TryGetWorksheet("PurchaseLines", out var linesSheet)
            ? linesSheet : throw new InvalidOperationException("Missing sheet: PurchaseLines."), result);
        return result;
    }

    private static PurchaseWorkbook ReadCsv(string path)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var encoding = DetectEncoding(path);
        using var parser = new TextFieldParser(path, encoding)
        {
            HasFieldsEnclosedInQuotes = true,
            TrimWhiteSpace = false
        };
        parser.SetDelimiters(",");
        var headers = parser.ReadFields()?.Select(x => x.Trim()).ToArray()
            ?? throw new InvalidOperationException("CSV file has no header row.");
        var headerMap = headers.Select((header, index) => (header, index))
            .ToDictionary(x => x.header, x => x.index, StringComparer.OrdinalIgnoreCase);
        RequireCsvHeaders(headerMap, "INVOICE_NO", "INVOICE_DATE", "SUPPLIER", "BRANCH", "PAYMENT_TYPE", "BARCODE", "ALL_BARCODES", "QTY", "BONUS", "COST_PRICE", "LINE_DISCOUNT", "LINE_TAX", "EXPIRY_DATE", "SALE_PRICE");

        var result = new PurchaseWorkbook();
        var invoiceByNumber = new Dictionary<string, PurchaseInvoiceRow>(StringComparer.OrdinalIgnoreCase);
        var sourceRow = 1;
        while (!parser.EndOfData)
        {
            sourceRow++;
            var fields = parser.ReadFields();
            if (fields == null || fields.All(string.IsNullOrWhiteSpace))
                continue;

            string Value(string name) => headerMap.TryGetValue(name, out var index) && index < fields.Length ? fields[index].Trim() : string.Empty;
            var invoiceNumber = Value("INVOICE_NO");
            if (!invoiceByNumber.ContainsKey(invoiceNumber))
            {
                var invoice = new PurchaseInvoiceRow(
                    sourceRow,
                    invoiceNumber,
                    ParseDate(Value("INVOICE_DATE")),
                    Value("SUPPLIER"),
                    Value("BRANCH"),
                    Value("PAYMENT_TYPE"),
                    true);
                invoiceByNumber[invoiceNumber] = invoice;
                result.Invoices.Add(invoice);
            }

            var barcode = Value("BARCODE");
            var candidates = Value("ALL_BARCODES")
                .Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Append(barcode)
                .Append(Value("PRODUCT_CODE"))
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var quantity = ParseDecimal(Value("QTY"));
            var cost = ParseDecimal(Value("COST_PRICE"));
            var discount = ParseDecimal(Value("LINE_DISCOUNT"));
            var taxAmount = ParseDecimal(Value("LINE_TAX"));
            var taxableBase = Math.Max(0m, quantity * cost - discount);
            var taxRate = taxableBase > 0m ? Math.Round(taxAmount / taxableBase * 100m, 3) : 0m;
            var line = new PurchaseLineRow(
                sourceRow,
                invoiceNumber,
                barcode,
                    "علبه",
                quantity,
                ParseDecimal(Value("BONUS")),
                cost,
                ParseDecimal(Value("SALE_PRICE")),
                taxRate,
                ParseDate(Value("EXPIRY_DATE")) ?? new DateTime(2050, 1, 1),
                discount)
            {
                Barcodes = candidates,
                ProductName = Value("PRODUCT_NAME"),
                ProductCode = Value("PRODUCT_CODE")
            };
            result.Lines.Add(line);
        }
        return result;
    }

    private static Encoding DetectEncoding(string path)
    {
        var bytes = File.ReadAllBytes(path);
        try
        {
            var utf8 = new UTF8Encoding(false, true);
            var text = utf8.GetString(bytes);
            return text.Contains('\uFFFD') ? Encoding.GetEncoding(1256) : utf8;
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(1256);
        }
    }

    private static void RequireCsvHeaders(IReadOnlyDictionary<string, int> headers, params string[] required)
    {
        var missing = required.Where(header => !headers.ContainsKey(header)).ToArray();
        if (missing.Length > 0)
            throw new InvalidOperationException($"CSV is missing columns: {string.Join(", ", missing)}.");
    }

    private static decimal ParseDecimal(string value)
        => decimal.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var invariant)
            ? invariant
            : decimal.TryParse(value, NumberStyles.Any, CultureInfo.CurrentCulture, out var current) ? current : 0m;

    private static DateTime? ParseDate(string value)
        => DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date.Date
            : DateTime.TryParse(value, CultureInfo.CurrentCulture, DateTimeStyles.None, out var current) ? current.Date : null;

    private static void ReadInvoices(IXLWorksheet sheet, PurchaseWorkbook result)
    {
        var headers = HeaderMap(sheet);
        RequireHeaders(headers, "PurchaseInvoices", "InvoiceNumber", "Supplier", "Warehouse");
        foreach (var row in sheet.RowsUsed().Skip(1))
        {
            if (row.CellsUsed().All(x => string.IsNullOrWhiteSpace(x.GetString())))
                continue;
            result.Invoices.Add(new PurchaseInvoiceRow(
                row.RowNumber(),
                Text(row, headers, "InvoiceNumber"),
                Date(row, headers, "DocumentDate"),
                Text(row, headers, "Supplier"),
                Text(row, headers, "Warehouse"),
                Text(row, headers, "PaymentType"),
                Bool(row, headers, "CostPriceIncludesTax", true)));
        }
    }

    private static void ReadLines(IXLWorksheet sheet, PurchaseWorkbook result)
    {
        var headers = HeaderMap(sheet);
        RequireHeaders(headers, "PurchaseLines", "InvoiceNumber", "Barcode", "Quantity", "Unit", "PurchasePrice", "SalePrice", "ExpiryDate");
        foreach (var row in sheet.RowsUsed().Skip(1))
        {
            if (row.CellsUsed().All(x => string.IsNullOrWhiteSpace(x.GetString())))
                continue;
            var line = new PurchaseLineRow(
                row.RowNumber(),
                Text(row, headers, "InvoiceNumber"),
                Text(row, headers, "Barcode"),
                Text(row, headers, "Unit"),
                Decimal(row, headers, "Quantity"),
                Decimal(row, headers, "FreeQuantity"),
                Decimal(row, headers, "PurchasePrice"),
                Decimal(row, headers, "SalePrice"),
                Decimal(row, headers, "TaxRate"),
                Date(row, headers, "ExpiryDate"),
                Decimal(row, headers, "DiscountAmount"))
            {
                Barcodes = new[] { Text(row, headers, "Barcode") },
                ProductName = Text(row, headers, "ProductName"),
                ProductCode = Text(row, headers, "ProductCode")
            };
            result.Lines.Add(line);
        }
    }

    private static Dictionary<string, int> HeaderMap(IXLWorksheet sheet)
        => sheet.Row(1).CellsUsed().ToDictionary(x => x.GetString().Trim(), x => x.Address.ColumnNumber, StringComparer.OrdinalIgnoreCase);

    private static void RequireHeaders(IReadOnlyDictionary<string, int> headers, string sheetName, params string[] required)
    {
        var missing = required.Where(header => !headers.ContainsKey(header)).ToArray();
        if (missing.Length > 0)
            throw new InvalidOperationException($"Sheet {sheetName} is missing columns: {string.Join(", ", missing)}.");
    }

    private static string Text(IXLRow row, IReadOnlyDictionary<string, int> headers, string name)
        => headers.TryGetValue(name, out var column) ? row.Cell(column).GetString().Trim() : string.Empty;

    private static decimal Decimal(IXLRow row, IReadOnlyDictionary<string, int> headers, string name)
    {
        var value = Text(row, headers, name);
        return decimal.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var invariant)
            ? invariant
            : decimal.TryParse(value, NumberStyles.Any, CultureInfo.CurrentCulture, out var current) ? current : 0m;
    }

    private static DateTime? Date(IXLRow row, IReadOnlyDictionary<string, int> headers, string name)
    {
        if (!headers.TryGetValue(name, out var column))
            return null;
        var cell = row.Cell(column);
        if (cell.TryGetValue<DateTime>(out var date))
            return date.Date;
        return DateTime.TryParse(cell.GetString(), CultureInfo.CurrentCulture, DateTimeStyles.None, out var parsed)
            ? parsed.Date : null;
    }

    private static bool Bool(IXLRow row, IReadOnlyDictionary<string, int> headers, string name, bool defaultValue)
    {
        var value = Text(row, headers, name);
        return string.IsNullOrWhiteSpace(value) ? defaultValue : bool.TryParse(value, out var parsed) ? parsed : defaultValue;
    }
}
