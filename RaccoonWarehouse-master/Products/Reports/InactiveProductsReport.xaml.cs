using RaccoonWarehouse.Application.Service.Stocks;
using RaccoonWarehouse.Domain.Stock.DTOs;
using RaccoonWarehouse.Domain.Stock.Filters;
using RaccoonWarehouse.Helpers.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using RaccoonWarehouse.Helpers.Reports;

namespace RaccoonWarehouse.Products.Reports
{
    public partial class InactiveProductsReport : Window
    {
        private readonly IStockReportService _reportService;
        private RaccoonWarehouse.Helpers.ReportBarcodeFilter? _barcodeFilter;
        private RaccoonWarehouse.Helpers.ReportBarcodeFilter BarcodeFilter => _barcodeFilter ??= new RaccoonWarehouse.Helpers.ReportBarcodeFilter(_reportService);
        private List<InactiveProductRowDto> _allRows = new();
        private bool _isReady;

        public InactiveProductsReport(IStockReportService reportService)
        {
            _reportService = reportService;

            InitializeComponent();
            UiText.ApplyWindow(this);
            _isReady = true;
        }

        private async void GenerateReportBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (!int.TryParse(DaysTextBox.Text, out var days))
                {
                    MessageBox.Show(UiText.T("يرجى إدخال عدد أيام صحيح.", "Please enter a valid number of days."));
                    return;
                }

                var filter = new InactiveProductsFilterDto
                {
                    DaysWithoutMovement = days,
                    AsOfDate = AsOfDatePicker.SelectedDate ?? DateTime.Today,
                    IncludeZeroStockOnly = ZeroStockCheck.IsChecked == true
                };

                _allRows = await _reportService.GetInactiveProductsAsync(filter);
                ApplyLocalFilters();
                UiText.ApplyTranslations(this);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("خطأ", "Error")}: {ex.Message}");
            }
        }

        // Product name / barcode filters run on the loaded rows (no extra DB call).
        private void ApplyLocalFilters()
        {
            var nameParts = ProductNameTextBox.Text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var barcode = BarcodeTextBox.Text.Trim();
            BarcodeFilter.EnsureCurrent(barcode, ApplyLocalFilters);

            var rows = _allRows.Where(row =>
                    (nameParts.Length == 0 || nameParts.All(part => (row.ProductName ?? string.Empty).Contains(part, StringComparison.CurrentCultureIgnoreCase)))
                    && BarcodeFilter.Matches(barcode, row.ProductId, row.ITEMCODE))
                .ToList();

            InactiveGrid.ItemsSource = rows;
            CountText.Text = rows.Count.ToString();
        }

        private void LocalFilter_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isReady)
                ApplyLocalFilters();
        }

        private void ExportBtn_Click(object sender, RoutedEventArgs e) => AccountingReportExporter.Run(sender, BuildReport, this);

        private ReportData BuildReport()
            => new ReportData { Title = UiText.T("أصناف لم تتحرك منذ مدة", "Inactive products"), FileName = "InactiveProducts" }
                .AddInfo(UiText.T("عدد الأيام", "Days"), DaysTextBox.Text)
                .AddInfo(UiText.T("حتى تاريخ", "As of date"), AsOfDatePicker.SelectedDate?.ToString("dd/MM/yyyy"))
                .AddInfo(UiText.T("اسم الصنف", "Product name"), ProductNameTextBox.Text)
                .AddInfo(UiText.T("الباركود", "Barcode"), BarcodeTextBox.Text)
                .AddInfo(UiText.T("المخزون صفر فقط", "Zero stock only"), AccountingReportExporter.YesNo(ZeroStockCheck.IsChecked))
                .AddInfo(UiText.T("العدد", "Count"), CountText.Text)
                .AddSection(AccountingReportExporter.FromDataGrid(InactiveGrid));

        private void BackBtn_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
