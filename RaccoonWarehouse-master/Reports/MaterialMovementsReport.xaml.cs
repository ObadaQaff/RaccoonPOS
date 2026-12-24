using RaccoonWarehouse.Application.Service.Stocks;
using RaccoonWarehouse.Domain.Reports.Stocks.Dtos;
using RaccoonWarehouse.Helpers.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using RaccoonWarehouse.Helpers.Reports;

namespace RaccoonWarehouse.Reports
{
    public partial class MaterialMovementsReport : Window
    {
        private readonly IStockReportService _stockReportService;
        private RaccoonWarehouse.Helpers.ReportBarcodeFilter? _barcodeFilter;
        private RaccoonWarehouse.Helpers.ReportBarcodeFilter BarcodeFilter => _barcodeFilter ??= new RaccoonWarehouse.Helpers.ReportBarcodeFilter(_stockReportService);
        private List<StockAdjustmentRowDto> _allRows = new();
        private bool _isReady;

        public MaterialMovementsReport(IStockReportService stockReportService)
        {

            InitializeComponent();
            _stockReportService = stockReportService;
            UiText.ApplyWindow(this);
            FromDatePicker.SelectedDate = DateTime.Today;
            ToDatePicker.SelectedDate = DateTime.Today;
            _isReady = true;
        }

        private void ExportBtn_Click(object sender, RoutedEventArgs e) => AccountingReportExporter.Run(sender, BuildReport, this);

        private ReportData BuildReport()
            => new ReportData { Title = UiText.T("التسويات المخزنية", "Material movements"), FileName = "MaterialMovements" }
                .AddInfo(UiText.T("من تاريخ", "From date"), FromDatePicker.SelectedDate?.ToString("dd/MM/yyyy"))
                .AddInfo(UiText.T("إلى تاريخ", "To date"), ToDatePicker.SelectedDate?.ToString("dd/MM/yyyy"))
                .AddInfo(UiText.T("نوع التسوية", "Adjustment type"), AdjustmentTypeComboBox.Text)
                .AddInfo(UiText.T("اسم الصنف", "Product name"), ProductNameTextBox.Text)
                .AddInfo(UiText.T("الباركود", "Barcode"), BarcodeTextBox.Text)
                .AddInfo(UiText.T("عدد التسويات", "Adjustments"), AdjustmentCountTextBlock.Text)
                .AddSection(AccountingReportExporter.FromDataGrid(MaterialMovementsGrid));

        private void BackBtn_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private async void GenerateReportBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var from = FromDatePicker.SelectedDate?.Date;
                var to = ToDatePicker.SelectedDate?.Date.AddDays(1).AddTicks(-1);
                _allRows = await _stockReportService.GetStockAdjustmentsAsync(from, to);
                ApplyLocalFilters();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("خطأ", "Error")}: {ex.Message}");
            }
        }

        // Type / product name / barcode filters run on the loaded rows (no extra DB call).
        private void ApplyLocalFilters()
        {
            var type = (AdjustmentTypeComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? string.Empty;
            var nameParts = ProductNameTextBox.Text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var barcode = BarcodeTextBox.Text.Trim();
            BarcodeFilter.EnsureCurrent(barcode, ApplyLocalFilters);

            var rows = _allRows.Where(row =>
                    (type.Length == 0 || string.Equals(row.AdjustmentType, type, StringComparison.OrdinalIgnoreCase))
                    && (nameParts.Length == 0 || nameParts.All(part => (row.ProductName ?? string.Empty).Contains(part, StringComparison.CurrentCultureIgnoreCase)))
                    && BarcodeFilter.Matches(barcode, row.ProductId, row.ITEMCODE))
                .ToList();

            MaterialMovementsGrid.ItemsSource = rows;
            AdjustmentCountTextBlock.Text = rows.Count.ToString();
        }

        private void LocalFilter_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isReady)
                ApplyLocalFilters();
        }

        private void AdjustmentTypeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isReady)
                ApplyLocalFilters();
        }
    }
}
