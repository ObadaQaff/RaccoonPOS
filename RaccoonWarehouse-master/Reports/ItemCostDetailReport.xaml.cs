using RaccoonWarehouse.Application.Service.Stocks;
using RaccoonWarehouse.Domain.Reports.Stocks.Dtos;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using RaccoonWarehouse.Navigation;
using RaccoonWarehouse.Products;
using ClosedXML.Excel;
using Microsoft.Win32;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Helpers.Printing;
using RaccoonWarehouse.Helpers.Reports;

namespace RaccoonWarehouse.Reports
{
    public partial class ItemCostDetailReport : Window
    {
        private readonly IStockReportService _stockReportService;
        private RaccoonWarehouse.Helpers.ReportBarcodeFilter? _barcodeFilter;
        private RaccoonWarehouse.Helpers.ReportBarcodeFilter BarcodeFilter => _barcodeFilter ??= new RaccoonWarehouse.Helpers.ReportBarcodeFilter(_stockReportService);
        private List<ItemCostDetailRowDto> _rows = new();

        public ItemCostDetailReport(IStockReportService stockReportService)
        {
            
            InitializeComponent();
            _stockReportService = stockReportService;
            Loaded += ItemCostDetailReport_Loaded;
        }

        private async void ItemCostDetailReport_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                _rows = await _stockReportService.GetItemCostDetailsAsync();
                ApplyRows(_rows);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ: {ex.Message}");
            }
        }

        private void ApplyRows(List<ItemCostDetailRowDto> rows)
        {
            ItemCostDetailGrid.ItemsSource = rows;
            TotalItemsText.Text = rows.Count.ToString();
            TotalValueText.Text = rows.Sum(x => x.Total).ToString("#,##0.000", System.Globalization.CultureInfo.InvariantCulture);
        }

        private void ItemCostDetailGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (ItemCostDetailGrid.SelectedItem is ItemCostDetailRowDto row && row.ProductId > 0)
                WindowManager.ShowDialog<UpdateProduct>(WindowSizeType.MediumRectangle, window => window.Initialize(row.ProductId));
        }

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

        // Product name / barcode filters run on the loaded rows (no extra DB call).
        private void ApplyLocalFilters()
        {
            var nameParts = (SearchTextBox.Text ?? string.Empty).Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var barcode = (BarcodeTextBox.Text ?? string.Empty).Trim();
            BarcodeFilter.EnsureCurrent(barcode, ApplyLocalFilters);

            var rows = _rows.Where(x =>
                    (nameParts.Length == 0 || nameParts.All(part => (x.ItemName ?? string.Empty).Contains(part, StringComparison.CurrentCultureIgnoreCase)))
                    && BarcodeFilter.Matches(barcode, x.ProductId, x.ItemID, x.Barcode))
                .ToList();

            ApplyRows(rows);
        }

        private void ExportExcel_Click(object sender, RoutedEventArgs e)
            => AccountingReportExporter.Show(PreviewAction.Excel, BuildReport, this);

        private ReportData BuildReport()
        {
            var rows = ItemCostDetailGrid.Items.OfType<ItemCostDetailRowDto>().ToList();
            var report = new ReportData { Title = UiText.T("تفاصيل تكلفة الأصناف", "Item cost details"), FileName = "ItemCostDetails" }
                .AddInfo(UiText.T("البحث", "Search"), SearchTextBox.Text)
                .AddInfo(UiText.T("الباركود", "Barcode"), BarcodeTextBox.Text)
                .AddInfo(UiText.T("عدد الأصناف", "Items"), TotalItemsText.Text)
                .AddInfo(UiText.T("إجمالي القيمة", "Total value"), TotalValueText.Text);
            report.Sections.Add(ReportSection.Create(
                new[] { UiText.T("كود الصنف", "Product code"), UiText.T("اسم الصنف", "Product name"), UiText.T("الوحدة", "Unit"),
                        UiText.T("الكمية", "Quantity"), UiText.T("التكلفة", "Cost"), UiText.T("الإجمالي", "Total") },
                rows, x => new object?[] { x.ItemID, x.ItemName, x.UnitName, x.Quantity, x.Cost, x.Total }));
            return report;
        }
    }
}
