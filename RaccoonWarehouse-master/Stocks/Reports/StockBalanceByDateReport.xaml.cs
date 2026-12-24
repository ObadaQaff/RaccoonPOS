using ClosedXML.Excel;
using Microsoft.Win32;
using RaccoonWarehouse.Application.Service.Stocks;
using RaccoonWarehouse.Domain.Reports.Stocks.Dtos;
using RaccoonWarehouse.Helpers.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using RaccoonWarehouse.Helpers.Printing;
using RaccoonWarehouse.Helpers.Reports;

namespace RaccoonWarehouse.Stocks.Reports
{
    public partial class StockBalanceByDateReport : Window
    {
        private readonly IStockReportService _stockReportService;
        private RaccoonWarehouse.Helpers.ReportBarcodeFilter? _barcodeFilter;
        private RaccoonWarehouse.Helpers.ReportBarcodeFilter BarcodeFilter => _barcodeFilter ??= new RaccoonWarehouse.Helpers.ReportBarcodeFilter(_stockReportService);
        private List<StockBalanceByDateDto> _allRows = new();
        private List<StockBalanceByDateDto> _visibleRows = new();
        private DateTime? _loadedDate;
        private bool _isLoading;

        private sealed record SupplierOption(int? Id, string Name);

        public StockBalanceByDateReport(IStockReportService stockReportService)
        {
            
            InitializeComponent();
            _stockReportService = stockReportService;
            UiText.ApplyWindow(this);

            BalanceDatePicker.SelectedDate = DateTime.Today;
            QuantityFilterComboBox.SelectedIndex = 0;
            SupplierFilterComboBox.ItemsSource = new[] { new SupplierOption(null, UiText.T("الكل", "All")) };
            SupplierFilterComboBox.SelectedIndex = 0;
            UpdateDisplayedRows();
        }

        private async void GenerateBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isLoading)
                return;

            if (BalanceDatePicker.SelectedDate is not DateTime date)
            {
                MessageBox.Show(UiText.T("اختر تاريخاً أولاً.", "Please choose a date first."),
                    UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _isLoading = true;
            GenerateButton.IsEnabled = false;
            ExportExcelButton.IsEnabled = false;
            var includeInvoices = IncludeInvoicesCheckBox.IsChecked == true;
            try
            {
                var rows = await _stockReportService.GetStockBalanceByDateAsync(
                    date.Date, includeInvoices: includeInvoices);
                if (BalanceDatePicker.SelectedDate?.Date != date.Date ||
                    (IncludeInvoicesCheckBox.IsChecked == true) != includeInvoices)
                {
                    InvalidateReport();
                    return;
                }

                foreach (var row in rows)
                    row.StatusText = UiText.Translate(row.StatusText);
                _allRows = rows;
                _loadedDate = date.Date;

                var suppliers = new List<SupplierOption>
                {
                    new(null, UiText.T("الكل", "All"))
                };
                suppliers.AddRange(rows.Where(row => row.SupplierId.HasValue)
                    .GroupBy(row => row.SupplierId!.Value)
                    .Select(group => new SupplierOption(group.Key,
                        group.Select(row => row.SupplierName).FirstOrDefault(name => !string.IsNullOrWhiteSpace(name))
                        ?? $"#{group.Key}"))
                    .OrderBy(option => option.Name));

                var previousSupplier = (SupplierFilterComboBox.SelectedItem as SupplierOption)?.Id;
                SupplierFilterComboBox.ItemsSource = suppliers;
                SupplierFilterComboBox.SelectedItem = suppliers.FirstOrDefault(option => option.Id == previousSupplier)
                    ?? suppliers[0];
                ApplyFilters();
            }
            catch (Exception ex)
            {
                InvalidateReport();
                MessageBox.Show($"{UiText.T("خطأ", "Error")}: {ex.Message}",
                    UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _isLoading = false;
                GenerateButton.IsEnabled = true;
                ExportExcelButton.IsEnabled = _loadedDate.HasValue && _visibleRows.Count > 0;
            }
        }

        private void Filter_Changed(object sender, RoutedEventArgs e) => ApplyFilters();

        private void BalanceDatePicker_SelectedDateChanged(object sender, SelectionChangedEventArgs e) => InvalidateReport();

        private void IncludeInvoices_Changed(object sender, RoutedEventArgs e) => InvalidateReport();

        private void InvalidateReport()
        {
            if (StockBalanceGrid == null || ExportExcelButton == null)
                return;

            _loadedDate = null;
            _allRows.Clear();
            _visibleRows.Clear();
            UpdateDisplayedRows();
        }

        private void ApplyFilters()
        {
            if (StockBalanceGrid == null)
                return;

            if (!_loadedDate.HasValue)
            {
                _visibleRows = new List<StockBalanceByDateDto>();
                UpdateDisplayedRows();
                return;
            }

            var search = SearchTextBox?.Text.Trim() ?? string.Empty;
            BarcodeFilter.EnsureCurrent(search, ApplyFilters);
            var supplierId = (SupplierFilterComboBox?.SelectedItem as SupplierOption)?.Id;
            var quantityKey = (QuantityFilterComboBox?.SelectedItem as ComboBoxItem)?.Tag as string ?? "all";

            _visibleRows = _allRows.Where(row =>
                    (search.Length == 0
                        || (row.ProductName?.Contains(search, StringComparison.CurrentCultureIgnoreCase) ?? false)
                        || BarcodeFilter.Matches(search, row.ProductId, row.ITEMCODE))
                    && (!supplierId.HasValue || row.SupplierId == supplierId.Value)
                    && (quantityKey switch
                    {
                        "low" => row.MinimumQuantity > 0 && row.Quantity <= row.MinimumQuantity,
                        "positive" => row.Quantity > 0,
                        "zero" => row.Quantity == 0,
                        "negative" => row.Quantity < 0,
                        _ => true
                    }))
                .ToList();
            UpdateDisplayedRows();
        }

        private void UpdateDisplayedRows()
        {
            StockBalanceGrid.ItemsSource = _visibleRows;
            RowsCountText.Text = UiText.T($"الصفوف المعروضة: {_visibleRows.Count}",
                $"Rows displayed: {_visibleRows.Count}");
            ExportExcelButton.IsEnabled = _loadedDate.HasValue && _visibleRows.Count > 0 && !_isLoading;
        }

        private void ExportExcel_Click(object sender, RoutedEventArgs e)
        {
            if (!_loadedDate.HasValue || _visibleRows.Count == 0)
                return;
            AccountingReportExporter.Show(PreviewAction.Excel, BuildReport, this);
        }

        private ReportData BuildReport()
        {
            var report = new ReportData { Title = UiText.T("أرصدة المخزون بتاريخ", "Stock Balances By Date"), FileName = $"StockBalance_{_loadedDate:yyyyMMdd}" }
                .AddInfo(UiText.T("التاريخ", "Date"), _loadedDate?.ToString("dd/MM/yyyy"))
                .AddInfo(UiText.T("البحث", "Search"), SearchTextBox.Text)
                .AddInfo(UiText.T("المورد", "Supplier"), (SupplierFilterComboBox.SelectedItem as SupplierOption)?.Name);
            var headers = new[]
            {
                UiText.T("كود الصنف", "Product code"), UiText.T("اسم الصنف", "Product name"),
                UiText.T("المورد", "Supplier"), UiText.T("الوحدة", "Unit"),
                UiText.T("الكمية", "Quantity"), UiText.T("أقرب انتهاء", "Nearest expiry"),
                UiText.T("الحد الأدنى", "Minimum quantity"), UiText.T("الحالة", "Status")
            };
            report.Sections.Add(ReportSection.Create(headers, _visibleRows, item => new object?[]
            {
                item.ITEMCODE, item.ProductName, item.SupplierName, item.UnitName, item.Quantity,
                item.NearestExpiryDate, item.MinimumQuantity, UiText.Translate(item.StatusText)
            }));
            return report;
        }

        private void BackBtn_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
