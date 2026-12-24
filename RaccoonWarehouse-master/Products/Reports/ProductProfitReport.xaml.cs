using RaccoonWarehouse.Application.Service.Products;
using RaccoonWarehouse.Application.Service.Stocks;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Products.DTOs;
using RaccoonWarehouse.Domain.Reports.Products.Dtos;
using RaccoonWarehouse.Domain.Reports.Products.Filters;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Helpers;
using RaccoonWarehouse.Navigation;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RaccoonWarehouse.Helpers.Reports;

namespace RaccoonWarehouse.Products.Reports
{
    public partial class ProductProfitReport : Window
    {
        private readonly IStockReportService _reportsService;
        private readonly IProductService _productService;
        private readonly IUserService _userService;
        private readonly ILoadingService _loadingService;
        private ReportPeriodFilter? _period;

        private static readonly Brush ProfitBrush = FrozenBrush("#1E8A4C");
        private static readonly Brush LossBrush = FrozenBrush("#D64545");
        private static readonly Brush LossRowBrush = FrozenBrush("#FDECEC");

        public ProductProfitReport(IStockReportService reportsService, IProductService productService, IUserService userService, ILoadingService loadingService)
        {

            InitializeComponent();
            SupplierComboBoxSearch.Attach(SupplierComboBox);
            _reportsService = reportsService;
            _productService = productService;
            _userService = userService;
            _loadingService = loadingService;
            UiText.ApplyWindow(this);
            Loaded += ProductProfitReport_Loaded;
        }

        private void ProductProfitGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (ProductProfitGrid.SelectedItem is ProductProfitRowDto row && row.ProductId > 0)
                WindowManager.ShowDialog<UpdateProduct>(WindowSizeType.MediumRectangle, window => window.Initialize(row.ProductId));
        }

        // Items sold at a loss stand out with a light red row.
        private void ProductProfitGrid_LoadingRow(object? sender, DataGridRowEventArgs e)
        {
            if (e.Row.Item is ProductProfitRowDto { GrossProfit: < 0 })
                e.Row.Background = LossRowBrush;
            else
                e.Row.ClearValue(BackgroundProperty);
        }

        private static Brush FrozenBrush(string hex)
        {
            var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
            brush.Freeze();
            return brush;
        }

        private async void ProductProfitReport_Loaded(object sender, RoutedEventArgs e)
        {
            // Opens on today; the period list and calendars follow the user's "longest period" permission.
            _period = ReportPeriodFilter.Attach(
                PeriodComboBox,
                FromDatePicker,
                ToDatePicker,
                "Inventory.StockReports.ProductProfit",
                LoadReportAsync);

            var loadingShown = false;
            try
            {
                _loadingService.Show();
                loadingShown = true;
                var pRes = await _productService.GetAllAsync();
                var products = pRes.Data ?? new List<ProductReadDto>();
                products.Insert(0, new ProductReadDto { Id = 0, Name = UiText.T("الكل", "All") });

                ProductComboBox.ItemsSource = products;
                ProductComboBox.SelectedValue = 0;

                var suppliers = (await _userService.GetAllAsync()).Data?
                    .Where(x => x.Role == UserRole.Supplier).OrderBy(x => x.Name).ToList() ?? new();
                suppliers.Insert(0, new RaccoonWarehouse.Domain.Users.DTOs.UserReadDto { Id = 0, Name = UiText.T("الكل", "All suppliers") });
                SupplierComboBoxSearch.SetItems(SupplierComboBox, suppliers);
                SupplierComboBox.SelectedIndex = 0;
                UiText.ApplyTranslations(this);
            }
            catch (Exception ex)
            {
                if (loadingShown)
                {
                    _loadingService.Hide();
                    loadingShown = false;
                }
                MessageBox.Show(
                    $"{UiText.T("تعذر تحميل قوائم الأصناف والموردين", "Failed to load the product and supplier lists")}: {ex.Message}",
                    UiText.T("خطأ", "Error"));
            }
            finally
            {
                if (loadingShown)
                    _loadingService.Hide();
            }
        }

        private async void GenerateReportBtn_Click(object sender, RoutedEventArgs e) => await LoadReportAsync();

        private async Task LoadReportAsync()
        {
            var loadingShown = false;
            try
            {
                _period?.EnsureAllowed();

                if (FromDatePicker.SelectedDate == null || ToDatePicker.SelectedDate == null)
                {
                    MessageBox.Show(UiText.T("يرجى اختيار تاريخ البداية والنهاية.", "Please choose the start and end dates."));
                    return;
                }

                _loadingService.Show();
                loadingShown = true;

                var filter = new ProductProfitFilterDto
                {
                    From = FromDatePicker.SelectedDate.Value.Date,
                    To = ToDatePicker.SelectedDate.Value.Date,
                    IncludeReturns = IncludeReturnsCheckBox.IsChecked == true,
                    GroupByUnit = GroupByUnitCheckBox.IsChecked == true
                };

                if (SupplierComboBox.SelectedValue is int sid && sid > 0)
                    filter.SupplierId = sid;

                if (ProductComboBox.SelectedValue is int pid && pid != 0)
                {
                    filter.ProductId = pid;
                }

                var rows = await _reportsService.GetProductProfitAsync(filter);
                ProductProfitGrid.ItemsSource = rows;
                FillSummary(rows);
                UiText.ApplyTranslations(this);
            }
            catch (Exception ex)
            {
                if (loadingShown)
                {
                    _loadingService.Hide();
                    loadingShown = false;
                }
                MessageBox.Show($"{UiText.T("خطأ", "Error")}: {ex.Message}");
            }
            finally
            {
                if (loadingShown)
                    _loadingService.Hide();
            }
        }

        private void FillSummary(List<ProductProfitRowDto> rows)
        {
            var netSales = rows.Sum(x => x.NetSales);
            var tax = rows.Sum(x => x.Tax);
            var discount = rows.Sum(x => x.Discount);
            var cogs = rows.Sum(x => x.COGS);
            var gp = rows.Sum(x => x.GrossProfit);
            var margin = netSales == 0 ? 0 : Math.Round((gp / netSales) * 100m, 2);

            NetSalesText.Text = netSales.ToString("0.00");
            TotalTaxText.Text = tax.ToString("0.00");
            TotalDiscountText.Text = discount.ToString("0.00");
            TotalCogsText.Text = cogs.ToString("0.00");
            GrossProfitText.Text = gp.ToString("0.00");
            MarginText.Text = margin.ToString("0.00");
            RowCountText.Text = rows.Count.ToString();
            GrossProfitText.Foreground = gp < 0 ? LossBrush : ProfitBrush;
        }

        private void ExportBtn_Click(object sender, RoutedEventArgs e) => AccountingReportExporter.Run(sender, BuildReport, this);

        private ReportData BuildReport()
            => new ReportData { Title = UiText.T("أرباح الأصناف", "Product profit"), FileName = "ProductProfit" }
                .AddInfo(UiText.T("من تاريخ", "From date"), FromDatePicker.SelectedDate?.ToString("dd/MM/yyyy"))
                .AddInfo(UiText.T("إلى تاريخ", "To date"), ToDatePicker.SelectedDate?.ToString("dd/MM/yyyy"))
                .AddInfo(UiText.T("الصنف", "Product"), ProductComboBox.Text)
                .AddInfo(UiText.T("المورد", "Supplier"), SupplierComboBox.Text)
                .AddInfo(UiText.T("إدراج المرتجعات", "Include returns"), AccountingReportExporter.YesNo(IncludeReturnsCheckBox.IsChecked))
                .AddInfo(UiText.T("تجميع حسب الوحدة", "Group by unit"), AccountingReportExporter.YesNo(GroupByUnitCheckBox.IsChecked))
                .AddInfo(UiText.T("صافي المبيعات", "Net sales"), NetSalesText.Text)
                .AddInfo(UiText.T("الضريبة", "Tax"), TotalTaxText.Text)
                .AddInfo(UiText.T("الخصم", "Discount"), TotalDiscountText.Text)
                .AddInfo(UiText.T("التكلفة", "Cost"), TotalCogsText.Text)
                .AddInfo(UiText.T("مجمل الربح", "Gross profit"), GrossProfitText.Text)
                .AddInfo(UiText.T("هامش الربح", "Margin"), MarginText.Text)
                .AddSection(AccountingReportExporter.FromDataGrid(ProductProfitGrid));

        private void BackBtn_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
