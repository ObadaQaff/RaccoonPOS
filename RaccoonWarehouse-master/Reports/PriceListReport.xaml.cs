using RaccoonWarehouse.Application.Service.Stocks;
using RaccoonWarehouse.Domain.Reports.Stocks.Dtos;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using RaccoonWarehouse.Products;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using RaccoonWarehouse.Helpers.Reports;

namespace RaccoonWarehouse.Reports
{
    public partial class PriceListReport : Window
    {
        private readonly IStockReportService _stockReportService;
        private RaccoonWarehouse.Helpers.ReportBarcodeFilter? _barcodeFilter;
        private RaccoonWarehouse.Helpers.ReportBarcodeFilter BarcodeFilter => _barcodeFilter ??= new RaccoonWarehouse.Helpers.ReportBarcodeFilter(_stockReportService);
        private List<PriceListRowDto> _rows = new();

        public PriceListReport(IStockReportService stockReportService, RaccoonWarehouse.Core.Permissions.IPermissionService permissions)
        {
            
            InitializeComponent();
            _stockReportService = stockReportService;
            UiText.ApplyWindow(this);
            if (!permissions.Can("Inventory.Products.Cost", RaccoonWarehouse.Domain.Enums.PermissionOperation.View))
                PurchasePriceColumn.Visibility = Visibility.Collapsed;
            Loaded += PriceListReport_Loaded;
        }

        private async void PriceListReport_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                _rows = await _stockReportService.GetPriceListAsync();
                ApplyRows(_rows);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("خطأ", "Error")}: {ex.Message}");
            }
        }

        private void ApplyRows(List<PriceListRowDto> rows)
        {
            PriceListGrid.ItemsSource = rows;
            TotalItemsText.Text = rows.Count.ToString();
            TotalProductsText.Text = rows.Select(x => x.ProductId).Distinct().Count().ToString();
        }

        private void PriceListGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (PriceListGrid.SelectedItem is PriceListRowDto row && row.ProductId > 0)
                WindowManager.ShowDialog<UpdateProduct>(WindowSizeType.MediumRectangle, window => window.Initialize(row.ProductId));
        }

        private void ExportBtn_Click(object sender, RoutedEventArgs e) => AccountingReportExporter.Run(sender, BuildReport, this);

        private ReportData BuildReport()
            => new ReportData { Title = UiText.T("قائمة الأسعار", "Price list"), FileName = "PriceList" }
                .AddInfo(UiText.T("البحث", "Search"), SearchTextBox.Text)
                .AddInfo(UiText.T("الباركود", "Barcode"), BarcodeTextBox.Text)
                .AddInfo(UiText.T("الوحدة", "Unit"), UnitTextBox.Text)
                .AddInfo(UiText.T("عدد الأسطر", "Rows"), TotalItemsText.Text)
                .AddInfo(UiText.T("عدد الأصناف", "Products"), TotalProductsText.Text)
                .AddSection(AccountingReportExporter.FromDataGrid(PriceListGrid));

        private void BackBtn_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void GenerateReportBtn_Click(object sender, RoutedEventArgs e)
        {
            ApplyLocalFilters();
        }

        private void LocalFilter_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            if (IsLoaded)
                ApplyLocalFilters();
        }

        // Product name / barcode / unit filters run on the loaded rows (no extra DB call).
        private void ApplyLocalFilters()
        {
            var nameParts = (SearchTextBox.Text ?? string.Empty).Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var barcode = (BarcodeTextBox.Text ?? string.Empty).Trim();
            BarcodeFilter.EnsureCurrent(barcode, ApplyLocalFilters);
            var unit = (UnitTextBox.Text ?? string.Empty).Trim();

            var rows = _rows.Where(x =>
                    (nameParts.Length == 0 || nameParts.All(part => (x.ItemName ?? string.Empty).Contains(part, StringComparison.CurrentCultureIgnoreCase)))
                    && BarcodeFilter.Matches(barcode, x.ProductId, x.ItemID, x.Barcode)
                    && (unit.Length == 0 || (x.UnitName ?? string.Empty).Contains(unit, StringComparison.CurrentCultureIgnoreCase)))
                .ToList();

            ApplyRows(rows);
        }
    }
}
