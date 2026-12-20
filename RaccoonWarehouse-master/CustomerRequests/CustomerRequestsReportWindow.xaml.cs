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
    public CustomerRequestsReportWindow(ICustomerRequestService service) { _service = service; InitializeComponent(); _isInitialized = true; Loaded += async (_, _) => { var result = await _service.GetAllAsync(); _all = result.Data ?? new(); ApplyFilter(); }; }
    private void ApplyFilter() { if (!_isInitialized || ReportGrid is null) return; var text = SearchText?.Text?.Trim() ?? ""; var tag = (StatusFilter?.SelectedItem as ComboBoxItem)?.Tag?.ToString(); int.TryParse(tag, out var status); ReportGrid.ItemsSource = _all.Where(x => (string.IsNullOrWhiteSpace(text) || x.RequestNumber.Contains(text, StringComparison.CurrentCultureIgnoreCase) || x.CustomerName.Contains(text, StringComparison.CurrentCultureIgnoreCase) || (x.CustomerPhone?.Contains(text, StringComparison.CurrentCultureIgnoreCase) ?? false)) && (status < 0 || (int)x.Status == status)).ToList(); }
    private void SearchText_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();
    private void Filter_Changed(object sender, SelectionChangedEventArgs e) => ApplyFilter();
    private void Print_Click(object sender, RoutedEventArgs e) => AccountingReportExporter.Show(PreviewAction.Print, BuildReport, this);
    private void ExportExcel_Click(object sender, RoutedEventArgs e) => AccountingReportExporter.Show(PreviewAction.Excel, BuildReport, this);

    private ReportData BuildReport()
    {
        var rows = ReportGrid.Items.OfType<CustomerRequestDto>().ToList();
        var report = new ReportData { Title = UiText.T("تقرير طلبات العملاء", "Customer requests report"), FileName = "CustomerRequests" }
            .AddInfo(UiText.T("البحث", "Search"), SearchText.Text)
            .AddInfo(UiText.T("الحالة", "Status"), StatusFilter.Text)
            .AddInfo(UiText.T("عدد الطلبات", "Requests"), rows.Count.ToString());
        report.Sections.Add(ReportSection.Create(
            new[] { "رقم الطلب", "العميل", "الهاتف", "الإجمالي", "الدفع", "الحالة", "الاستلام", "المبيعات", "ملاحظات" }.Select(UiText.Translate),
            rows,
            x => new object?[] { x.RequestNumber, x.CustomerName, x.CustomerPhone, x.TotalAmount, x.PaymentStatus, x.StatusText, x.ReceivingStatusText, x.SalesStatusText, x.Notes }));
        return report;
    }
}
