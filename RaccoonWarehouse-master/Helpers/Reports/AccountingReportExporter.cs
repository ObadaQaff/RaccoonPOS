using ClosedXML.Excel;
using Microsoft.Win32;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using RaccoonWarehouse.Domain.Settings;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Helpers.Pdf;
using RaccoonWarehouse.Helpers.Printing;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace RaccoonWarehouse.Helpers.Reports
{
    /// <summary>One table of a report (a report can have several, e.g. the balance sheet).</summary>
    public sealed class ReportSection
    {
        public string? Title { get; init; }
        public List<string> Headers { get; } = new();
        public List<object?[]> Rows { get; } = new();

        /// <summary>Builds a section from typed rows: one object?[] per item, in header order.</summary>
        public static ReportSection Create<T>(IEnumerable<string> headers, IEnumerable<T> items, Func<T, object?[]> row, string? title = null)
        {
            var section = new ReportSection { Title = title };
            section.Headers.AddRange(headers);
            section.Rows.AddRange(items.Select(row));
            return section;
        }
    }

    /// <summary>What a report window hands to the exporter: title, filter lines and tables.</summary>
    public sealed class ReportData
    {
        public string Title { get; init; } = string.Empty;
        public string FileName { get; init; } = "Report";
        public List<KeyValuePair<string, string>> Info { get; } = new();
        public List<ReportSection> Sections { get; } = new();
        public bool HasRows => Sections.Any(x => x.Rows.Count > 0);

        public ReportData AddInfo(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                Info.Add(new KeyValuePair<string, string>(label, value.Trim()));
            return this;
        }

        public ReportData AddSection(ReportSection section)
        {
            Sections.Add(section);
            return this;
        }
    }

    /// <summary>
    /// Shared print / PDF / Excel for the accounting report windows.
    /// Buttons pass Tag = "print" | "pdf" | "excel" to <see cref="Run"/>.
    /// </summary>
    public static class AccountingReportExporter
    {
        private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

        public static void Run(object? sender, Func<ReportData> build, Window owner)
        {
            var action = ((sender as FrameworkElement)?.Tag as string) switch
            {
                "excel" => PreviewAction.Excel,
                "pdf" => PreviewAction.Pdf,
                _ => PreviewAction.Print
            };
            Show(action, build, owner);
        }

        /// <summary>Builds the report and opens the shared preview on the given action.</summary>
        public static void Show(PreviewAction action, Func<ReportData> build, Window owner)
        {
            ReportData report;
            try
            {
                report = build();
            }
            catch (Exception ex)
            {
                ShowError(owner, ex.Message);
                return;
            }

            if (!report.HasRows)
            {
                MessageBox.Show(owner, UiText.T("لا توجد بيانات. اعرض التقرير أولاً.", "No data. Show the report first."),
                    UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try { PrintPreviewWindow.Open(report, owner, action); }
            catch (Exception ex) { ShowError(owner, ex.Message); }
        }

        /// <summary>Reads the visible columns of a DataGrid (display order) and its current rows: bound columns
        /// through their binding (and converter), template columns through SortMemberPath.</summary>
        public static ReportSection FromDataGrid(DataGrid grid, string? title = null)
        {
            var columns = grid.Columns
                .Where(x => x.Visibility == Visibility.Visible)
                .Select(x => (Column: x, Read: CellReader(x)))
                .Where(x => x.Read != null)
                .OrderBy(x => x.Column.DisplayIndex)
                .ToList();

            var section = new ReportSection { Title = title };
            section.Headers.AddRange(columns.Select(x => HeaderText(x.Column.Header)));
            foreach (var item in grid.Items)
            {
                if (item == null || item == CollectionView.NewItemPlaceholder)
                    continue;
                section.Rows.Add(columns.Select(x => x.Read!(item)).ToArray());
            }

            return section;
        }

        private static Func<object, object?>? CellReader(DataGridColumn column)
        {
            if (column is DataGridBoundColumn { Binding: Binding binding })
            {
                var path = binding.Path?.Path;
                var converter = binding.Converter;
                if (converter == null)
                    return item => ReadPath(item, path);
                return item =>
                {
                    var raw = ReadPath(item, path);
                    try
                    {
                        var shown = converter.Convert(raw, typeof(string), binding.ConverterParameter, binding.ConverterCulture ?? CultureInfo.CurrentCulture);
                        return shown == DependencyProperty.UnsetValue || shown == Binding.DoNothing ? raw : shown;
                    }
                    catch
                    {
                        return raw;
                    }
                };
            }

            var sortPath = column.SortMemberPath;
            return string.IsNullOrWhiteSpace(sortPath) ? null : item => ReadPath(item, sortPath);
        }

        private static string HeaderText(object? header) => header switch
        {
            null => string.Empty,
            string text => text,
            TextBlock block => block.Text,
            ContentControl control => control.Content?.ToString() ?? string.Empty,
            _ => header.ToString() ?? string.Empty
        };

        public static string YesNo(bool? value) => value == true ? UiText.T("نعم", "Yes") : UiText.T("لا", "No");

        public static string FormatValue(object? value) => value switch
        {
            null => string.Empty,
            decimal d => d.ToString("N3", En),
            double d => d.ToString("N3", En),
            DateTime dt when dt.TimeOfDay == TimeSpan.Zero => dt.ToString("dd/MM/yyyy", En),
            DateTime dt => dt.ToString("dd/MM/yyyy hh:mm tt", En),
            bool b => b ? "نعم" : "لا",
            _ => value.ToString() ?? string.Empty
        };

        private static object? ReadPath(object item, string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || path == ".")
                return item.ToString();

            object? current = item;
            foreach (var part in path.Split('.'))
            {
                if (current == null)
                    return null;
                var property = current.GetType().GetProperty(part);
                if (property == null)
                    return null;
                current = property.GetValue(current);
            }

            return current;
        }

        public static void ExportExcel(ReportData report, Window owner)
        {
            var dialog = new SaveFileDialog
            {
                Filter = "Excel Workbook (*.xlsx)|*.xlsx",
                FileName = $"{report.FileName}_{DateTime.Today:yyyyMMdd}.xlsx",
                AddExtension = true,
                OverwritePrompt = true
            };
            if (dialog.ShowDialog(owner) != true)
                return;

            try
            {
                var branding = DocumentPrintRuntime.Branding();
                var width = Math.Max(2, report.Sections.Max(x => x.Headers.Count));
                using var workbook = new XLWorkbook();
                var sheet = workbook.Worksheets.Add("Report");
                sheet.RightToLeft = !UiText.IsEnglish;
                var row = 1;

                // Logo in its own first row (a bad logo never blocks the export).
                if (!string.IsNullOrWhiteSpace(branding.LogoBase64))
                {
                    try
                    {
                        var logo = new MemoryStream(Convert.FromBase64String(branding.LogoBase64));
                        var picture = sheet.AddPicture(logo).MoveTo(sheet.Cell(1, 1));
                        picture.Scale(Math.Min(1.0, 48.0 / Math.Max(1, picture.OriginalHeight)));
                        sheet.Row(1).Height = 40;
                        row = 2;
                    }
                    catch (Exception)
                    {
                    }
                }

                void Banner(string? text, double size, bool bold)
                {
                    if (string.IsNullOrWhiteSpace(text)) return;
                    var range = sheet.Range(row, 1, row, width);
                    range.Merge();
                    sheet.Cell(row, 1).Value = text;
                    range.Style.Font.FontSize = size;
                    range.Style.Font.Bold = bold;
                    range.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    row++;
                }

                Banner(branding.DisplayName, 14, true);
                Banner(report.Title, 16, true);
                Banner(string.Join(" | ", new[] { branding.Address, branding.Phone }.Where(x => !string.IsNullOrWhiteSpace(x))), 10, false);
                Banner(string.IsNullOrWhiteSpace(branding.TaxNumber) ? null : "الرقم الضريبي: " + branding.TaxNumber, 10, false);
                Banner("تاريخ الطباعة: " + DateTime.Now.ToString("dd/MM/yyyy hh:mm tt", En), 10, false);

                foreach (var info in report.Info)
                {
                    sheet.Cell(row, 1).Value = info.Key;
                    sheet.Cell(row, 1).Style.Font.Bold = true;
                    sheet.Cell(row, 2).Value = info.Value;
                    row++;
                }

                var firstHeaderRow = 0;
                var firstWidth = 0;
                var firstLastRow = 0;
                foreach (var section in report.Sections)
                {
                    row++;
                    if (!string.IsNullOrWhiteSpace(section.Title))
                    {
                        sheet.Cell(row, 1).Value = section.Title;
                        sheet.Cell(row, 1).Style.Font.Bold = true;
                        sheet.Cell(row, 1).Style.Font.FontSize = 13;
                        row++;
                    }

                    for (var c = 0; c < section.Headers.Count; c++)
                        sheet.Cell(row, c + 1).Value = section.Headers[c];
                    var header = sheet.Range(row, 1, row, Math.Max(1, section.Headers.Count));
                    header.Style.Font.Bold = true;
                    header.Style.Fill.BackgroundColor = XLColor.FromHtml("#0F766E");
                    header.Style.Font.FontColor = XLColor.White;
                    header.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    var isFirst = firstHeaderRow == 0;
                    if (isFirst)
                    {
                        firstHeaderRow = row;
                        firstWidth = Math.Max(1, section.Headers.Count);
                    }
                    row++;

                    foreach (var values in section.Rows)
                    {
                        for (var c = 0; c < values.Length; c++)
                            SetCell(sheet.Cell(row, c + 1), values[c]);
                        row++;
                    }
                    if (isFirst)
                        firstLastRow = row - 1;
                }

                // First table: header stays visible while scrolling, repeats on printed pages, and gets filter buttons.
                if (firstHeaderRow > 0)
                {
                    if (firstHeaderRow <= 20)
                        sheet.SheetView.FreezeRows(firstHeaderRow);
                    sheet.PageSetup.SetRowsToRepeatAtTop(firstHeaderRow, firstHeaderRow);
                    if (firstLastRow > firstHeaderRow)
                        sheet.Range(firstHeaderRow, 1, firstLastRow, firstWidth).SetAutoFilter();
                }

                sheet.Columns().AdjustToContents();
                sheet.PageSetup.PageOrientation = XLPageOrientation.Landscape;
                sheet.PageSetup.PaperSize = XLPaperSize.A4Paper;
                sheet.PageSetup.FitToPages(1, 0);
                if (!string.IsNullOrWhiteSpace(branding.Footer))
                    sheet.PageSetup.Footer.Center.AddText(branding.Footer);
                workbook.SaveAs(dialog.FileName);
            }
            catch (Exception ex)
            {
                ShowError(owner, ex.Message);
                return;
            }

            MessageBox.Show(owner, "تم تصدير التقرير بنجاح.", "Excel", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private static void SetCell(IXLCell cell, object? value)
        {
            switch (value)
            {
                case null:
                    return;
                case decimal d:
                    cell.Value = d;
                    cell.Style.NumberFormat.Format = "#,##0.000";
                    break;
                case double d:
                    cell.Value = d;
                    cell.Style.NumberFormat.Format = "#,##0.000";
                    break;
                case int i:
                    cell.Value = i;
                    break;
                case long l:
                    cell.Value = l;
                    break;
                case DateTime dt:
                    cell.Value = dt;
                    cell.Style.DateFormat.Format = dt.TimeOfDay == TimeSpan.Zero ? "dd/mm/yyyy" : "dd/mm/yyyy hh:mm AM/PM";
                    break;
                default:
                    cell.Value = FormatValue(value);
                    break;
            }
        }

        private static void ShowError(Window owner, string message)
        {
            MessageBox.Show(owner, $"تعذر تنفيذ العملية: {message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>A4 landscape PDF of a <see cref="ReportData"/> with branding, filters, tables and page numbers.</summary>
    public sealed class TabularReportDocument : IReportDocument
    {
        private readonly ReportData _report;
        private readonly DocumentBranding _branding;

        public TabularReportDocument(ReportData report, DocumentBranding branding)
        {
            _report = report;
            _branding = branding;
        }

        public string FileName => _report.FileName;

        public DocumentMetadata GetMetadata() => new() { Title = _report.Title };

        public void Compose(IDocumentContainer container)
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(24);
                if (!UiText.IsEnglish)
                    page.ContentFromRightToLeft();
                page.DefaultTextStyle(t => t.FontFamily("Arial").FontSize(9));

                page.Header().Column(col =>
                {
                    col.Spacing(2);
                    if (!string.IsNullOrWhiteSpace(_branding.DisplayName))
                        col.Item().AlignCenter().Text(_branding.DisplayName).FontSize(14).Bold();
                    col.Item().AlignCenter().Text(_report.Title).FontSize(16).Bold();
                    var contact = string.Join(" | ", new[] { _branding.Address, _branding.Phone }.Where(x => !string.IsNullOrWhiteSpace(x)));
                    if (contact.Length > 0)
                        col.Item().AlignCenter().Text(contact).FontSize(8);
                    foreach (var info in _report.Info)
                        col.Item().Text($"{info.Key}: {info.Value}");
                    col.Item().Text("تاريخ الطباعة: " + DateTime.Now.ToString("dd/MM/yyyy hh:mm tt", CultureInfo.GetCultureInfo("en-US"))).FontSize(8);
                    col.Item().PaddingBottom(4).LineHorizontal(1);
                });

                page.Content().Column(col =>
                {
                    foreach (var section in _report.Sections)
                    {
                        if (!string.IsNullOrWhiteSpace(section.Title))
                            col.Item().PaddingTop(8).PaddingBottom(4).Text(section.Title).FontSize(12).Bold();

                        if (section.Headers.Count == 0)
                            continue;

                        col.Item().Table(table =>
                        {
                            table.ColumnsDefinition(columns =>
                            {
                                foreach (var _ in section.Headers)
                                    columns.RelativeColumn();
                            });

                            table.Header(header =>
                            {
                                foreach (var title in section.Headers)
                                    header.Cell().Background("#0F766E").Padding(3).Text(title).FontColor("#FFFFFF").Bold();
                            });

                            var index = 0;
                            foreach (var values in section.Rows)
                            {
                                var background = index++ % 2 == 0 ? "#FFFFFF" : "#F1F5F9";
                                foreach (var value in values)
                                {
                                    table.Cell().Background(background).BorderBottom(0.5f).BorderColor("#D9E0E6")
                                        .Padding(3).Text(AccountingReportExporter.FormatValue(value));
                                }
                            }
                        });
                    }
                });

                page.Footer().AlignCenter().Text(text =>
                {
                    text.Span("صفحة ");
                    text.CurrentPageNumber();
                    text.Span(" من ");
                    text.TotalPages();
                    if (!string.IsNullOrWhiteSpace(_branding.Footer))
                        text.Span("   " + _branding.Footer);
                });
            });
        }
    }
}
