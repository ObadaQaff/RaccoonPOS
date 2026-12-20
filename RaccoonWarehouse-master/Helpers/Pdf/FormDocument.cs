using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using RaccoonWarehouse.Domain.Settings;
using RaccoonWarehouse.Helpers.Localization;
using System.Globalization;

namespace RaccoonWarehouse.Helpers.Pdf;

/// <summary>One table inside a <see cref="FormDocument"/>. The first column is text; the rest are centred.</summary>
public sealed class FormTable
{
    public string? Title { get; init; }
    public string[] Headers { get; init; } = Array.Empty<string>();
    public float[] Widths { get; init; } = Array.Empty<float>();
    public List<string[]> Rows { get; init; } = new();
}

/// <summary>
/// Shared design for finished documents that had no layout of their own (payslip, goods receipt, insurance claim...):
/// branding header, title and number, info boxes, tables, totals box, notes and signature lines.
/// Presentation only: every value is prepared by the caller.
/// </summary>
public sealed class FormDocument : IReportDocument
{
    public string FileName { get; init; } = "Document";
    public string Title { get; init; } = "";
    public string Number { get; init; } = "";
    public bool Landscape { get; init; }
    public DocumentBranding Branding { get; init; } = new();
    public List<KeyValuePair<string, string>> Info { get; init; } = new();
    public List<FormTable> Tables { get; init; } = new();
    /// <summary>Label/value lines; the last one is shown as the highlighted grand total.</summary>
    public List<KeyValuePair<string, string>> Totals { get; init; } = new();
    public string? Notes { get; init; }
    public string? ClosingText { get; init; }
    public string[] Signatures { get; init; } = Array.Empty<string>();

    private static string T(string ar, string en) => UiText.T(ar, en);
    public static string N(decimal value) => value.ToString("#,##0.000", CultureInfo.InvariantCulture);
    public static string D(DateTime? value, bool withTime = false) =>
        value == null || value == default ? "—"
        : value.Value.ToString(withTime ? "dd/MM/yyyy hh:mm tt" : "dd/MM/yyyy", CultureInfo.InvariantCulture);

    public DocumentMetadata GetMetadata() => new() { Title = string.IsNullOrWhiteSpace(Number) ? Title : Title + " " + Number };

    public void Compose(IDocumentContainer container) => ComposePage(container);

    /// <summary>Adds this document as its own page(s); used by <see cref="FormDocumentSet"/> too.</summary>
    public void ComposePage(IDocumentContainer container)
    {
        container.Page(page =>
        {
            page.Size(Landscape ? PageSizes.A4.Landscape() : PageSizes.A4);
            page.Margin(24);
            page.DefaultTextStyle(x => x.FontFamily("Arial").FontSize(9));
            if (!UiText.IsEnglish) page.ContentFromRightToLeft();

            page.Header().PaddingBottom(8).Column(c =>
            {
                if (!string.IsNullOrWhiteSpace(Branding.LogoBase64))
                    try { c.Item().AlignCenter().Height(42).Image(Convert.FromBase64String(Branding.LogoBase64)).FitArea(); } catch (FormatException) { }
                c.Item().AlignCenter().Text(Branding.DisplayName).FontSize(15).Bold();
                foreach (var v in new[] { Branding.Address, Branding.Phone, Branding.AdditionalInformation })
                    if (!string.IsNullOrWhiteSpace(v)) c.Item().AlignCenter().Text(v).FontSize(8);
                if (!string.IsNullOrWhiteSpace(Branding.TaxNumber)) c.Item().AlignCenter().Text(T("الرقم الضريبي: ", "Tax number: ") + Branding.TaxNumber).FontSize(8);
                c.Item().PaddingTop(6).Background("#E8EEF1").Padding(5).AlignCenter()
                    .Text(string.IsNullOrWhiteSpace(Number) ? Title : Title + " — " + Number).FontSize(13).Bold();
            });

            page.Content().Column(c =>
            {
                c.Spacing(8);

                var info = Info.Where(x => !string.IsNullOrWhiteSpace(x.Value)).ToList();
                if (info.Count > 0)
                    c.Item().Border(0.5f).BorderColor("#BBBBBB").Padding(6).Table(table =>
                    {
                        table.ColumnsDefinition(cols => { cols.RelativeColumn(1); cols.RelativeColumn(2); cols.RelativeColumn(1); cols.RelativeColumn(2); });
                        foreach (var pair in info)
                        {
                            table.Cell().Padding(2).Text(pair.Key + ":").SemiBold().FontColor("#555555");
                            table.Cell().Padding(2).Text(pair.Value);
                        }
                    });

                foreach (var t in Tables.Where(x => x.Headers.Length > 0))
                    c.Item().Column(block =>
                    {
                        if (!string.IsNullOrWhiteSpace(t.Title)) block.Item().PaddingBottom(3).Text(t.Title).FontSize(10).Bold();
                        block.Item().Table(table =>
                        {
                            table.ColumnsDefinition(cols =>
                            {
                                for (var i = 0; i < t.Headers.Length; i++) cols.RelativeColumn(i < t.Widths.Length ? t.Widths[i] : 1);
                            });
                            table.Header(h => { foreach (var name in t.Headers) h.Cell().Background("#E8EEF1").BorderBottom(1).Padding(3).Text(name).Bold(); });
                            foreach (var row in t.Rows)
                                for (var i = 0; i < t.Headers.Length; i++)
                                {
                                    var cell = table.Cell().BorderBottom(0.3f).BorderColor("#CCCCCC").Padding(3);
                                    var value = i < row.Length ? row[i] ?? "" : "";
                                    if (i == 0) cell.Text(value); else cell.AlignCenter().Text(value);
                                }
                        });
                    });

                if (Totals.Count > 0)
                    c.Item().EnsureSpace(80).AlignLeft().Width(260).Border(0.5f).BorderColor("#BBBBBB").Column(box =>
                    {
                        for (var i = 0; i < Totals.Count; i++)
                        {
                            var last = i == Totals.Count - 1;
                            box.Item().Background(last ? "#E8EEF1" : "#FFFFFF").PaddingHorizontal(6).PaddingVertical(3).Row(r =>
                            {
                                r.RelativeItem().Text(Totals[i].Key).SemiBold();
                                r.AutoItem().Text(Totals[i].Value).Bold().FontSize(last ? 11 : 9);
                            });
                        }
                    });

                if (!string.IsNullOrWhiteSpace(Notes)) c.Item().Text(T("ملاحظات: ", "Notes: ") + Notes);
                if (!string.IsNullOrWhiteSpace(ClosingText)) c.Item().Text(ClosingText).FontSize(8).FontColor("#666666");

                if (Signatures.Length > 0)
                    c.Item().EnsureSpace(70).PaddingTop(24).Row(r =>
                    {
                        foreach (var who in Signatures)
                            r.RelativeItem().PaddingHorizontal(10).Column(s =>
                            {
                                s.Item().AlignCenter().Text(who).SemiBold();
                                s.Item().PaddingTop(28).LineHorizontal(0.7f).LineColor("#777777");
                            });
                    });
            });

            page.Footer().PaddingTop(5).Column(c =>
            {
                if (!string.IsNullOrWhiteSpace(Branding.Footer)) c.Item().AlignCenter().Text(Branding.Footer).FontSize(8);
                c.Item().AlignCenter().Text(text =>
                {
                    text.Span(T("طُبع في ", "Printed ") + DateTime.Now.ToString("dd/MM/yyyy hh:mm tt", CultureInfo.InvariantCulture) + "   ·   ").FontSize(7);
                    text.Span(T("صفحة ", "Page ")).FontSize(7); text.CurrentPageNumber().FontSize(7); text.Span(" / ").FontSize(7); text.TotalPages().FontSize(7);
                });
            });
        });
    }
}

/// <summary>Several documents in one print job (e.g. all payslips of a month), each starting on a new page.</summary>
public sealed class FormDocumentSet : IReportDocument
{
    private readonly IReadOnlyList<FormDocument> _documents;
    private readonly string _title;
    public FormDocumentSet(string title, string fileName, IEnumerable<FormDocument> documents)
    {
        _title = title;
        FileName = fileName;
        _documents = documents.ToList();
    }
    public string FileName { get; }
    public DocumentMetadata GetMetadata() => new() { Title = _title };
    public void Compose(IDocumentContainer container)
    {
        foreach (var document in _documents) document.ComposePage(container);
    }
}
