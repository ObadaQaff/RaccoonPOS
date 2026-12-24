using RaccoonWarehouse.Application.Service.CustomerRequests;
using RaccoonWarehouse.Domain.CustomerRequests;
using ClosedXML.Excel;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Helpers.Printing;
using RaccoonWarehouse.Helpers.Reports;

namespace RaccoonWarehouse.CustomerRequests;

public partial class CustomerRequestsReportWindow : Window
{
    private readonly ICustomerRequestService _service;
    private List<CustomerRequestDto> _all = new();
    private bool _isInitialized;
    public CustomerRequestsReportWindow(ICustomerRequestService service)
    {
        _service = service;
        InitializeComponent();
        _isInitialized = true;
        // Opens on the last month; the date pickers re-apply the filter themselves.
        ReportPeriodFilter.Attach(PeriodComboBox, FromDate, ToDate, "Customers.CustomerRequests", null, "last-month", includeAll: true);
        Loaded += async (_, _) => await LoadAsync();
    }

    // "Show report": reads the requests again, so changes made since the window opened appear.
    private async void Show_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private async Task LoadAsync()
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
        ApplyFilter();
    }

    private static int SelectedTag(ComboBox? box) =>
        int.TryParse((box?.SelectedItem as ComboBoxItem)?.Tag?.ToString(), out var value) ? value : -1;

    private static int PaymentState(CustomerRequestDto x) =>
        x.PaidAmount <= 0 ? 0 : x.PaidAmount >= x.TotalAmount ? 2 : 1;

    private void ApplyFilter()
    {
        if (!_isInitialized || ReportGrid is null) return;
        var text = SearchText?.Text?.Trim() ?? "";
        var status = SelectedTag(StatusFilter);
        var payment = SelectedTag(PaymentFilter);
        var from = FromDate?.SelectedDate?.Date;
        var to = ToDate?.SelectedDate?.Date.AddDays(1);
        var rows = _all.Where(x =>
            (!from.HasValue || x.CreatedDate >= from.Value) &&
            (!to.HasValue || x.CreatedDate < to.Value) &&
            (string.IsNullOrWhiteSpace(text) ||
             x.RequestNumber.Contains(text, StringComparison.CurrentCultureIgnoreCase) ||
             x.CustomerName.Contains(text, StringComparison.CurrentCultureIgnoreCase) ||
             (x.CustomerPhone?.Contains(text, StringComparison.CurrentCultureIgnoreCase) ?? false)) &&
            (status < 0 || (int)x.Status == status) &&
            (payment < 0 || PaymentState(x) == payment)).ToList();
        ReportGrid.ItemsSource = rows;

        // Cancelled requests are listed but left out of the money totals.
        var active = rows.Where(x => x.Status != CustomerRequestStatus.Cancelled).ToList();
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        RowCountText.Text = rows.Count.ToString();
        TotalAmountText.Text = active.Sum(x => x.TotalAmount).ToString("N3", invariant);
        PaidAmountText.Text = active.Sum(x => x.PaidAmount).ToString("N3", invariant);
        RemainingAmountText.Text = active.Sum(x => Math.Max(0m, x.TotalAmount - x.PaidAmount)).ToString("N3", invariant);
    }
    private void DateFilter_Changed(object? sender, SelectionChangedEventArgs e) => ApplyFilter();
    private void SearchText_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();
    private void Filter_Changed(object sender, SelectionChangedEventArgs e) => ApplyFilter();
    private void Print_Click(object sender, RoutedEventArgs e) => AccountingReportExporter.Show(PreviewAction.Print, BuildReport, this);
    private void ExportExcel_Click(object sender, RoutedEventArgs e) => AccountingReportExporter.Show(PreviewAction.Excel, BuildReport, this);

    private ReportData BuildReport()
    {
        var rows = ReportGrid.Items.OfType<CustomerRequestDto>().ToList();
        var report = new ReportData { Title = UiText.T("تقرير طلبات العملاء", "Customer requests report"), FileName = "CustomerRequests" }
            .AddInfo(UiText.T("من تاريخ", "From date"), FromDate.SelectedDate?.ToString("dd/MM/yyyy"))
            .AddInfo(UiText.T("إلى تاريخ", "To date"), ToDate.SelectedDate?.ToString("dd/MM/yyyy"))
            .AddInfo(UiText.T("البحث", "Search"), SearchText.Text)
            .AddInfo(UiText.T("الحالة", "Status"), StatusFilter.Text)
            .AddInfo(UiText.T("الدفع", "Payment"), PaymentFilter.Text)
            .AddInfo(UiText.T("عدد الطلبات", "Requests"), rows.Count.ToString());
        report.Sections.Add(ReportSection.Create(
            new[] { "رقم الطلب", "التاريخ", "العميل", "الهاتف", "الإجمالي", "المدفوع", "الدفع", "الحالة", "الاستلام", "المبيعات", "ملاحظات" }.Select(UiText.Translate),
            rows,
            x => new object?[] { x.RequestNumber, x.CreatedDate.ToString("dd/MM/yyyy hh:mm tt", System.Globalization.CultureInfo.GetCultureInfo("en-US")), x.CustomerName, x.CustomerPhone, x.TotalAmount, x.PaidAmount, x.PaymentStatus, x.StatusText, x.ReceivingStatusText, x.SalesStatusText, x.Notes }));
        return report;
    }
}
