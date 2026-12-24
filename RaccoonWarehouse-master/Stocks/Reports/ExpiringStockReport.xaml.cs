using RaccoonWarehouse.Application.Service.Stocks;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Reports.Stocks.Dtos;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Helpers;
using ClosedXML.Excel;
using Microsoft.Win32;
using Microsoft.Extensions.DependencyInjection;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using RaccoonWarehouse.Helpers.Printing;
using RaccoonWarehouse.Helpers.Reports;

namespace RaccoonWarehouse.Stocks.Reports
{
    public partial class ExpiringStockReport : Window
    {
        private readonly IStockReportService _reports;
        private readonly IUserService _users;
        private readonly IServiceProvider _serviceProvider;
        private bool _isReady;
        private RaccoonWarehouse.Helpers.ReportBarcodeFilter? _barcodeFilter;
        private RaccoonWarehouse.Helpers.ReportBarcodeFilter BarcodeFilter => _barcodeFilter ??= new RaccoonWarehouse.Helpers.ReportBarcodeFilter(_reports);
        private List<ExpiringStockRowDto> _allRows = new();
        public ExpiringStockReport(IStockReportService reports, IUserService users, IServiceProvider serviceProvider)
        {
            
            InitializeComponent(); _reports = reports; _users = users; _serviceProvider = serviceProvider; SupplierComboBoxSearch.Attach(SupplierComboBox); UiText.ApplyWindow(this); Loaded += LoadedAsync;
        }
        private async void LoadedAsync(object sender, RoutedEventArgs e)
        {
            var suppliers = (await _users.GetAllAsync()).Data?.Where(x => x.Role == UserRole.Supplier).OrderBy(x => x.Name).ToList() ?? new();
            suppliers.Insert(0, new RaccoonWarehouse.Domain.Users.DTOs.UserReadDto { Id = 0, Name = UiText.T("كل الموردين", "All suppliers") });
            SupplierComboBoxSearch.SetItems(SupplierComboBox, suppliers); SupplierComboBox.SelectedIndex = 0;
            _isReady = true;
            await LoadAsync();
        }
        private async Task LoadAsync()
        {
            var days = ((DaysComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() is string value && int.TryParse(value, out var parsed)) ? parsed : 90;
            var supplier = SupplierComboBox.SelectedItem is RaccoonWarehouse.Domain.Users.DTOs.UserReadDto selectedSupplier && selectedSupplier.Id > 0
                ? selectedSupplier.Id
                : SupplierComboBox.SelectedValue is int id && id > 0 ? id : (int?)null;
            _allRows = await _reports.GetExpiringStockAsync(days, supplier);
            ApplyLocalFilters();
        }

        // Product name / barcode filters run on the loaded rows (no extra DB call).
        private void ApplyLocalFilters()
        {
            var name = ProductNameTextBox.Text.Trim();
            var barcode = BarcodeTextBox.Text.Trim();
            BarcodeFilter.EnsureCurrent(barcode, ApplyLocalFilters);
            var nameParts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);

            var rows = _allRows.Where(row =>
                    (nameParts.Length == 0 || nameParts.All(part => (row.ProductName ?? string.Empty).Contains(part, StringComparison.CurrentCultureIgnoreCase)))
                    && BarcodeFilter.Matches(barcode, row.ProductId, row.ITEMCODE))
                .ToList();

            ResultsGrid.ItemsSource = rows;
            TotalCostText.Text = rows.Sum(x => x.TotalCost).ToString("#,##0.000", System.Globalization.CultureInfo.InvariantCulture);
            CountText.Text = rows.Count.ToString();
        }

        private void LocalFilter_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isReady)
                ApplyLocalFilters();
        }

        private async void DaysComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isReady)
                await LoadAsync();
        }
        private async void SupplierComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isReady || e.AddedItems.Count == 0)
                return;

            await LoadAsync();
        }
        private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();
        private async void OpenAdjustment_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { DataContext: ExpiringStockRowDto row })
                return;

            var window = _serviceProvider.GetRequiredService<RaccoonWarehouse.Stocks.StockAdjustmentWindow>();
            window.InitialProductId = row.ProductId;
            window.Owner = this;
            window.ShowDialog();

            if (window.SavedSuccessfully)
                await LoadAsync();
        }

        private void ExportExcel_Click(object sender, RoutedEventArgs e)
            => AccountingReportExporter.Show(PreviewAction.Excel, BuildReport, this);

        private ReportData BuildReport()
        {
            var rows = ResultsGrid.Items.OfType<ExpiringStockRowDto>().ToList();
            var report = new ReportData { Title = UiText.T("المخزون قريب الانتهاء", "Expiring and Near-Expiry Stock"), FileName = "ExpiringStock" }
                .AddInfo(UiText.T("الأيام القادمة", "Days ahead"), DaysComboBox.Text)
                .AddInfo(UiText.T("المورد", "Supplier"), SupplierComboBox.Text)
                .AddInfo(UiText.T("عدد الصفوف", "Rows"), rows.Count.ToString());
            var headers = new[]
            {
                UiText.T("الباركود", "Barcode"), UiText.T("الصنف", "Product"), UiText.T("المورد", "Supplier"),
                UiText.T("الوحدة", "Unit"), UiText.T("الكمية المتبقية", "Remaining quantity"), UiText.T("تكلفة الشراء", "Purchase cost"),
                UiText.T("إجمالي التكلفة", "Total cost"), UiText.T("تاريخ الانتهاء", "Expiry date"), UiText.T("الأيام المتبقية", "Days remaining")
            };
            report.Sections.Add(ReportSection.Create(headers, rows, x => new object?[]
            {
                x.ITEMCODE, x.ProductName, x.SupplierName, x.UnitName, x.RemainingQuantity, x.PurchasePrice, x.TotalCost, x.ExpiryDate, x.DaysRemaining
            }));
            return report;
        }
        private void Back_Click(object sender, RoutedEventArgs e) => Close();
    }
}
