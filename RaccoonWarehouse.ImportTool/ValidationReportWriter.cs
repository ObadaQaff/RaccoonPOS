using ClosedXML.Excel;

namespace RaccoonWarehouse.ImportTool;

internal static class ValidationReportWriter
{
    public static Task WriteAsync(string path, ValidationReport report)
    {
        using var workbook = new XLWorkbook();
        var summary = workbook.Worksheets.Add("Summary");
        summary.Cell("A1").Value = "ROCCOPOS Purchase Validation Report";
        summary.Cell("A2").Value = "GeneratedAt";
        summary.Cell("B2").Value = report.GeneratedAt;
        summary.Cell("A3").Value = "Stage";
        summary.Cell("B3").Value = report.Stage.ToString();
        summary.Cell("A4").Value = "Invoices";
        summary.Cell("B4").Value = report.InvoiceCount;
        summary.Cell("A5").Value = "Lines";
        summary.Cell("B5").Value = report.LineCount;
        summary.Cell("A6").Value = "Errors";
        summary.Cell("B6").Value = report.ErrorCount;
        summary.Cell("A7").Value = "Warnings";
        summary.Cell("B7").Value = report.WarningCount;
        summary.Columns().AdjustToContents();

        var details = workbook.Worksheets.Add("Issues");
        var headers = new[] { "Severity", "Scope", "ExcelRow", "InvoiceNumber", "Field", "Message", "Value" };
        for (var i = 0; i < headers.Length; i++) details.Cell(1, i + 1).Value = headers[i];
        for (var row = 0; row < report.Issues.Count; row++)
        {
            var issue = report.Issues[row];
            details.Cell(row + 2, 1).Value = issue.Severity.ToString();
            details.Cell(row + 2, 2).Value = issue.Scope;
            details.Cell(row + 2, 3).Value = issue.RowNumber;
            details.Cell(row + 2, 4).Value = issue.InvoiceNumber;
            details.Cell(row + 2, 5).Value = issue.Field;
            details.Cell(row + 2, 6).Value = issue.Message;
            details.Cell(row + 2, 7).Value = issue.Value;
        }
        details.Row(1).Style.Font.Bold = true;
        details.SheetView.FreezeRows(1);
        details.Columns().AdjustToContents();
        workbook.SaveAs(path);
        return Task.CompletedTask;
    }
}
