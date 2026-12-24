using RaccoonWarehouse.Helpers.Reports;
using RaccoonWarehouse.Application.Service.Products;
using RaccoonWarehouse.Application.Service.Stocks;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Domain.Products;
using RaccoonWarehouse.Domain.Products.DTOs;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Stock.DTOs;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Helpers;
using RaccoonWarehouse.Helpers.Pdf;
using RaccoonWarehouse.Helpers.Pdf.Reports;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.Stocks.Reports
{
    public partial class StockMovementsReport : Window
    {
        private const int ProductSearchPageSize = 25;
        private const int ProductSearchDelayMs = 220;
        private const int MovementSearchDelayMs = 2000;

        private readonly IStockReportService _stockReportService;
        private readonly IProductService _productService;
        private readonly IUserService _userService;
        private readonly ILoadingService _loadingService;
        private readonly List<ProductReadDto> _defaultProductItems = new();
        private readonly List<ProductReadDto> _productSearchResults = new();
        private readonly SemaphoreSlim _productSearchLock = new(1, 1);

        private List<StockMovementDto> _currentRows = new();
        private TextBox? _productSearchTextBox;
        private int _productSearchVersion;
        private int _movementSearchVersion;
        private ReportPeriodFilter? _period;
        private readonly SemaphoreSlim _movementLoadLock = new(1, 1);
        private bool _isUpdatingProductCombo;
        private List<RaccoonWarehouse.Domain.Users.DTOs.UserReadDto> _supplierItems = new();

        public StockMovementsReport(
            IStockReportService stockReportService,
            IProductService productService,
            IUserService userService,
            ILoadingService loadingService)
        {
            
            InitializeComponent();
            SupplierComboBoxSearch.Attach(SupplierComboBox);
            _stockReportService = stockReportService;
            _productService = productService;
            _userService = userService;
            _loadingService = loadingService;
            UiText.ApplyWindow(this);
            Loaded += StockMovementsReport_Loaded;
        }

        private async void StockMovementsReport_Loaded(object sender, RoutedEventArgs e)
        {
            // Opens on today; the period list and calendars follow the user's "longest period" permission.
            _period = ReportPeriodFilter.Attach(
                PeriodComboBox,
                FromDatePicker,
                ToDatePicker,
                "Inventory.StockReports.StockMovements",
                () => LoadMovementReportAsync(Interlocked.Increment(ref _movementSearchVersion)));
            InitializeProductFilter();
            InitializeMovementSourceFilter();
            AttachProductSearchTextBox();
            await LoadSupplierFilterAsync();
        }

        private void InitializeMovementSourceFilter()
        {
            MovementSourceComboBox.Items.Clear();
            MovementSourceComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("الكل", "All sources"), Tag = StockMovementSource.All });
            MovementSourceComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("بيع", "Sale"), Tag = StockMovementSource.Sale });
            MovementSourceComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("مرتجع بيع", "Sales return"), Tag = StockMovementSource.Return });
            MovementSourceComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("شراء", "Purchase"), Tag = StockMovementSource.Purchase });
            MovementSourceComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("مرتجع شراء", "Purchase return"), Tag = StockMovementSource.PurchaseReturn });
            MovementSourceComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("إدخال مخزون", "Stock in"), Tag = StockMovementSource.StockIn });
            MovementSourceComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("إخراج مخزون", "Stock out"), Tag = StockMovementSource.StockOut });
            MovementSourceComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("تسوية", "Adjustment"), Tag = StockMovementSource.Adjustment });
            MovementSourceComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("تالف", "Damage"), Tag = StockMovementSource.Damage });
            MovementSourceComboBox.Items.Add(new ComboBoxItem { Content = UiText.T("سند", "Voucher"), Tag = StockMovementSource.Voucher });
            MovementSourceComboBox.SelectedIndex = 0;
        }

        private async Task LoadSupplierFilterAsync()
        {
            var loadingShown = false;
            try
            {
                _loadingService.Show();
                loadingShown = true;

                _supplierItems = (await _userService.GetAllAsync()).Data?
                    .Where(user => user.Role is RaccoonWarehouse.Domain.Enums.UserRole.Supplier
                        or RaccoonWarehouse.Domain.Enums.UserRole.PharmaceuticalWarehouse)
                    .OrderBy(user => user.Name)
                    .ToList() ?? new();
                _supplierItems.Insert(0, new RaccoonWarehouse.Domain.Users.DTOs.UserReadDto { Id = 0, Name = UiText.T("كل الموردين والمستودعات", "All suppliers and warehouses") });
                SupplierComboBoxSearch.SetItems(SupplierComboBox, _supplierItems);
                SupplierComboBox.SelectedIndex = 0;
            }
            finally
            {
                if (loadingShown)
                    _loadingService.Hide();
            }
        }

        private void InitializeProductFilter()
        {
            _defaultProductItems.Clear();
            _defaultProductItems.Add(new ProductReadDto { Id = 0, Name = UiText.T("الكل", "All") });
            ResetProductSelection();
        }

        private async void GenerateReportBtn_Click(object sender, RoutedEventArgs e)
        {
            var loadingShown = false;
            try
            {
                _loadingService.Show();
                loadingShown = true;

                _period?.EnsureAllowed();
                DateTime? from = FromDatePicker.SelectedDate?.Date;
                DateTime? to = ToDatePicker.SelectedDate?.Date.AddDays(1).AddTicks(-1);
                var supplierId = SupplierComboBox.SelectedValue is int selectedSupplierId && selectedSupplierId > 0
                    ? selectedSupplierId
                    : (int?)null;
                var source = (MovementSourceComboBox.SelectedItem as ComboBoxItem)?.Tag is StockMovementSource selectedSource
                    ? selectedSource
                    : StockMovementSource.All;
                var data = await _stockReportService.GetStockMovementsAsync(
                    from,
                    to,
                    productId: null,
                    supplierId: supplierId,
                    source: source,
                    productNameSearchText: GetProductNameSearchText(),
                    productBarcodeSearchText: GetProductBarcodeSearchText());
                _currentRows = data ?? new List<StockMovementDto>();
                MovementsGrid.ItemsSource = _currentRows;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"{UiText.T("خطأ", "Error")}: {ex.Message}",
                    UiText.T("خطأ", "Error"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                if (loadingShown)
                    _loadingService.Hide();
            }
        }

        private string? GetProductNameSearchText() =>
            string.IsNullOrWhiteSpace(ProductNameSearchTextBox.Text)
                ? null
                : ProductNameSearchTextBox.Text.Trim();

        private string? GetProductBarcodeSearchText() =>
            string.IsNullOrWhiteSpace(ProductBarcodeSearchTextBox.Text)
                ? null
                : ProductBarcodeSearchTextBox.Text.Trim();

        private async void SearchText_TextChanged(object sender, TextChangedEventArgs e)
        {
            var searchVersion = Interlocked.Increment(ref _movementSearchVersion);
            await DebouncedLoadMovementAsync(searchVersion);
        }

        private async Task DebouncedLoadMovementAsync(int searchVersion)
        {
            try
            {
                await Task.Delay(MovementSearchDelayMs);
                if (searchVersion != _movementSearchVersion)
                    return;

                await LoadMovementReportAsync(searchVersion);
            }
            catch (Exception ex)
            {
                if (searchVersion != _movementSearchVersion)
                    return;

                MessageBox.Show(
                    $"{UiText.T("خطأ أثناء تحميل الحركات", "Error loading movements")}: {ex.Message}",
                    UiText.T("خطأ", "Error"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private async Task LoadMovementReportAsync(int searchVersion)
        {
            await _movementLoadLock.WaitAsync();
            var loadingShown = false;
            try
            {
                if (searchVersion != _movementSearchVersion)
                    return;

                _loadingService.Show();
                loadingShown = true;

                _period?.EnsureAllowed();
                DateTime? from = FromDatePicker.SelectedDate?.Date;
                DateTime? to = ToDatePicker.SelectedDate?.Date.AddDays(1).AddTicks(-1);
                var supplierId = SupplierComboBox.SelectedValue is int selectedSupplierId && selectedSupplierId > 0
                    ? selectedSupplierId
                    : (int?)null;
                var source = (MovementSourceComboBox.SelectedItem as ComboBoxItem)?.Tag is StockMovementSource selectedSource
                    ? selectedSource
                    : StockMovementSource.All;
                var data = await _stockReportService.GetStockMovementsAsync(
                    from,
                    to,
                    productId: null,
                    supplierId: supplierId,
                    source: source,
                    productNameSearchText: GetProductNameSearchText(),
                    productBarcodeSearchText: GetProductBarcodeSearchText());
                if (searchVersion != _movementSearchVersion)
                    return;

                _currentRows = data ?? new List<StockMovementDto>();
                MovementsGrid.ItemsSource = _currentRows;
            }
            finally
            {
                if (loadingShown)
                    _loadingService.Hide();
                _movementLoadLock.Release();
            }
        }

        private void ExportPdfBtn_Click(object sender, RoutedEventArgs e)
        {
            var document = BuildPdfDocument();
            if (document == null)
                return;

            try
            {
                ReportPrintService.ExportPdf(document, this);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"{UiText.T("خطأ في تصدير التقرير", "Error exporting the report")}: {ex.Message}",
                    UiText.T("خطأ", "Error"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void PrintBtn_Click(object sender, RoutedEventArgs e)
        {
            var document = BuildPdfDocument();
            if (document == null)
                return;

            try
            {
                ReportPrintService.Print(document, this);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"{UiText.T("خطأ في طباعة التقرير", "Error printing the report")}: {ex.Message}",
                    UiText.T("خطأ", "Error"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private StockMovementsSummaryReportDocument? BuildPdfDocument()
        {
            if (_currentRows.Count == 0)
            {
                MessageBox.Show(
                    UiText.T("اعرض التقرير أولاً قبل التصدير أو الطباعة.", "Show the report first before exporting or printing."),
                    UiText.T("تنبيه", "Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return null;
            }

            return new StockMovementsSummaryReportDocument(_currentRows, FromDatePicker.SelectedDate, ToDatePicker.SelectedDate);
        }

        private void AttachProductSearchTextBox()
        {
            if (ProductComboBox.Template.FindName("PART_EditableTextBox", ProductComboBox) is not TextBox textBox)
                return;

            if (ReferenceEquals(_productSearchTextBox, textBox))
                return;

            if (_productSearchTextBox != null)
                _productSearchTextBox.TextChanged -= ProductSearchTextBox_TextChanged;

            _productSearchTextBox = textBox;
            _productSearchTextBox.TextChanged += ProductSearchTextBox_TextChanged;
        }

        private void ProductSearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isUpdatingProductCombo || _productSearchTextBox == null)
                return;

            var searchText = _productSearchTextBox.Text?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(searchText))
            {
                Interlocked.Increment(ref _productSearchVersion);
                ResetProductSelection();
                return;
            }

            ClearCurrentProductSelection();
            var searchVersion = Interlocked.Increment(ref _productSearchVersion);
            _ = SearchProductsAsync(searchText, searchVersion);
        }

        private async Task SearchProductsAsync(string searchText, int searchVersion)
        {
            try
            {
                await Task.Delay(ProductSearchDelayMs);
                if (searchVersion != _productSearchVersion)
                    return;

                await _productSearchLock.WaitAsync();
                try
                {
                    if (searchVersion != _productSearchVersion)
                        return;

                    var matches = await QueryProductsAsync(searchText, ProductSearchPageSize);
                    if (searchVersion != _productSearchVersion)
                        return;

                    ApplyProductSearchResults(matches, searchText);
                }
                finally
                {
                    _productSearchLock.Release();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"{UiText.T("تعذر البحث عن الصنف", "Could not search for the item")}: {ex.Message}",
                    UiText.T("خطأ", "Error"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void ApplyProductSearchResults(List<ProductReadDto> matches, string searchText)
        {
            _productSearchResults.Clear();
            _productSearchResults.AddRange(matches);

            _isUpdatingProductCombo = true;
            try
            {
                ProductComboBox.ItemsSource = _productSearchResults;
                ProductComboBox.SelectedIndex = -1;
                ProductComboBox.IsDropDownOpen = _productSearchResults.Count > 0;
                ProductComboBox.Text = searchText;
            }
            finally
            {
                _isUpdatingProductCombo = false;
            }
        }

        private void ClearCurrentProductSelection()
        {
            _isUpdatingProductCombo = true;
            try
            {
                ProductComboBox.SelectedItem = null;
                ProductComboBox.SelectedValue = null;
            }
            finally
            {
                _isUpdatingProductCombo = false;
            }
        }

        private async Task<(bool IsValid, int? ProductId)> ResolveSelectedProductIdAsync()
        {
            if (ProductComboBox.SelectedValue is int selectedProductId)
                return (true, selectedProductId == 0 ? null : selectedProductId);

            var searchText = _productSearchTextBox?.Text?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(searchText))
                return (true, null);

            var localMatches = _productSearchResults
                .Where(product => ProductMatchesSearch(product, searchText))
                .Take(2)
                .ToList();

            var localExact = localMatches.FirstOrDefault(product => IsExactProductMatch(product, searchText));
            if (localExact != null)
            {
                SelectProduct(localExact);
                return (true, localExact.Id);
            }

            if (localMatches.Count == 1)
            {
                SelectProduct(localMatches[0]);
                return (true, localMatches[0].Id);
            }

            var databaseMatches = await QueryProductsAsync(searchText, 2);
            var exactDatabaseMatch = databaseMatches.FirstOrDefault(product => IsExactProductMatch(product, searchText));
            if (exactDatabaseMatch != null)
            {
                SelectProduct(exactDatabaseMatch);
                return (true, exactDatabaseMatch.Id);
            }

            if (databaseMatches.Count == 1)
            {
                SelectProduct(databaseMatches[0]);
                return (true, databaseMatches[0].Id);
            }

            MessageBox.Show(
                UiText.T("يرجى اختيار صنف صحيح من القائمة.", "Please choose a valid item from the list."),
                UiText.T("تنبيه", "Notice"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);

            return (false, null);
        }

        private async Task<List<ProductReadDto>> QueryProductsAsync(string searchText, int pageSize)
        {
            var normalized = searchText.Trim();
            // Scanner prefixes / GS1 removed; match main, alternate and extra unit barcodes (like the POS).
            var barcode = BarcodeLookup.Normalize(normalized);
            var hasBarcodeText = barcode.Length > 0;
            var hasBarcode = long.TryParse(barcode, out var barcodeValue);

            Expression<Func<Product, bool>> filter = product =>
                !product.IsDeleted &&
                ((product.Name != null && product.Name.Contains(normalized)) ||
                 (hasBarcode && product.ITEMCODE == barcodeValue) ||
                 (hasBarcodeText && product.ProductUnits!.Any(unit =>
                     unit.AlternateBarcode == barcode ||
                     unit.Barcodes.Any(entry => entry.NormalizedBarcode == barcode))));

            var page = await _productService.GetReadDtoPagedListAsync(
                pageNumber: 1,
                pageSize: pageSize,
                filter: filter,
                orderBy: q => q.OrderBy(p => p.Name).ThenBy(p => p.ITEMCODE));

            return page?.Items?
                .Where(product => !product.IsDeleted)
                .GroupBy(product => product.Id)
                .Select(group => group.First())
                .ToList() ?? new List<ProductReadDto>();
        }

        private void ProductComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingProductCombo || ProductComboBox.SelectedItem is not ProductReadDto selectedProduct)
                return;

            if (selectedProduct.Id == 0)
            {
                ResetProductSelection();
                return;
            }

            SelectProduct(selectedProduct);
        }

        private void ResetProductSelection()
        {
            _productSearchResults.Clear();

            _isUpdatingProductCombo = true;
            try
            {
                ProductComboBox.ItemsSource = _defaultProductItems;
                ProductComboBox.SelectedValue = 0;
                ProductComboBox.IsDropDownOpen = false;
            }
            finally
            {
                _isUpdatingProductCombo = false;
            }
        }

        private void SelectProduct(ProductReadDto product)
        {
            _isUpdatingProductCombo = true;
            try
            {
                ProductComboBox.ItemsSource = new[] { product };
                ProductComboBox.SelectedValue = product.Id;
                ProductComboBox.Text = product.Name ?? string.Empty;
                ProductComboBox.IsDropDownOpen = false;

                if (_productSearchTextBox != null)
                    _productSearchTextBox.CaretIndex = _productSearchTextBox.Text.Length;
            }
            finally
            {
                _isUpdatingProductCombo = false;
            }
        }

        private static bool ProductMatchesSearch(ProductReadDto product, string searchText)
        {
            return product.Name?.Contains(searchText, StringComparison.OrdinalIgnoreCase) == true
                || string.Equals(product.ITEMCODE?.ToString(), searchText, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsExactProductMatch(ProductReadDto product, string searchText)
        {
            return string.Equals(product.Name, searchText, StringComparison.OrdinalIgnoreCase)
                || string.Equals(product.ITEMCODE?.ToString(), searchText, StringComparison.OrdinalIgnoreCase);
        }

        private void BackBtn_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
