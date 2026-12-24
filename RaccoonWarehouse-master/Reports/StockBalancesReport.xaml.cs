using RaccoonWarehouse.Application.Service.Stocks;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Reports.Stocks.Dtos;
using RaccoonWarehouse.Helpers.Localization;
using ClosedXML.Excel;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using RaccoonWarehouse.Helpers.Printing;
using RaccoonWarehouse.Helpers.Reports;

namespace RaccoonWarehouse.Reports
{
    public partial class StockBalancesReport : Window
    {
        private readonly IStockReportService _stockReportService;
        private readonly IUserService _userService;
        private RaccoonWarehouse.Helpers.ReportBarcodeFilter? _barcodeFilter;
        private RaccoonWarehouse.Helpers.ReportBarcodeFilter BarcodeFilter => _barcodeFilter ??= new RaccoonWarehouse.Helpers.ReportBarcodeFilter(_stockReportService);
        private List<StockVarianceRowDto> _allRows = new();
        private bool _isReady;

        public StockBalancesReport(IStockReportService stockReportService, IUserService userService)
        {
            
            InitializeComponent();
            _stockReportService = stockReportService;
            _userService = userService;
            UiText.ApplyWindow(this);
            Loaded += StockBalancesReport_Loaded;
        }

        private async void StockBalancesReport_Loaded(object sender, RoutedEventArgs e)
        {
            await LoadSuppliersAsync();
            await LoadReportAsync();
            _isReady = true;
        }

        private async System.Threading.Tasks.Task LoadSuppliersAsync()
        {
            var users = (await _userService.GetAllAsync()).Data ?? new();
            var suppliers = users.Where(x => x.Role == UserRole.Supplier).OrderBy(x => x.Name).ToList();
            suppliers.Insert(0, new RaccoonWarehouse.Domain.Users.DTOs.UserReadDto { Id = 0, Name = UiText.T("الكل", "All suppliers") });
            SupplierFilter.ItemsSource = suppliers;
            SupplierFilter.SelectedIndex = 0;
        }

        private async System.Threading.Tasks.Task LoadReportAsync()
        {
            try
            {
                _allRows = await _stockReportService.GetStockVarianceAsync();
                ApplyFilters();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("خطأ", "Error")}: {ex.Message}");
            }
        }

        private void ApplyFilters()
        {
            var search = SearchTextBox?.Text?.Trim();
            BarcodeFilter.EnsureCurrent(search, ApplyFilters);
            var selectedSupplierId = SupplierFilter?.SelectedValue is int supplierId && supplierId > 0 ? supplierId : (int?)null;
            var hasQuantity = decimal.TryParse(QuantityFilterText?.Text?.Trim(), out var quantity);
            var comparison = (QuantityComparison?.SelectedItem as ComboBoxItem)?.Tag?.ToString();

            var rows = _allRows.Where(row =>
                (string.IsNullOrWhiteSpace(search)
                    || (row.ProductName?.Contains(search, StringComparison.CurrentCultureIgnoreCase) ?? false)
                    || BarcodeFilter.Matches(search, row.ProductId, row.ITEMCODE))
                && (!selectedSupplierId.HasValue || row.SupplierId == selectedSupplierId.Value)
                && (!hasQuantity || comparison == "all"
                    || comparison == "gt" && row.CurrentQuantity > quantity
                    || comparison == "lt" && row.CurrentQuantity < quantity
                    || comparison == "eq" && row.CurrentQuantity == quantity))
                .ToList();

            StockBalancesGrid.ItemsSource = rows;
            VarianceCountTextBlock.Text = rows.Count(x => x.VarianceQuantity != 0).ToString();
            DisplayedQuantityTotalTextBlock.Text = rows.Sum(x => x.CurrentQuantity).ToString("N2");
        }

        private void Filter_Changed(object sender, RoutedEventArgs e)
        {
            if (_isReady) ApplyFilters();
        }

        private void ExportExcel_Click(object sender, RoutedEventArgs e)
            => AccountingReportExporter.Show(PreviewAction.Excel, BuildReport, this);

        private ReportData BuildReport()
        {
            var rows = StockBalancesGrid.Items.OfType<StockVarianceRowDto>().ToList();
            var quantityFilter = string.IsNullOrWhiteSpace(QuantityFilterText.Text) ? null : $"{QuantityComparison.Text} {QuantityFilterText.Text.Trim()}";
            var report = new ReportData { Title = UiText.T("تقرير الجرد والفرق", "Stock Balance Report"), FileName = "StockBalances" }
                .AddInfo(UiText.T("البحث", "Search"), SearchTextBox.Text)
                .AddInfo(UiText.T("المورد", "Supplier"), SupplierFilter.Text)
                .AddInfo(UiText.T("فلتر الكمية", "Quantity filter"), quantityFilter)
                .AddInfo(UiText.T("أصناف فيها فرق", "Items with variance"), VarianceCountTextBlock.Text)
                .AddInfo(UiText.T("إجمالي الكميات المعروضة", "Displayed quantity total"), DisplayedQuantityTotalTextBlock.Text);
            var headers = new[]
            {
                UiText.T("كود الصنف", "Product code"), UiText.T("اسم الصنف", "Product name"),
                UiText.T("المورد", "Supplier"), UiText.T("الوحدة", "Unit"),
                UiText.T("الرصيد الحالي", "Current quantity"), UiText.T("الحد الأدنى", "Minimum"),
                UiText.T("الفرق", "Difference"), UiText.T("الحالة", "Status")
            };
            report.Sections.Add(ReportSection.Create(headers, rows, x => new object?[]
            {
                x.ITEMCODE, x.ProductName, x.SupplierName, x.UnitName, x.CurrentQuantity, x.MinimumQuantity, x.VarianceQuantity, x.StatusText
            }));
            return report;
        }

        private void BackBtn_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private async void GenerateReportBtn_Click(object sender, RoutedEventArgs e)
        {
            await LoadReportAsync();
        }
    }
}
