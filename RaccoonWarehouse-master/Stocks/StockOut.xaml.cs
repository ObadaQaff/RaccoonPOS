using RaccoonWarehouse.Application.Service.Products;
using RaccoonWarehouse.Application.Service.ProductUnits;
using RaccoonWarehouse.Application.Service.StockDocuments;
using RaccoonWarehouse.Application.Service.Stocks;
using RaccoonWarehouse.Application.Service.StockTransactions;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Application.Service.Warehouses;
using RaccoonWarehouse.Common;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Products;
using RaccoonWarehouse.Domain.Products.DTOs;
using RaccoonWarehouse.Domain.ProductUnits;
using RaccoonWarehouse.Domain.ProductUnits.DTOs;
using RaccoonWarehouse.Domain.Stock;
using RaccoonWarehouse.Domain.Stock.DTOs;
using RaccoonWarehouse.Domain.StockDocuments.DTOs;
using RaccoonWarehouse.Domain.StockItems.DTOs;
using RaccoonWarehouse.Domain.StockTransactions.DTOs;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Helpers.pdf;
using RaccoonWarehouse.Helpers.Pdf;
using RaccoonWarehouse.Invoices;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Linq.Expressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;


namespace RaccoonWarehouse.Stocks
{
    public partial class StockOut : Window
    {
        #region Difinition
        private Dictionary<StockItemWriteDto, int> _itemUnits = new();
        private readonly IProductService _productService;
        private readonly IProductUnitService _productUnitService;
        private readonly IStockDocumentService _stockDocumentService;
        private readonly IUserService _userService;
        private readonly IWarehouseService _warehouseService;
        private readonly ILoadingService _loadingService;
        private bool _isLoadingUnits = false;
        public ObservableCollection<ProductUnitWriteDto> GetUnitsForProduct(int productId)
        {
            if (_productUnitsMap.ContainsKey(productId))
                return _productUnitsMap[productId];
            return new ObservableCollection<ProductUnitWriteDto>();
        }
        private Dictionary<int, ObservableCollection<ProductUnitWriteDto>> _productUnitsMap = new();

        public ObservableCollection<StockItemWriteDto> Items { get; set; } = new();
        public ObservableCollection<ProductReadDto> Products { get; set; } = new();
        public ObservableCollection<ProductUnitWriteDto> Units { get; set; } = new();
        private readonly IStockService _stockService;
        private readonly IStockTransactionService _stockTransactionService;
        private int? _currentDocumentId = null;
        private List<StockItemReadDto> _originalItems = new(); // Used for stock adjustment
        private StockOutOperationType _originalOperationType = StockOutOperationType.Damage;
        #endregion

        #region Constructor
        public StockOut(
            IUserService userService,
            IProductService productService,
            IProductUnitService productUnitService,
            IStockDocumentService stockDocumentService,
            IStockService stockService,
            IStockTransactionService stockTransactionService,
            IWarehouseService warehouseService,
            ILoadingService loadingService)
        {
            _userService = userService;
            _stockService = stockService;
            _stockTransactionService = stockTransactionService;
            _productService = productService;
            _productUnitService = productUnitService;
            _stockDocumentService = stockDocumentService;
            _warehouseService = warehouseService;
            _loadingService = loadingService;


            InitializeComponent();
            UiText.ApplyWindow(this);
            DataContext = this;
            ProductsGrid.ItemsSource = Items;

            this.Loaded += StockOut_Loaded;
            Closed += StockOut_Closed;
            CatalogRefreshNotifier.CatalogChanged += CatalogRefreshNotifier_CatalogChanged;
        }
        #endregion
        #region Page Load 
        private async void StockOut_Loaded(object sender, RoutedEventArgs e)
        {
            await LoadDataAsync();
        }




        private void StockOut_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F1)
            {
                SearchProductBtn_Click(this, new RoutedEventArgs());
                e.Handled = true;
                return;
            }

            if (e.Key == Key.F2)
            {
                SaveStockOutBtn_Click(SaveStockOutBtn, new RoutedEventArgs());
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Delete)
            {
                DeleteProduct_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
        }
        private async Task LoadDataAsync()
        {
            var loadingShown = false;

            void HideLoadingIfShown()
            {
                if (!loadingShown)
                    return;

                _loadingService.Hide();
                loadingShown = false;
            }

            try
            {
                _loadingService.Show();
                loadingShown = true;

                VoucherNumberTxt.Text = GenerateDocumentNumber();
                DatePickerInvoice.SelectedDate = DateTime.Now;
                var warehouses = await _warehouseService.GetAllAsync();
                WarehouseComboBox.ItemsSource = warehouses.Data;
                WarehouseComboBox.DisplayMemberPath = "Name";
                WarehouseComboBox.SelectedValuePath = "Id";
                var users = await _userService.GetAllAsync();
                SupplierComboBox.ItemsSource = users.Data?.OrderBy(user => user.Name).ToList();
                SupplierComboBox.DisplayMemberPath = "Name";
                SupplierComboBox.SelectedValuePath = "Id";
                CustomerComboBox.ItemsSource = users.Data?.OrderBy(user => user.Name).ToList();
                CustomerComboBox.DisplayMemberPath = "Name";
                CustomerComboBox.SelectedValuePath = "Id";
                SelectReason("Damage");
                PaymentTypeComboBox.SelectedIndex = 0;

                var stockedProducts = await _stockService.GetAllWithFilteringAndIncludeAsync(
                            s => s.Quantity > 0,
                            new Expression<Func<Stock, object>>[]
                            {
                                s => s.Product,
                                s => s.Product.SubCategory,
                                s => s.Product.Brand,
                                s => s.Product.ProductUnits
                            });


                Products.Clear();
                _productUnitsMap.Clear();

                var distinctProducts = stockedProducts.Data
                    .Where(s => s.Product != null)
                    .GroupBy(s => s.ProductId)
                    .Select(g => g.First().Product!)
                    .OrderBy(p => p.Name)
                    .ToList();

                foreach (var product in distinctProducts)
                {
                    Products.Add(product);
                }
            }
            catch (Exception ex)
            {
                RaccoonWarehouse.Common.Diagnostics.ErrorLogger.Log("StockOut", "Save stock-out document", ex);
                HideLoadingIfShown();
                MessageBox.Show($"{UiText.T("حدث خطأ أثناء تحميل البيانات", "An error occurred while loading data")}: {ex.Message}", UiText.T("خطأ", "Error"));
            }
            finally
            {
                HideLoadingIfShown();
            }
        }

        private async void CatalogRefreshNotifier_CatalogChanged(object? sender, EventArgs e)
        {
            if (!IsLoaded)
                return;

            await LoadDataAsync();
        }

        private void StockOut_Closed(object? sender, EventArgs e)
        {
            CatalogRefreshNotifier.CatalogChanged -= CatalogRefreshNotifier_CatalogChanged;
        }
        #endregion
        private void AddProductBtn_Click(object sender, RoutedEventArgs e)
        {
            Items.Add(new StockItemWriteDto
            {

                Quantity = 0,
                PurchasePrice = 0,
                SalePrice = 0,
                ExpiryDate = DateTime.Now.AddMonths(6),
                CreatedDate = DateTime.Now,
                UpdatedDate = DateTime.Now
            });
        }
        private void RemoveItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is StockItemWriteDto item)
            {

                Items.Remove(item);
                if (_itemUnits.ContainsKey(item))
                {
                    _itemUnits.Remove(item); // Automatically removes the mapping
                }
            }

        }
        private async void SaveStockOutBtn_Click(object sender, RoutedEventArgs e)
        {
            var loadingShown = false;

            void HideLoadingIfShown()
            {
                if (!loadingShown)
                    return;

                _loadingService.Hide();
                loadingShown = false;
            }

            try
            {
                if (Items.Count == 0)
                {
                    MessageBox.Show(UiText.T("يرجى إضافة منتج واحد على الأقل.", "Please add at least one product."), UiText.T("تنبيه", "Notice"),
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                _loadingService.Show();
                loadingShown = true;

                // Validate Units
                foreach (var item in Items)
                {
                    if (!_itemUnits.TryGetValue(item, out var unitId) || unitId <= 0)
                    {
                        HideLoadingIfShown();
                        MessageBox.Show(UiText.T($"الوحدة غير صحيحة للمنتج {item.ProductName ?? "غير معروف"}.", $"The unit is invalid for product {item.ProductName ?? "Unknown"}."), UiText.T("تنبيه", "Notice"));
                        return;
                    }

                    item.ProductUnitId = unitId;
                    await NormalizeStockItemAsync(item);
                }

                bool isUpdate = _currentDocumentId != null;
                var paymentType = GetSelectedPaymentType();
                var reasonKey = GetSelectedReasonKey();
                var operationType = GetSelectedOperationType();
                var expandedItems = operationType == StockOutOperationType.CustomerSaleReturn
                    ? Items.Where(item => item.Quantity > 0).ToList()
                    : await ExpandStockItemsByFefoAsync(Items);
                var movementMultiplier = operationType == StockOutOperationType.CustomerSaleReturn ? 1m : -1m;
                var supplierId = SupplierComboBox.SelectedValue is int selectedSupplierId && selectedSupplierId > 0
                    ? selectedSupplierId
                    : (int?)null;
                var customerId = CustomerComboBox.SelectedValue is int selectedCustomerId && selectedCustomerId > 0
                    ? selectedCustomerId
                    : (int?)null;

                if (paymentType == PaymentType.Credit
                    && operationType != StockOutOperationType.CustomerSaleReturn
                    && !supplierId.HasValue)
                {
                    HideLoadingIfShown();
                    MessageBox.Show(UiText.T("يرجى اختيار المورد للدفع الآجل.", "Please select a supplier for credit."), UiText.T("تنبيه", "Notice"));
                    return;
                }

                // ============= CREATE DTO =============
                var documentDto = new StockDocumentWriteDto
                {
                    Id = _currentDocumentId ?? 0,
                    DocumentNumber = VoucherNumberTxt.Text,
                    Type = StockVoucherType.Out,
                    OperationType = operationType,
                    SourceDocumentId = GetSourceDocumentId(),
                    SupplierId = supplierId,
                    CustomerId = customerId,
                    PaymentType = paymentType,
                    ReferenceNumber = $"STOCK_OUT_REASON:{reasonKey}",
                    WarehouseId = WarehouseComboBox.SelectedValue != null ? (int)WarehouseComboBox.SelectedValue : null,
                    Notes = NotesTxt.Text,
                    Items = expandedItems,
                    CreatedDate = isUpdate ? _originalItems.FirstOrDefault()?.CreatedDate ?? DateTime.Now : DateTime.Now,
                    UpdatedDate = DateTime.Now
                };

                if (!isUpdate)
                {
                    // ============= CREATE =============
                    var result = await _stockDocumentService.CreateAsync(documentDto);
                    if (result.Success)
                    {
                        var movementResult = await _stockService.PostMovementsAsync(
                            BuildStockMovements(expandedItems, TransactionType.Adjustment, $"Stock out document #{documentDto.DocumentNumber}", movementMultiplier));
                        if (!movementResult.Success)
                        {
                            HideLoadingIfShown();
                            MessageBox.Show(movementResult.Message ?? UiText.T("فشل تحديث المخزون.", "Failed to update stock."), UiText.T("خطأ", "Error"));
                            return;
                        }
                        _currentDocumentId = result.Data?.Id;
                    }


                    HideLoadingIfShown();
                    MessageBox.Show(UiText.T("تم إنشاء السند بنجاح.", "The document was created successfully."), UiText.T("نجاح", "Success"),
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    // ============= UPDATE =============
                    var result = await _stockDocumentService.UpdateAsync(documentDto);
                    if (result.Success)
                    {
                        // 1️⃣ Return original quantities to stock (reverse)
                        var reverseResult = await _stockService.PostMovementsAsync(
                            BuildStockMovements(_originalItems, TransactionType.Adjustment, $"Reverse stock out document #{documentDto.DocumentNumber}",
                                multiplier: _originalOperationType == StockOutOperationType.CustomerSaleReturn ? -1m : 1m));
                        if (!reverseResult.Success)
                        {
                            HideLoadingIfShown();
                            MessageBox.Show(reverseResult.Message ?? UiText.T("فشل عكس حركة المخزون.", "Failed to reverse the stock movement."), UiText.T("خطأ", "Error"));
                            return;
                        }
               
                        // 2️⃣ Add new quantities
                        var applyResult = await _stockService.PostMovementsAsync(
                            BuildStockMovements(expandedItems, TransactionType.Adjustment, $"Update stock out document #{documentDto.DocumentNumber}", movementMultiplier));
                        if (!applyResult.Success)
                        {
                            HideLoadingIfShown();
                            MessageBox.Show(applyResult.Message ?? UiText.T("فشل تحديث حركة المخزون.", "Failed to update the stock movement."), UiText.T("خطأ", "Error"));
                            return;
                        }
                    }

                    HideLoadingIfShown();
                    MessageBox.Show(UiText.T("تم تحديث السند بنجاح.", "The document was updated successfully."), UiText.T("نجاح", "Success"),
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }

                PrintBtn.Visibility = Visibility.Visible;
                NewStockOutBtn.Visibility = Visibility.Visible;
            }
            catch (Exception ex)
            {
                HideLoadingIfShown();
                MessageBox.Show($"{UiText.T("حدث خطأ أثناء الحفظ", "An error occurred while saving")}: {ex.Message}",
                    UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                HideLoadingIfShown();
            }
        }
        private void ClearForm()
        {
            VoucherNumberTxt.Text = GenerateDocumentNumber();
            DatePickerInvoice.SelectedDate = DateTime.Now;
            WarehouseComboBox.SelectedIndex = -1;
            SupplierComboBox.SelectedIndex = -1;
            CustomerComboBox.SelectedIndex = -1;
            SelectReason("Damage");
            PaymentTypeComboBox.SelectedIndex = 0;

            NotesTxt.Text = "";
            Items.Clear();
            _itemUnits.Clear();
            _currentDocumentId = null;
            _originalItems.Clear();
            _originalOperationType = StockOutOperationType.Damage;

            ProductBox.SelectedIndex = -1;
            UnitBox.ItemsSource = null;
            QtyBox.Text = "";
            PurchaseBox.Text = "";
            SaleBox.Text = "";
            ExpiryBox.SelectedDate = null;

            ProductsGrid.Items.Refresh();
        }
        private string GenerateDocumentNumber()
        {
            // Example: prefix + current timestamp or sequential number
            string prefix = "DOC";
            string datePart = DateTime.Now.ToString("yyyyMMddHHmmss");
            return $"{prefix}-{datePart}";
        }

        private PaymentType GetSelectedPaymentType()
        {
            if (PaymentTypeComboBox.SelectedItem is ComboBoxItem item &&
                int.TryParse(item.Tag?.ToString(), out var value) &&
                Enum.IsDefined(typeof(PaymentType), value))
            {
                return (PaymentType)value;
            }

            return PaymentType.Cash;
        }

        private string GetSelectedReasonKey()
        {
            return (ReasonComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Other";
        }

        private void SelectReason(string tag)
        {
            ReasonComboBox.SelectedIndex = ReasonComboBox.Items
                .OfType<ComboBoxItem>()
                .ToList()
                .FindIndex(item => string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase));
        }

        private StockOutOperationType GetSelectedOperationType()
        {
            return GetSelectedReasonKey() switch
            {
                "PurchaseInvoiceReturn" or "SupplierReturn" => StockOutOperationType.PurchaseInvoiceReturn,
                "StockInReturn" => StockOutOperationType.StockInReturn,
                "CustomerSaleReturn" => StockOutOperationType.CustomerSaleReturn,
                "Expired" => StockOutOperationType.Expired,
                "InternalUse" => StockOutOperationType.InternalUse,
                "Damage" => StockOutOperationType.Damage,
                _ => StockOutOperationType.Other
            };
        }

        private string? GetSourceDocumentId() => null;

        private void ReasonComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || SupplierComboBox == null)
                return;

            var operationType = GetSelectedOperationType();
            var isSupplierReturn = operationType is StockOutOperationType.PurchaseInvoiceReturn or StockOutOperationType.StockInReturn;
            CustomerComboBox.IsEnabled = operationType == StockOutOperationType.CustomerSaleReturn;
            SupplierComboBox.IsEnabled = isSupplierReturn || GetSelectedPaymentType() == PaymentType.Credit;
        }

        private void PaymentTypeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || SupplierComboBox == null)
                return;

            var operationType = GetSelectedOperationType();
            CustomerComboBox.IsEnabled = operationType == StockOutOperationType.CustomerSaleReturn;
            SupplierComboBox.IsEnabled = operationType is StockOutOperationType.PurchaseInvoiceReturn or StockOutOperationType.StockInReturn
                || (GetSelectedPaymentType() == PaymentType.Credit && operationType != StockOutOperationType.CustomerSaleReturn);
        }
        #region Qty Handle
        private async Task NormalizeStockItemAsync(StockItemWriteDto item)
        {
            if (item.ProductUnitId <= 0)
                return;

            var unitResult = await _productUnitService.GetWriteDtoByIdAsync(item.ProductUnitId);
            var quantityPerUnit = unitResult.Data?.QuantityPerUnit > 0
                ? unitResult.Data.QuantityPerUnit
                : 1m;

            item.QuantityPerUnitSnapshot = quantityPerUnit;
            item.BaseQuantity = item.Quantity * quantityPerUnit;
        }

        private IEnumerable<StockMovementPostDto> BuildStockMovements(
            IEnumerable<StockItemWriteDto> items,
            TransactionType transactionType,
            string notes,
            decimal multiplier = -1m)
        {
            foreach (var item in items)
            {
                yield return new StockMovementPostDto
                {
                    ProductId = item.ProductId,
                    ProductUnitId = item.ProductUnitId,
                    Quantity = item.Quantity * multiplier,
                    QuantityPerUnitSnapshot = item.QuantityPerUnitSnapshot > 0 ? item.QuantityPerUnitSnapshot : 1m,
                    BaseQuantity = item.BaseQuantity * multiplier,
                    UnitPrice = item.SalePrice,
                    PurchasePrice = item.PurchasePrice,
                    SalePrice = item.SalePrice,
                    ExpiryDate = item.ExpiryDate,
                    TransactionType = transactionType,
                    TransactionDate = DateTime.Now,
                    Notes = notes
                };
            }
        }

        private IEnumerable<StockMovementPostDto> BuildStockMovements(
            IEnumerable<StockItemReadDto> items,
            TransactionType transactionType,
            string notes,
            decimal multiplier = -1m)
        {
            foreach (var item in items)
            {
                var quantityPerUnit = item.QuantityPerUnitSnapshot > 0 ? item.QuantityPerUnitSnapshot : 1m;
                var baseQuantity = item.BaseQuantity != 0 ? item.BaseQuantity : item.Quantity * quantityPerUnit;

                yield return new StockMovementPostDto
                {
                    ProductId = item.ProductId,
                    ProductUnitId = item.ProductUnitId,
                    Quantity = item.Quantity * multiplier,
                    QuantityPerUnitSnapshot = quantityPerUnit,
                    BaseQuantity = baseQuantity * multiplier,
                    UnitPrice = item.SalePrice,
                    PurchasePrice = item.PurchasePrice,
                    SalePrice = item.SalePrice,
                    ExpiryDate = item.ExpiryDate,
                    TransactionType = transactionType,
                    TransactionDate = DateTime.Now,
                    Notes = notes
                };
            }
        }
        #endregion
        private async Task<List<StockItemWriteDto>> ExpandStockItemsByFefoAsync(IEnumerable<StockItemWriteDto> sourceItems)
        {
            var expandedItems = new List<StockItemWriteDto>();

            foreach (var sourceItem in sourceItems.Where(item => item.Quantity > 0))
            {
                var allocationResult = await _stockService.AllocateOutgoingAsync(new[]
                {
                    new StockAllocationRequestDto
                    {
                        ProductId = sourceItem.ProductId,
                        ProductUnitId = sourceItem.ProductUnitId,
                        Quantity = sourceItem.Quantity
                    }
                });

                if (!allocationResult.Success || allocationResult.Data == null || allocationResult.Data.Count == 0)
                    throw new InvalidOperationException(allocationResult.Message ?? UiText.T($"تعذر تخصيص المخزون للصنف {sourceItem.ProductName}.", $"Could not allocate stock for item {sourceItem.ProductName}."));

                foreach (var allocation in allocationResult.Data)
                {
                    expandedItems.Add(new StockItemWriteDto
                    {
                        ProductId = sourceItem.ProductId,
                        ProductUnitId = sourceItem.ProductUnitId,
                        ProductName = sourceItem.ProductName,
                        UnitName = sourceItem.UnitName,
                        Quantity = allocation.Quantity,
                        QuantityPerUnitSnapshot = allocation.QuantityPerUnitSnapshot,
                        BaseQuantity = allocation.BaseQuantity,
                        // Stock Out uses the cost entered by the user. FEFO still chooses the lots,
                        // but the outgoing quantity must not overwrite the document cost.
                        PurchasePrice = sourceItem.PurchasePrice > 0 ? sourceItem.PurchasePrice : allocation.PurchasePrice,
                        SalePrice = allocation.SalePrice,
                        ExpiryDate = allocation.ExpiryDate ?? sourceItem.ExpiryDate,
                        CreatedDate = sourceItem.CreatedDate,
                        UpdatedDate = DateTime.Now
                    });
                }
            }

            return expandedItems;
        }

        private async void Product_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            try
            {
                if (sender is ComboBox cb && cb.SelectedValue is int selectedProductId && selectedProductId > 0)
                {
                    // Get the bound row item (StockItemWriteDto)
                    if (cb.DataContext is not StockItemWriteDto item)
                        return;

                    // Cancel any previous unit load operation (prevent thread overlap)
                    // Optional: use a CancellationTokenSource if you already have one

                    item.ProductId = selectedProductId;
                    item.ProductUnitId = 0; // Reset the unit selection

                    // 🌀 Load product units filtered by product ID
                    var unitsResult = await _productUnitService
                        .GetAllWriteDtoWithFilteringAndIncludeAsync(
                            pu => pu.ProductId == selectedProductId,
                            pu => pu.Unit);

                    var availableStocks = await _stockService.GetAllWithFilteringAndIncludeAsync(
                        s => s.ProductId == selectedProductId && s.Quantity > 0);

                    var availableUnitIds = availableStocks.Data
                        .Select(s => s.ProductUnitId)
                        .Distinct()
                        .ToHashSet();

                    var availableUnits = GetSelectedOperationType() == StockOutOperationType.CustomerSaleReturn
                        ? (unitsResult?.Data ?? new List<ProductUnitWriteDto>()).ToList()
                        : (unitsResult?.Data ?? new List<ProductUnitWriteDto>())
                            .Where(u => availableUnitIds.Contains(u.Id))
                            .ToList();

                    // Update the item's Units collection
                    item.Units.Clear();
                    if (availableUnits.Count > 0)
                    {
                        foreach (var unit in availableUnits)
                            item.Units.Add(unit);
                    }

                    // ✅ Auto-select the first available unit (if any)
                    var defaultUnit = ProductUnitSelector.GetDefaultPurchaseUnit(item.Units);
                    if (defaultUnit != null)
                    {
                        item.ProductUnitId = defaultUnit.Id;
                        item.PurchasePrice = defaultUnit.PurchasePrice;
                        item.SalePrice = defaultUnit.SalePrice;

                        // Map the selected unit for saving
                        _itemUnits[item] = defaultUnit.Id;
                    }

                    // ✅ Set default quantity = 1 if it's 0 or less
                    if (item.Quantity <= 0)
                        item.Quantity = 1;

                    // ✅ Force UI refresh safely on the main thread
                    await System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
                    {
                        cb.Items.Refresh();
                    }, System.Windows.Threading.DispatcherPriority.Background);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("حدث خطأ أثناء تحديث الوحدات", "An error occurred while updating units")}: {ex.Message}",
                                UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        

        private void ProductComboBox_Loaded(object sender, RoutedEventArgs e)
        {

            /*  if (sender is ComboBox comboBox)
              {
                  if (comboBox.Template.FindName("PART_EditableTextBox", comboBox) is TextBox textBox)
                  {
                      // Avoid multiple subscriptions
                      textBox.TextChanged -= ProductCombo_TextChanged;
                      textBox.TextChanged += ProductCombo_TextChanged;
                  }
              }*/
        }

        #region SearchAboutProduct Handle
        private void SearchProductBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var searchWindow = new PurchaseProductSearchWindow(
                    _productService,
                    async row => await AddProductFromSearchAsync(row))
                {
                    Owner = this
                };

                searchWindow.ShowDialog();
                ProductBox.Focus();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"{UiText.T("تعذر فتح بحث الأصناف", "Could not open the product search window")}: {ex.Message}",
                    UiText.T("خطأ", "Error"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private async Task<bool> AddProductFromSearchAsync(PurchaseProductSearchWindow.PurchaseProductSearchRow row)
        {
            if (row.ProductUnitId <= 0)
            {
                MessageBox.Show(
                    UiText.T("لا توجد وحدة شراء معرفة لهذا المنتج.", "No purchase unit is defined for this product."),
                    UiText.T("تنبيه", "Notice"));
                return false;
            }

            var unit = row.Product.ProductUnits?.FirstOrDefault(x => x.Id == row.ProductUnitId);
            if (unit == null)
            {
                MessageBox.Show(
                    UiText.T("تعذر تحميل وحدة المنتج.", "The product unit could not be loaded."),
                    UiText.T("تنبيه", "Notice"));
                return false;
            }

            var stockResult = await _stockService.GetAllWithFilteringAndIncludeAsync(
                s => s.ProductId == row.Product.Id && s.ProductUnitId == row.ProductUnitId && s.Quantity > 0);
            var availableQty = stockResult.Data?.Sum(s => s.Quantity) ?? 0m;
            if (GetSelectedOperationType() != StockOutOperationType.CustomerSaleReturn && availableQty <= 0)
            {
                MessageBox.Show(
                    UiText.T("هذا المنتج/الوحدة غير متوفر حالياً في المخزون.", "This product/unit is currently unavailable in stock."),
                    UiText.T("تنبيه", "Notice"));
                return false;
            }

            var quantityPerUnit = unit.QuantityPerUnit > 0m ? unit.QuantityPerUnit : 1m;
            var item = new StockItemWriteDto
            {
                ProductId = row.Product.Id,
                ProductUnitId = row.ProductUnitId,
                Quantity = row.Quantity > 0m ? row.Quantity : 1m,
                QuantityPerUnitSnapshot = quantityPerUnit,
                BaseQuantity = (row.Quantity > 0m ? row.Quantity : 1m) * quantityPerUnit,
                PurchasePrice = row.PurchasePrice,
                SalePrice = unit.SalePrice,
                ExpiryDate = row.ExpiryDate,
                CreatedDate = DateTime.Now,
                UpdatedDate = DateTime.Now,
                ProductName = row.ProductName,
                UnitName = row.UnitName
            };

            Items.Add(item);
            _itemUnits[item] = row.ProductUnitId;
            ProductsGrid.Items.Refresh();
            return true;
        }

        #endregion

        private void Unit_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (sender is ComboBox cb && cb.DataContext is StockItemWriteDto item)
            {
                // Get the selected value directly from ComboBox
                if (cb.SelectedValue is int selectedUnitId && selectedUnitId > 0)
                {
                    // Manually set the ProductUnitId
                    item.ProductUnitId = selectedUnitId;
                    item.ProductUnitId = selectedUnitId;
                    _itemUnits[item] = selectedUnitId;  // Map item to its selected unit


                    var unit = item.Units.FirstOrDefault(pu => pu.Id == selectedUnitId);
                    if (unit != null)
                    {
                        item.PurchasePrice = unit.PurchasePrice;
                        item.SalePrice = unit.SalePrice;
                        item.ProductUnitId = unit.Id;
                        ProductsGrid.Items.Refresh();
                    }
                }
            }
        }

        private void BackBtn_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }


        #region AddProductHandle 


      
        private async void ProductBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            try
            {
                if (_isLoadingUnits)
                    return;

                if (ProductBox.SelectedValue is not int productId || productId <= 0)
                    return;

                _isLoadingUnits = true;

                // 🔷 Load units from DB
                var unitsResult = await _productUnitService
                    .GetAllWriteDtoWithFilteringAndIncludeAsync(
                        pu => pu.ProductId == productId,
                        pu => pu.Unit);

                var availableStocks = await _stockService.GetAllWithFilteringAndIncludeAsync(
                    s => s.ProductId == productId && s.Quantity > 0);

                var availableUnitIds = availableStocks.Data
                    .Select(s => s.ProductUnitId)
                    .Distinct()
                    .ToHashSet();

                var availableUnits = GetSelectedOperationType() == StockOutOperationType.CustomerSaleReturn
                    ? (unitsResult?.Data ?? new List<ProductUnitWriteDto>()).ToList()
                    : (unitsResult?.Data ?? new List<ProductUnitWriteDto>())
                        .Where(u => availableUnitIds.Contains(u.Id))
                        .ToList();

                UnitBox.ItemsSource = availableUnits;

                // 🔷 Auto-select first unit if exists
                var firstUnit = availableUnits.FirstOrDefault();
                if (firstUnit != null)
                {
                    UnitBox.SelectedValue = firstUnit.Id;
                    PurchaseBox.Text = firstUnit.PurchasePrice.ToString();
                    SaleBox.Text = firstUnit.SalePrice.ToString();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("خطأ أثناء تحميل الوحدات", "Error while loading units")}: {ex.Message}", UiText.T("خطأ", "Error"));
            }
            finally
            {
                _isLoadingUnits = false;
            }
        }
        private void ClearProductBtn_Click(object sender, RoutedEventArgs e)
        {
            ProductBox.Text = "";
            ProductBox.SelectedIndex = -1;
            ProductBox.ItemsSource = Products;
            UnitBox.ItemsSource = null;

            PurchaseBox.Text = "";
            SaleBox.Text = "";
            QtyBox.Text = "";
            ExpiryBox.SelectedDate = null;

            ProductBox.IsDropDownOpen = false;
        }

        private void ClearProductInputs()
        {
            ProductBox.SelectedIndex = -1;
            UnitBox.ItemsSource = null;
            QtyBox.Text = "";
            PurchaseBox.Text = "";
            SaleBox.Text = "";
            ExpiryBox.SelectedDate = null;
        }

        private async void AddProduct_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (ProductBox.SelectedItem is not ProductReadDto product)
                {
                    MessageBox.Show(UiText.T("يرجى اختيار منتج.", "Please choose a product."), UiText.T("تنبيه", "Notice"));
                    return;
                }

                if (UnitBox.SelectedItem is not ProductUnitWriteDto unit)
                {
                    MessageBox.Show(UiText.T("يرجى اختيار وحدة.", "Please choose a unit."), UiText.T("تنبيه", "Notice"));
                    return;
                }

                if (!decimal.TryParse(QtyBox.Text, out decimal qty) || qty <= 0)
                {
                    MessageBox.Show(UiText.T("الكمية غير صحيحة.", "The quantity is invalid."), UiText.T("تنبيه", "Notice"));
                    return;
                }

                var stockResult = await _stockService.GetAllWithFilteringAndIncludeAsync(
                    s => s.ProductId == product.Id && s.ProductUnitId == unit.Id);

                var availableQty = stockResult.Data.FirstOrDefault()?.Quantity ?? 0m;
                var isCustomerSaleReturn = GetSelectedOperationType() == StockOutOperationType.CustomerSaleReturn;
                if (!isCustomerSaleReturn && availableQty <= 0)
                {
                    MessageBox.Show(UiText.T("هذا المنتج/الوحدة غير متوفر بالمخزون حالياً.", "This product/unit is currently unavailable in stock."), UiText.T("تنبيه", "Notice"));
                    return;
                }

                if (!isCustomerSaleReturn && qty > availableQty)
                {
                    MessageBox.Show(UiText.T($"الكمية المطلوبة أكبر من المتوفر. المتوفر: {availableQty}", $"The requested quantity is greater than the available stock. Available: {availableQty}"), UiText.T("تنبيه", "Notice"));
                    return;
                }

                var item = new StockItemWriteDto
                {
                    ProductId = product.Id,
                    ProductUnitId = unit.Id,
                    Quantity = qty,
                    QuantityPerUnitSnapshot = unit.QuantityPerUnit > 0 ? unit.QuantityPerUnit : 1m,
                    BaseQuantity = qty * (unit.QuantityPerUnit > 0 ? unit.QuantityPerUnit : 1m),
                    PurchasePrice = decimal.TryParse(PurchaseBox.Text, out var p) ? p : 0,
                    SalePrice = decimal.TryParse(SaleBox.Text, out var s) ? s : 0,
                    ExpiryDate = ExpiryBox.SelectedDate ?? DateTime.Now.AddMonths(6),
                    CreatedDate = DateTime.Now,
                    UpdatedDate = DateTime.Now,

                    // 🔥 Extra fields for DataGrid display
                    ProductName = product.Name,
                    UnitName = unit.Unit.Name
                };

                Items.Add(item);
                _itemUnits[item] = unit.Id;

                ClearProductInputs();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("حدث خطأ أثناء إضافة المنتج", "An error occurred while adding the product")}: {ex.Message}", UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        private void DeleteProduct_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is StockItemWriteDto item)
            {
                Items.Remove(item);

                if (_itemUnits.ContainsKey(item))
                    _itemUnits.Remove(item);
            }
        }
        


        #endregion

        #region printing



        private void PrintStockOutA4(StockDocumentReadDto dto)
        {
            FlowDocument doc = new FlowDocument
            {
                FlowDirection = FlowDirection.RightToLeft,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 16,
                PagePadding = new Thickness(50),
                ColumnWidth = double.PositiveInfinity,
                TextAlignment = TextAlignment.Right
            };

            // ============ HEADER ================
            var header = new Paragraph
            {
                TextAlignment = TextAlignment.Center,
                FontSize = 26,
                FontWeight = FontWeights.Bold
            };
            header.Inlines.Add("The System");
            doc.Blocks.Add(header);

            var title = new Paragraph
            {
                TextAlignment = TextAlignment.Center,
                FontSize = 24,
                FontWeight = FontWeights.Bold
            };
            title.Inlines.Add(UiText.T("سند إخراج بضاعة", "Stock Out Document"));
            doc.Blocks.Add(title);

            doc.Blocks.Add(new Paragraph(new Run("________________________________________________________")));

            // ============ INFORMATION TABLE ================
            Table infoTable = new Table();
            infoTable.CellSpacing = 10;
            infoTable.Columns.Add(new TableColumn());
            infoTable.Columns.Add(new TableColumn());

            TableRowGroup infoGroup = new TableRowGroup();
            infoTable.RowGroups.Add(infoGroup);

            void AddInfo(string label, string value)
            {
                var row = new TableRow();
                row.Cells.Add(new TableCell(new Paragraph(new Run(label)))
                {
                    FontWeight = FontWeights.Bold
                });
                row.Cells.Add(new TableCell(new Paragraph(new Run(value))));
                infoGroup.Rows.Add(row);
            }

            AddInfo(UiText.T("رقم السند:", "Document No:"), dto.DocumentNumber);
            AddInfo(UiText.T("التاريخ:", "Date:"), dto.CreatedDate.ToString("yyyy/MM/dd"));
            AddInfo(UiText.T("نوع السند:", "Document Type:"), UiText.T("إخراج بضاعة", "Stock Out"));
            AddInfo(UiText.T("المستخدم:", "User:"), dto.Supplier?.Name ?? "-");
            AddInfo(UiText.T("ملاحظات:", "Notes:"), dto.Notes ?? "");

            doc.Blocks.Add(infoTable);
            doc.Blocks.Add(new Paragraph(new Run(" ")));

            // ============ ITEMS TABLE ================
            Paragraph itemsHeader = new Paragraph
            {
                TextAlignment = TextAlignment.Right,
                FontWeight = FontWeights.Bold,
                FontSize = 20
            };
            itemsHeader.Inlines.Add(UiText.T("تفاصيل المنتجات", "Product Details"));
            doc.Blocks.Add(itemsHeader);

            Table itemsTable = new Table();
            itemsTable.CellSpacing = 0;

            string[] headers =
            {
                UiText.T("المنتج", "Product"),
                UiText.T("الوحدة", "Unit"),
                UiText.T("الكمية", "Quantity"),
                UiText.T("سعر الشراء", "Purchase Price"),
                UiText.T("سعر البيع", "Sale Price"),
                UiText.T("تاريخ الانتهاء", "Expiry Date")
            };

            foreach (var _ in headers)
                itemsTable.Columns.Add(new TableColumn());

            TableRowGroup itemsGroup = new TableRowGroup();
            itemsTable.RowGroups.Add(itemsGroup);

            // HEADER ROW
            TableRow headerRow = new TableRow();
            foreach (var h in headers)
            {
                headerRow.Cells.Add(new TableCell(new Paragraph(new Run(h)))
                {
                    FontWeight = FontWeights.Bold,
                    Padding = new Thickness(5),
                    BorderBrush = Brushes.Black,
                    BorderThickness = new Thickness(0, 0, 0, 1)
                });
            }
            itemsGroup.Rows.Add(headerRow);

            // DATA ROWS
            foreach (var item in dto.Items.OrderBy(i => i.Product.Name))
            {
                var row = new TableRow();

                row.Cells.Add(new TableCell(new Paragraph(new Run(item.Product?.Name ?? ""))) { Padding = new Thickness(5) });
                row.Cells.Add(new TableCell(new Paragraph(new Run(item.ProductUnit?.Unit?.Name ?? ""))) { Padding = new Thickness(5) });
                row.Cells.Add(new TableCell(new Paragraph(new Run(item.Quantity.ToString()))) { Padding = new Thickness(5) });
                row.Cells.Add(new TableCell(new Paragraph(new Run(item.PurchasePrice.ToString("N3")))) { Padding = new Thickness(5) });
                row.Cells.Add(new TableCell(new Paragraph(new Run(item.SalePrice.ToString("N3")))) { Padding = new Thickness(5) });
                row.Cells.Add(new TableCell(
                    new Paragraph(
                        new Run(item.ExpiryDate?.ToString("yyyy/MM/dd") ?? "-")
                    ))
                {
                    Padding = new Thickness(5)
                });

                itemsGroup.Rows.Add(row);
            }

            doc.Blocks.Add(itemsTable);

            // ============ FOOTER ================
            doc.Blocks.Add(new Paragraph(new Run("\n________________________________________________________")));

            var footer = new Paragraph
            {
                TextAlignment = TextAlignment.Left,
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 20, 0, 0)
            };
            footer.Inlines.Add(UiText.T("توقيع الموظف: ________________________", "Employee Signature: ________________________"));
            UiText.ApplyDocument(doc);

            doc.Blocks.Add(footer);

            // PRINT
            PrintDialog dialog = new PrintDialog();
            if (dialog.ShowDialog() == true)
            {
                IDocumentPaginatorSource dps = doc;
                dialog.PrintDocument(dps.DocumentPaginator, "Print Stock Out A4");
            }
        }

        private async void PrintBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_currentDocumentId == null)
                return;

            var doc = await _stockDocumentService.GetFullDocumentByIdAsync(_currentDocumentId.Value);

            if (doc == null)
            {
                MessageBox.Show(UiText.T("السند غير موجود.", "The document was not found."), UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            else
            {

                SaveStockOutPdf(doc);
                MessageBox.Show(UiText.T("تم إلغاء العملية.", "The operation was cancelled."), UiText.T("إلغاء", "Cancelled"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;

            }


            
        }
        private void SaveStockOutPdf(StockDocumentReadDto doc)
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "PDF File (*.pdf)|*.pdf",
                FileName = $"StockOut_{doc.DocumentNumber}.pdf"
            };

            if (dlg.ShowDialog() == true)
            {
                // Full path selected by user
                var path = dlg.FileName;

                // Create the PDF
                PdfGenerator.StockOut(doc, path);

                MessageBox.Show(UiText.T("تم حفظ ملف PDF بنجاح.", "The PDF file was saved successfully."),
                    UiText.T("تم الحفظ", "Saved"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                // Open file after saving
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true
                });
            }

        }




        private void NewStockOutBtn_Click(object sender, RoutedEventArgs e)
        {
            ClearForm();
            PrintBtn.Visibility = Visibility.Collapsed;  // 🔥 Show Print Button
            NewStockOutBtn.Visibility = Visibility.Collapsed;


        }


        #endregion


        #region Search Daialog about stock  


        private async void SearchStockBtn_Click(object sender, RoutedEventArgs e)
        {
            var searchWindow = new SearchStockInWindow(_stockDocumentService, false)
            {
                Owner = this
            };

            if (searchWindow.ShowDialog() == true)
            {
                await LoadSelectedStockInWithLoadingAsync(searchWindow.Result);
            }
        }


        private async Task LoadSelectedStockInWithLoadingAsync(StockDocumentReadDto doc)
        {
            _loadingService.Show();
            try
            {
                await Task.Delay(1);
                LoadSelectedStockIn(doc);
            }
            finally
            {
                _loadingService.Hide();
            }
        }

        private void LoadSelectedStockIn(StockDocumentReadDto doc)
        {
            ClearForm();

            _currentDocumentId = doc.Id;                 // <-- critical
            _originalItems = doc.Items.ToList();         // <-- for adjusting stock differences
            _originalOperationType = doc.OperationType;
            WarehouseComboBox.SelectedValue = doc.WarehouseId;

            VoucherNumberTxt.Text = doc.DocumentNumber;
            DatePickerInvoice.SelectedDate = doc.CreatedDate;
            NotesTxt.Text = doc.Notes;
            PaymentTypeComboBox.SelectedIndex = PaymentTypeComboBox.Items
                .OfType<ComboBoxItem>()
                .ToList()
                .FindIndex(item => item.Tag?.ToString() == ((int)(doc.PaymentType ?? PaymentType.Cash)).ToString());
            SupplierComboBox.SelectedValue = doc.SupplierId;
            CustomerComboBox.SelectedValue = doc.CustomerId;
            var reasonKey = doc.ReferenceNumber?.StartsWith("STOCK_OUT_REASON:", StringComparison.OrdinalIgnoreCase) == true
                ? doc.ReferenceNumber["STOCK_OUT_REASON:".Length..]
                : "Other";
            SelectReason(reasonKey);

            Items.Clear();
            _itemUnits.Clear();

            foreach (var item in doc.Items)
            {
                var stockItem = new StockItemWriteDto
                {
                    Id = item.Id,
                    ProductId = item.ProductId,
                    ProductName = item.Product?.Name,
                    ProductUnitId = item.ProductUnitId,
                    UnitName = item.ProductUnit?.Unit?.Name,
                    Quantity = item.Quantity,
                    PurchasePrice = item.PurchasePrice,
                    SalePrice = item.SalePrice,
                    ExpiryDate = item.ExpiryDate,
                    CreatedDate = item.CreatedDate,
                    UpdatedDate = item.UpdatedDate
                };

                Items.Add(stockItem);
                _itemUnits[stockItem] = item.ProductUnitId;
            }

            ProductsGrid.Items.Refresh();
            PrintBtn.Visibility = Visibility.Visible;
            NewStockOutBtn.Visibility = Visibility.Visible;
        }






        #endregion
    }
}






