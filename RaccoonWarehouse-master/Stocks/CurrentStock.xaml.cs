using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Stocks;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Domain.Stock.DTOs;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Helpers;
using RaccoonWarehouse.Navigation;
using RaccoonWarehouse.Products;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RaccoonWarehouse.Helpers.Printing;
using RaccoonWarehouse.Helpers.Reports;

namespace RaccoonWarehouse.Stocks
{
    public partial class CurrentStock : Window
    {
        private const int SearchDelayMs = 2000;

        private readonly IStockReportService _stockReportService;
        private readonly ILoadingService _loadingService;
        private readonly IServiceProvider _serviceProvider;
        private readonly IUserService _userService;
        private readonly bool _canSeeCost;
        private readonly SemaphoreSlim _stockLoadLock = new(1, 1);

        private int _searchVersion;
        private int? _selectedSupplierId;
        private decimal? _selectedTaxRate;

        public ObservableCollection<CurrentStockDto> CurrentStockItems { get; set; }
            = new ObservableCollection<CurrentStockDto>();
        public ObservableCollection<CurrentStockDto> FilteredStockItems { get; set; }
            = new ObservableCollection<CurrentStockDto>();

        public CurrentStock(
            IStockReportService stockReportService,
            ILoadingService loadingService,
            IServiceProvider serviceProvider,
            IUserService userService,
            RaccoonWarehouse.Core.Permissions.IPermissionService permissions)
        {
            _stockReportService = stockReportService;
            _loadingService = loadingService;
            _serviceProvider = serviceProvider;
            _userService = userService;
            _canSeeCost = permissions.Can("Inventory.Products.Cost", RaccoonWarehouse.Domain.Enums.PermissionOperation.View);
            
            InitializeComponent();
            SupplierComboBoxSearch.Attach(SupplierComboBox);
            DataContext = this;
            UiText.ApplyWindow(this);
            if (!_canSeeCost) CostColumn.Visibility = Visibility.Collapsed;

            Loaded += CurrentStock_Loaded;
        }

        private async void CurrentStock_Loaded(object sender, RoutedEventArgs e)
        {
            await LoadSupplierFilterAsync();
            await LoadStockAsync(GetSearchText(), _searchVersion);
        }

        private async Task LoadSupplierFilterAsync()
        {
            var suppliers = (await _userService.GetAllAsync()).Data?
                .Where(x => x.Role == UserRole.Supplier).OrderBy(x => x.Name).ToList() ?? new();
            suppliers.Insert(0, new RaccoonWarehouse.Domain.Users.DTOs.UserReadDto { Id = 0, Name = UiText.T("الكل", "All suppliers") });
            SupplierComboBoxSearch.SetItems(SupplierComboBox, suppliers);
            SupplierComboBox.SelectedIndex = 0;
        }

        private async Task LoadStockAsync(string? searchText, int requestVersion)
        {
            var normalizedSearch = string.IsNullOrWhiteSpace(searchText)
                ? null
                : searchText.Trim();

            await _stockLoadLock.WaitAsync();
            try
            {
                if (requestVersion != _searchVersion)
                    return;

                _loadingService.Show();
                var data = await _stockReportService.GetCurrentStockAsync(normalizedSearch, AsOfDatePicker.SelectedDate?.Date, _selectedSupplierId);
                if (requestVersion != _searchVersion)
                    return;

                CurrentStockItems.Clear();

                foreach (var item in data)
                    CurrentStockItems.Add(item);

                ApplyQuantityFilter();
            }
            catch (Exception ex)
            {
                if (requestVersion != _searchVersion)
                    return;

                // Close the (topmost) loading window before showing the error.
                _loadingService.Hide();
                MessageBox.Show(
                    $"{UiText.T("خطأ أثناء تحميل المخزون", "Error loading stock")}: {ex.Message}",
                    UiText.T("خطأ", "Error"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                _loadingService.Hide();
                _stockLoadLock.Release();
            }
        }

        private async void RefreshBtn_Click(object sender, RoutedEventArgs e)
        {
            var searchVersion = Interlocked.Increment(ref _searchVersion);
            await LoadStockAsync(GetSearchText(), searchVersion);
        }

        private void BackBtn_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private async void AdjustBtn_Click(object sender, RoutedEventArgs e)
        {
            var window = _serviceProvider.GetRequiredService<StockAdjustmentWindow>();
            if (StockGrid.SelectedItem is CurrentStockDto selected)
                window.InitialProductId = selected.ProductId;

            window.Owner = this;
            window.ShowDialog();
            if (window.SavedSuccessfully)
            {
                var searchVersion = Interlocked.Increment(ref _searchVersion);
                await LoadStockAsync(GetSearchText(), searchVersion);
            }
        }

        private async void SearchBtn_Click(object sender, RoutedEventArgs e)
        {
            var searchVersion = Interlocked.Increment(ref _searchVersion);
            await LoadStockAsync(GetSearchText(), searchVersion);
        }

        private void SearchText_TextChanged(object sender, TextChangedEventArgs e)
        {
            var searchVersion = Interlocked.Increment(ref _searchVersion);
            _ = DebouncedLoadStockAsync(GetSearchText(), searchVersion);
        }

        private async void SupplierComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || SupplierComboBox.SelectedItem is not RaccoonWarehouse.Domain.Users.DTOs.UserReadDto supplier)
                return;

            var supplierId = supplier.Id > 0 ? supplier.Id : (int?)null;
            if (_selectedSupplierId == supplierId)
                return;

            _selectedSupplierId = supplierId;
            var searchVersion = Interlocked.Increment(ref _searchVersion);
            await LoadStockAsync(GetSearchText(), searchVersion);
        }

        private async Task DebouncedLoadStockAsync(string? searchText, int searchVersion)
        {
            try
            {
                await Task.Delay(SearchDelayMs);
                if (searchVersion != _searchVersion)
                    return;

                await LoadStockAsync(searchText, searchVersion);
            }
            catch (Exception ex)
            {
                if (searchVersion != _searchVersion)
                    return;

                MessageBox.Show(
                    $"{UiText.T("خطأ أثناء تحميل المخزون", "Error loading stock")}: {ex.Message}",
                    UiText.T("خطأ", "Error"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void StockGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (StockGrid.SelectedItem is CurrentStockDto selected && selected.ProductId > 0)
                WindowManager.ShowDialog<UpdateProduct>(WindowSizeType.MediumRectangle, window => window.Initialize(selected.ProductId));
        }
        private void CopyBarcode_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { DataContext: CurrentStockDto item })
                return;

            if (string.IsNullOrWhiteSpace(item.ITEMCODE))
            {
                MessageBox.Show(
                    UiText.T("لا يوجد باركود لنسخه.", "There is no barcode to copy."),
                    UiText.T("تنبيه", "Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            Clipboard.SetText(item.ITEMCODE);
        }

        private void ExportBtn_Click(object sender, RoutedEventArgs e)
            => AccountingReportExporter.Show(PreviewAction.Excel, BuildReport, this);

        private ReportData BuildReport()
        {
            var items = FilteredStockItems.ToList();
            var report = new ReportData { Title = UiText.T("المخزون الحالي", "Current Stock"), FileName = "InventoryReport" }
                .AddInfo(UiText.T("بتاريخ", "As of date"), AsOfDatePicker.SelectedDate?.ToString("dd/MM/yyyy"))
                .AddInfo(UiText.T("البحث", "Search"), SearchText.Text)
                .AddInfo(UiText.T("المورد", "Supplier"), SupplierComboBox.Text)
                .AddInfo(UiText.T("عدد صفوف المخزون المصدرة", "Exported stock rows"), items.Count.ToString())
                .AddInfo(UiText.T("عدد الأصناف", "Distinct products"), items.Select(item => item.ProductId).Distinct().Count().ToString())
                .AddInfo(UiText.T("أصناف متوفرة بالمخزون", "Products in stock"), items.Count(item => item.Quantity > 0m).ToString())
                .AddInfo(UiText.T("أصناف منخفضة المخزون", "Low stock products"), items.Count(item => item.IsLowStock).ToString());
            if (_canSeeCost)
                report.AddInfo(UiText.T("قيمة المخزون التقديرية", "Estimated inventory value"),
                    items.Where(item => item.Quantity > 0m).Sum(item => item.Quantity * item.PurchasePrice)
                        .ToString("N3", System.Globalization.CultureInfo.GetCultureInfo("en-US")));

            var units = items
                .GroupBy(item => string.IsNullOrWhiteSpace(item.UnitName) ? UiText.T("غير محدد", "Unspecified") : item.UnitName!)
                .OrderBy(group => group.Key);
            report.Sections.Add(ReportSection.Create(
                new[] { UiText.T("الوحدة", "Unit"), UiText.T("إجمالي الكمية", "Total quantity") },
                units, group => new object?[] { group.Key, group.Sum(item => item.Quantity) },
                UiText.T("الكميات حسب الوحدة", "Quantity by unit")));

            var headers = new List<string>
            {
                "#", UiText.T("الباركود", "Barcode"), UiText.T("المنتج", "Product"),
                UiText.T("المورد", "Supplier"), UiText.T("الوحدة", "Unit"), UiText.T("الكمية", "Quantity")
            };
            if (_canSeeCost)
                headers.AddRange(new[] { UiText.T("تكلفة الوحدة", "Unit Cost"), UiText.T("قيمة المخزون", "Stock Value") });
            headers.AddRange(new[]
            {
                UiText.T("سعر البيع", "Sale Price"), UiText.T("نسبة الضريبة (%)", "Tax Rate (%)"),
                UiText.T("أقرب انتهاء", "Nearest Expiry"), UiText.T("الحد الأدنى", "Minimum Quantity"),
                UiText.T("تنبيه المخزون", "Stock Alert")
            });
            var number = 0;
            report.Sections.Add(ReportSection.Create(headers, items, item =>
            {
                var values = new List<object?> { ++number, item.ITEMCODE, item.ProductName, item.SupplierName, item.UnitName, item.Quantity };
                if (_canSeeCost)
                {
                    values.Add(item.PurchasePrice);
                    values.Add(item.Quantity > 0m ? item.Quantity * item.PurchasePrice : 0m);
                }
                values.AddRange(new object?[]
                {
                    item.SalePrice, item.TaxRate, item.NearestExpiryDate, item.MinimumQuantity,
                    item.IsLowStock ? UiText.T("منخفض", "Low") : string.Empty
                });
                return values.ToArray();
            }, UiText.T("تفاصيل المخزون", "Stock Details")));

            var lots = items.SelectMany(item => item.Lots.Select(lot => (Item: item, Lot: lot))).ToList();
            if (lots.Count > 0)
            {
                var lotNumber = 0;
                report.Sections.Add(ReportSection.Create(
                    new[]
                    {
                        "#", UiText.T("الباركود", "Barcode"), UiText.T("المنتج", "Product"), UiText.T("المورد", "Supplier"),
                        UiText.T("رقم الدفعة", "Lot ID"), UiText.T("الكمية المتبقية", "Remaining Quantity"),
                        UiText.T("سعر البيع", "Sale Price"), UiText.T("نسبة الضريبة (%)", "Tax Rate (%)"),
                        UiText.T("تاريخ الانتهاء", "Expiry Date")
                    },
                    lots, x => new object?[]
                    {
                        ++lotNumber, x.Item.ITEMCODE, x.Item.ProductName, x.Item.SupplierName, x.Lot.StockLotId,
                        x.Lot.CurrentQuantity, x.Lot.SalePrice, x.Item.TaxRate, x.Lot.ExpiryDate
                    },
                    UiText.T("تفاصيل الدفعات", "Lot Details")));
            }

            return report;
        }

        private void QuantityFilterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (IsInitialized)
                ApplyQuantityFilter();
        }

        private void TaxRateFilterTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            var value = TaxRateFilterTextBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(value))
            {
                _selectedTaxRate = null;
            }
            else if (decimal.TryParse(value, System.Globalization.NumberStyles.Number,
                         System.Globalization.CultureInfo.CurrentCulture, out var taxRate) ||
                     decimal.TryParse(value, System.Globalization.NumberStyles.Number,
                         System.Globalization.CultureInfo.InvariantCulture, out taxRate))
            {
                _selectedTaxRate = taxRate;
            }
            else
            {
                _selectedTaxRate = null;
            }

            if (IsInitialized)
                ApplyQuantityFilter();
        }


        private async void AsOfDatePicker_SelectedDateChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsInitialized)
                return;

            var searchVersion = Interlocked.Increment(ref _searchVersion);
            await LoadStockAsync(GetSearchText(), searchVersion);
        }

        private void ApplyQuantityFilter()
        {
            var filter = (QuantityFilterComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "all";
            var filtered = filter switch
            {
                "lowStock" => CurrentStockItems.Where(item => item.IsLowStock),
                "greater" => CurrentStockItems.Where(item => item.Quantity > 0),
                "equal" => CurrentStockItems.Where(item => item.Quantity == 0),
                "less" => CurrentStockItems.Where(item => item.Quantity < 0),
                _ => CurrentStockItems
            };

            if (_selectedTaxRate.HasValue)
                filtered = filtered.Where(item => item.TaxRate == _selectedTaxRate.Value);

            FilteredStockItems.Clear();
            var displayedItems = filtered.ToList();
            for (var index = 0; index < displayedItems.Count; index++)
            {
                displayedItems[index].DisplayRowNumber = index + 1;
                FilteredStockItems.Add(displayedItems[index]);
            }

            var displayedCount = FilteredStockItems.Count.ToString("N0");
            DisplayedRowsCountTextBlock.Text = UiText.IsEnglish
                ? $"Rows displayed: {displayedCount}"
                : $"الصفوف المعروضة: {displayedCount}";

            UpdateInventorySummary();
        }

        private void UpdateInventorySummary()
        {
            var items = FilteredStockItems.ToList();
            SummaryProductCountTextBlock.Text = items.Select(item => item.ProductId).Distinct().Count().ToString("N0");
            SummaryInStockCountTextBlock.Text = items.Count(item => item.Quantity > 0m).ToString("N0");
            SummaryLowStockCountTextBlock.Text = items.Count(item => item.IsLowStock).ToString("N0");

            var estimatedValue = items
                .Where(item => item.Quantity > 0m)
                .Sum(item => item.Quantity * item.PurchasePrice);
            SummaryInventoryValueTextBlock.Text = _canSeeCost ? estimatedValue.ToString("N2") : "—";

            UnitQuantitySummaryItemsControl.ItemsSource = items
                .GroupBy(item => string.IsNullOrWhiteSpace(item.UnitName)
                    ? UiText.T("غير محدد", "Unspecified")
                    : item.UnitName!)
                .OrderBy(group => group.Key)
                .Select(group => new UnitQuantitySummary(
                    $"{group.Key}: {group.Sum(item => item.Quantity).ToString("N2")}"))
                .ToList();
        }

        private sealed record UnitQuantitySummary(string DisplayText);

        private string? GetSearchText()
        {
            var searchText = SearchText.Text?.Trim();
            return string.IsNullOrWhiteSpace(searchText) ? null : searchText;
        }
    }
}
