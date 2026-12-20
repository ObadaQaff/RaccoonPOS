using ClosedXML.Excel;

namespace RaccoonWarehouse.ImportTool;

internal static class ExecutionReportWriter
{
    public static Task WriteAsync(string path, ValidationReport validation, PurchaseExecutionReport execution)
    {
        using var workbook = new XLWorkbook();
        var summary = workbook.Worksheets.Add("Summary");
        summary.Cell("A1").Value = "ROCCOPOS Purchase Import Report";
        summary.Cell("A2").Value = "Invoices validated";
        summary.Cell("B2").Value = validation.InvoiceCount;
        summary.Cell("A3").Value = "Validation stage";
        summary.Cell("B3").Value = validation.Stage.ToString();
        summary.Cell("A4").Value = "Invoices succeeded";
        summary.Cell("B4").Value = execution.SuccessCount;
        summary.Cell("A5").Value = "Invoices failed";
        summary.Cell("B5").Value = execution.FailureCount;
        summary.Cell("A6").Value = "Validation warnings";
        summary.Cell("B6").Value = validation.WarningCount;

        var results = workbook.Worksheets.Add("Execution");
        var headers = new[] { "InvoiceNumber", "Success", "InvoiceId", "Lines", "Message" };
        for (var i = 0; i < headers.Length; i++) results.Cell(1, i + 1).Value = headers[i];
        for (var row = 0; row < execution.Results.Count; row++)
        {
            var result = execution.Results[row];
            results.Cell(row + 2, 1).Value = result.InvoiceNumber;
            results.Cell(row + 2, 2).Value = result.Success;
            results.Cell(row + 2, 3).Value = result.InvoiceId;
            results.Cell(row + 2, 4).Value = result.LineCount;
            results.Cell(row + 2, 5).Value = result.Message;
        }

        var issues = workbook.Worksheets.Add("ValidationIssues");
        var issueHeaders = new[] { "Severity", "Scope", "ExcelRow", "InvoiceNumber", "Field", "Message", "Value" };
        for (var i = 0; i < issueHeaders.Length; i++) issues.Cell(1, i + 1).Value = issueHeaders[i];
        for (var row = 0; row < validation.Issues.Count; row++)
        {
            var issue = validation.Issues[row];
            issues.Cell(row + 2, 1).Value = issue.Severity.ToString();
            issues.Cell(row + 2, 2).Value = issue.Scope;
            issues.Cell(row + 2, 3).Value = issue.RowNumber;
            issues.Cell(row + 2, 4).Value = issue.InvoiceNumber;
            issues.Cell(row + 2, 5).Value = issue.Field;
            issues.Cell(row + 2, 6).Value = issue.Message;
            issues.Cell(row + 2, 7).Value = issue.Value;
        }

        foreach (var sheet in workbook.Worksheets)
        {
            sheet.Row(1).Style.Font.Bold = true;
            sheet.Row(1).Style.Fill.BackgroundColor = XLColor.LightBlue;
            sheet.SheetView.FreezeRows(1);
            sheet.Columns().AdjustToContents();
        }
        workbook.SaveAs(path);
        return Task.CompletedTask;
    }
}
