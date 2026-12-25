using RaccoonWarehouse.Application.Service.LostCustomers;
using RaccoonWarehouse.Domain.LostCustomers;
using System.Windows;
using System.Windows.Controls;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Helpers.Printing;
using RaccoonWarehouse.Helpers.Reports;

namespace RaccoonWarehouse.LostCustomers;

public partial class LostCustomersReportWindow : Window
{
    private static readonly System.Globalization.CultureInfo Invariant = System.Globalization.CultureInfo.InvariantCulture;
    private static readonly System.Globalization.CultureInfo DateCulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
    private const string DateFormat = "dd/MM/yyyy hh:mm tt";

    private readonly ILostCustomerService _service;
    private List<LostCustomerDto> _all = new();
    private bool _ready;

    public LostCustomersReportWindow(ILostCustomerService service)
    {
        _service = service;
        InitializeComponent();

        ReasonFilter.Items.Add(new ComboBoxItem { Content = UiText.T("الكل", "All"), Tag = -1 });
        foreach (LostCustomerReason reason in new[]
                 {
                     LostCustomerReason.OutOfStock, LostCustomerReason.ProductNotRegistered, LostCustomerReason.PriceTooHigh,
                     LostCustomerReason.AlternativeRefused, LostCustomerReason.NoPrescription, LostCustomerReason.LongWait, LostCustomerReason.Other
                 })
        {
            // "No prescription" is offered only in medical activities.
            if (reason == LostCustomerReason.NoPrescription
                && !RaccoonWarehouse.Domain.Settings.BusinessProfile.OffersMedicalParties)
                continue;

            ReasonFilter.Items.Add(new ComboBoxItem { Content = LostCustomerCreateWindow.ReasonLabel(reason), Tag = (int)reason });
        }

        TypeFilter.SelectedIndex = 0;
        ReasonFilter.SelectedIndex = 0;
        StatusFilter.SelectedIndex = 0;
        ViewCombo.SelectedIndex = 0;

        // Opens on the last month; the filters re-apply themselves when changed.
        ReportPeriodFilter.Attach(PeriodComboBox, FromDate, ToDate, "Customers.LostCustomers", null, "last-month", includeAll: true);

        Loaded += async (_, _) =>
        {
            try
            {
                var result = await _service.GetAllAsync();
                _all = result.Data ?? new();
            }
            catch (Exception ex)
            {
                _all = new();
                MessageBox.Show(this, UiText.T("تعذر تحميل التقرير: ", "Could not load the report: ") + ex.Message, UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            _ready = true;
            Apply();
        };
    }

    private void Apply_Click(object sender, RoutedEventArgs e) => Apply();
    private void Filter_Changed(object sender, SelectionChangedEventArgs e) { if (_ready) Apply(); }
    private void DateFilter_Changed(object? sender, SelectionChangedEventArgs e) { if (_ready) Apply(); }
    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) { if (_ready) Apply(); }

    private static int SelectedTag(ComboBox box) =>
        int.TryParse((box.SelectedItem as ComboBoxItem)?.Tag?.ToString(), out var value) ? value : -1;

    private bool IsTopProductsView => SelectedTag(ViewCombo) == 1;

    private void Apply()
    {
        var from = FromDate.SelectedDate?.Date;
        var to = FromToEnd(ToDate.SelectedDate);
        var type = SelectedTag(TypeFilter);
        var reason = SelectedTag(ReasonFilter);
        var status = SelectedTag(StatusFilter);
        var search = SearchBox.Text.Trim();

        var rows = _all.Where(x =>
            (!from.HasValue || x.CreatedDate >= from) &&
            (!to.HasValue || x.CreatedDate < to) &&
            (type < 0 || (int)x.Type == type) &&
            (reason < 0 || (int)x.Reason == reason) &&
            (status < 0 || (int)x.Status == status) &&
            (string.IsNullOrWhiteSpace(search) ||
             $"{x.ProductName} {x.CustomerName} {x.CustomerPhone} {x.Message} {x.Notes} {x.CreatedByName}".Contains(search, StringComparison.OrdinalIgnoreCase))).ToList();

        Grid.ItemsSource = rows.Select(x => new ReportRow(x)).ToList();

        // Most-missed products: registered products are grouped by product, the others by the typed name.
        var missing = rows.Where(x => x.Type == LostCustomerType.MissingProduct).ToList();
        var top = missing
            .GroupBy(x => x.ProductId.HasValue ? $"#{x.ProductId}" : (x.ProductName ?? string.Empty).Trim().ToUpperInvariant())
            .Select(g => new TopProductRow(g.ToList()))
            .OrderByDescending(x => x.LostValue)
            .ThenByDescending(x => x.TotalQuantity)
            .ThenByDescending(x => x.Times)
            .ToList();
        TopGrid.ItemsSource = top;

        var topView = IsTopProductsView;
        DetailPanel.Visibility = topView ? Visibility.Collapsed : Visibility.Visible;
        TopPanel.Visibility = topView ? Visibility.Visible : Visibility.Collapsed;

        var most = top.OrderByDescending(x => x.TotalQuantity).FirstOrDefault();
        var reasonBreakdown = string.Join(UiText.T("، ", ", "), rows.GroupBy(x => x.Reason).OrderByDescending(g => g.Count())
            .Select(g => $"{LostCustomerCreateWindow.ReasonLabel(g.Key)}: {g.Count()}"));
        SummaryText.Text =
            $"{UiText.T("إجمالي السجلات", "Records")}: {rows.Count}   |   " +
            $"{UiText.T("المنتجات غير المتوفرة", "Missing products")}: {missing.Count}   |   " +
            $"{UiText.T("إجمالي الكميات", "Total quantity")}: {missing.Sum(x => x.Quantity ?? 0).ToString("0.###", Invariant)}   |   " +
            $"{UiText.T("القيمة التقديرية", "Estimated value")}: {rows.Sum(x => x.LostValue ?? 0).ToString("N3", Invariant)}   |   " +
            $"{UiText.T("الأكثر طلباً", "Most requested")}: {most?.ProductName ?? "—"}\n" +
            $"{UiText.T("التوزيع حسب السبب", "By reason")}: {reasonBreakdown}";
    }

    private static DateTime? FromToEnd(DateTime? to) => to?.Date.AddDays(1);

    private void ExportExcel_Click(object sender, RoutedEventArgs e) => AccountingReportExporter.Show(PreviewAction.Excel, BuildReport, this);
    private void Print_Click(object sender, RoutedEventArgs e) => AccountingReportExporter.Show(PreviewAction.Print, BuildReport, this);

    // Prints / exports the view that is on screen.
    private ReportData BuildReport()
    {
        var topView = IsTopProductsView;
        var report = new ReportData
            {
                Title = topView ? UiText.T("أكثر الأصناف المفقودة", "Most-missed products") : UiText.T("تقرير العملاء المفقودين", "Lost customers report"),
                FileName = topView ? "MostMissedProducts" : "LostCustomers"
            }
            .AddInfo(UiText.T("من تاريخ", "From date"), FromDate.SelectedDate?.ToString("dd/MM/yyyy"))
            .AddInfo(UiText.T("إلى تاريخ", "To date"), ToDate.SelectedDate?.ToString("dd/MM/yyyy"))
            .AddInfo(UiText.T("النوع", "Type"), TypeFilter.Text)
            .AddInfo(UiText.T("السبب", "Reason"), ReasonFilter.Text)
            .AddInfo(UiText.T("حالة المتابعة", "Follow-up status"), StatusFilter.Text)
            .AddInfo(UiText.T("البحث", "Search"), SearchBox.Text)
            .AddInfo(UiText.T("الملخص", "Summary"), SummaryText.Text);

        if (topView)
        {
            report.Sections.Add(ReportSection.Create(
                new[] { "المنتج", "مسجل بالنظام", "عدد مرات الطلب", "إجمالي الكمية", "القيمة التقديرية", "لم يُطلب بعد", "عملاء بهاتف", "آخر طلب" }.Select(UiText.Translate),
                TopGrid.Items.OfType<TopProductRow>().ToList(),
                x => new object?[] { x.ProductName, x.RegisteredLabel, x.Times, x.TotalQuantity, x.LostValue, x.OpenCount, x.WithPhone, x.LastDate.ToString(DateFormat, DateCulture) }));
            return report;
        }

        report.Sections.Add(ReportSection.Create(
            new[] { "التاريخ", "الحالة", "النوع", "السبب", "المنتج", "الكمية", "القيمة", "العميل", "الهاتف", "تفاصيل السبب", "الملاحظات", "الموظف" }.Select(UiText.Translate),
            Grid.Items.OfType<ReportRow>().ToList(),
            x => new object?[] { x.CreatedDate.ToString(DateFormat, DateCulture), x.StatusLabel, x.TypeLabel, x.ReasonLabel, x.ProductName, x.Quantity, x.LostValue, x.CustomerName, x.CustomerPhone, x.Message, x.Notes, x.CreatedByName }));
        return report;
    }

    private sealed class ReportRow
    {
        private readonly LostCustomerDto D;
        public ReportRow(LostCustomerDto d) => D = d;
        public bool IsMissingProduct => D.Type == LostCustomerType.MissingProduct;
        public LostCustomerStatus Status => D.Status;
        public string StatusLabel => LostCustomersWindow.StatusLabel(D.Status);
        public string TypeLabel => IsMissingProduct ? UiText.T("منتج غير متوفر", "Missing product") : UiText.T("سبب آخر", "Other reason");
        public string ReasonLabel => LostCustomerCreateWindow.ReasonLabel(D.Reason);
        public string? ProductName => D.ProductName;
        public decimal? Quantity => D.Quantity;
        public decimal? LostValue => D.LostValue;
        public string? CustomerName => D.CustomerName;
        public string? CustomerPhone => D.CustomerPhone;
        public string? Message => D.Message;
        public string? Notes => D.Notes;
        public string CreatedByName => D.CreatedByName;
        public DateTime CreatedDate => D.CreatedDate;
    }

    private sealed class TopProductRow
    {
        public TopProductRow(List<LostCustomerDto> records)
        {
            var latest = records.OrderByDescending(x => x.CreatedDate).First();
            ProductName = latest.ProductName ?? string.Empty;
            IsRegistered = records.Any(x => x.ProductId.HasValue);
            Times = records.Count;
            TotalQuantity = records.Sum(x => x.Quantity ?? 0);
            LostValue = records.Sum(x => x.LostValue ?? 0);
            OpenCount = records.Count(x => x.Status == LostCustomerStatus.New);
            WithPhone = records.Count(x => !string.IsNullOrWhiteSpace(x.CustomerPhone) && x.Status != LostCustomerStatus.Closed);
            LastDate = latest.CreatedDate;
        }
        public string ProductName { get; }
        public bool IsRegistered { get; }
        public string RegisteredLabel => IsRegistered ? UiText.T("نعم", "Yes") : UiText.T("لا", "No");
        public int Times { get; }
        public decimal TotalQuantity { get; }
        public decimal LostValue { get; }
        /// <summary>Records still new (not ordered yet).</summary>
        public int OpenCount { get; }
        /// <summary>Open records that have a phone number to call back.</summary>
        public int WithPhone { get; }
        public DateTime LastDate { get; }
    }
}
