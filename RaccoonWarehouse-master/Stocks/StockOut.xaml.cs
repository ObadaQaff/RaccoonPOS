using RaccoonWarehouse.Core.Interface;
using RaccoonWarehouse.Data;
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
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Helpers.pdf;
using RaccoonWarehouse.Helpers.Pdf;
using RaccoonWarehouse.Invoices;
using RaccoonWarehouse.Helpers;
using RaccoonWarehouse.Navigation;
using RaccoonWarehouse.Domain.Users.DTOs;
using System;
using System.Globalization;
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
        // Full supplier list; the combo box shows a filtered copy while typing (same as the purchase invoice).
        private List<UserReadDto> _allSuppliers = new();
        // Stock available per (product, unit), captured when a line is added from the F1 search.
        // Used to validate quantity edits in the grid; lines from an opened old voucher are checked by FEFO on save.
        private readonly Dictionary<(int ProductId, int ProductUnitId), decimal> _availableByUnit = new();
        private readonly IProductService _productService;
        private readonly IProductUnitService _productUnitService;
        private readonly IStockDocumentService _stockDocumentService;
        private readonly IUserService _userService;
        private readonly IWarehouseService _warehouseService;
        private readonly ILoadingService _loadingService;
        private readonly IUOW _uow;
        private readonly ApplicationDbContext _db;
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
        private const string StockOperationsArea = "Inventory.StockOperations";
        private readonly IPermissionService _permissions;

        // Saving a stock document creates it and posts its stock movements in one step.
        private bool CanSaveStockDocument =>
            _permissions.Can(StockOperationsArea, PermissionOperation.Post)
            && _permissions.Can(StockOperationsArea, _currentDocumentId.HasValue ? PermissionOperation.Edit : PermissionOperation.Create);

        private bool EnsureCanSaveStockDocument()
        {
            if (CanSaveStockDocument) return true;
            MessageBox.Show(
                UiText.T("ليس لديك صلاحية لتنفيذ هذه العملية.", "You do not have permission to perform this operation."),
                UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        public StockOut(
            IUserService userService,
            IProductService productService,
            IProductUnitService productUnitService,
            IStockDocumentService stockDocumentService,
            IStockService stockService,
            IStockTransactionService stockTransactionService,
            IWarehouseService warehouseService,
            ILoadingService loadingService,
            IUOW uow,
            ApplicationDbContext db,
            IPermissionService permissions)
        {
            _permissions = permissions;
            _uow = uow;
            _db = db;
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
            EditableDocumentGrid.FillShortcutsHint(ShortcutsHintPanel, deleteRemovesLine: true);
            if (!_permissions.Can(StockOperationsArea, PermissionOperation.Post)
                || (!_permissions.Can(StockOperationsArea, PermissionOperation.Create) && !_permissions.Can(StockOperationsArea, PermissionOperation.Edit)))
                SaveStockOutBtn.Visibility = Visibility.Collapsed;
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




        private async void StockOut_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F1)
            {
                SearchProductBtn_Click(this, new RoutedEventArgs());
                e.Handled = true;
                return;
            }

            if (e.Key == Key.F3)
            {
                e.Handled = true;
                await OpenSelectedProductCardAsync();
                return;
            }

            if (e.Key == Key.F2)
            {
                SaveStockOutBtn_Click(SaveStockOutBtn, new RoutedEventArgs());
                e.Handled = true;
                return;
            }

            // Delete removes the selected row only while the products grid has focus,
            // so the Delete key keeps working inside text boxes (notes, voucher number).
            if (e.Key == Key.Delete
                && ProductsGrid.IsKeyboardFocusWithin
                && Keyboard.FocusedElement is not TextBox
                && ProductsGrid.SelectedItem is StockItemWriteDto selected)
            {
                Items.Remove(selected);
                _itemUnits.Remove(selected);
                EditableDocumentGrid.RefreshItems(ProductsGrid);
                e.Handled = true;
            }
        }

        // Warms the shared product catalog (same as the purchase invoice) so the first F1 search is instant.
        // A catalog failure must not block this screen; the search window reports its own load error.
        private async Task WarmProductCatalogAsync()
        {
            try { await ProductSearchWindow.WarmCatalogCacheAsync(_stockService); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[StockOut] Catalog warm-up failed: {ex}"); }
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
                var catalogWarmTask = WarmProductCatalogAsync();

                VoucherNumberTxt.Text = GenerateDocumentNumber();
                DatePickerInvoice.SelectedDate = DateTime.Now;
                var warehouses = await _warehouseService.GetAllAsync();
                WarehouseComboBox.ItemsSource = warehouses.Data;
                WarehouseComboBox.DisplayMemberPath = "Name";
                WarehouseComboBox.SelectedValuePath = "Id";
                RaccoonWarehouse.Helpers.WarehousePicker.Apply(WarehouseComboBox);
                var users = await _userService.GetAllAsync();
                SetSupplierSource(users.Data);
                CustomerComboBox.ItemsSource = users.Data?.OrderBy(user => user.Name).ToList();
                CustomerComboBox.DisplayMemberPath = "Name";
                CustomerComboBox.SelectedValuePath = "Id";
                SelectReason("Damage");
                PaymentTypeComboBox.SelectedIndex = 0;
                // Products are picked through the F1 search window; no product list is preloaded here.
                await catalogWarmTask;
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
            if (!EnsureCanSaveStockDocument()) return;
            // Commit a cell that is still being edited so its value is saved.
            ProductsGrid.CommitEdit(DataGridEditingUnit.Cell, true);
            ProductsGrid.CommitEdit(DataGridEditingUnit.Row, true);

            var loadingShown = false;
            var transactionStarted = false;
            var committed = false;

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

                // A saved document stays as it is, like stock-in: its quantities have already left the stock.
                if (_currentDocumentId != null)
                {
                    MessageBox.Show(
                        UiText.T("لا يمكن تعديل سند إخراج محفوظ. لتصحيح الكمية استخدم شاشة تسوية المخزون، ولسند جديد اضغط «سند جديد».",
                            "A saved stock-out document cannot be edited. Use the stock adjustment window to correct quantities, or press New for a new document."),
                        UiText.T("تعديل محظور", "Edit blocked"),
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
                if (!isUpdate && (DatePickerInvoice.SelectedDate?.Date ?? DateTime.Today) > DateTime.Today)
                {
                    HideLoadingIfShown();
                    MessageBox.Show(UiText.T("تاريخ السند لا يمكن أن يكون في المستقبل.", "The document date cannot be in the future."), UiText.T("تنبيه", "Notice"));
                    return;
                }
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
                    CreatedDate = isUpdate ? _originalItems.FirstOrDefault()?.CreatedDate ?? DateTime.Now : GetDocumentDate(),
                    UpdatedDate = DateTime.Now
                };

                // Document, journal and stock movements are saved as one unit: all or nothing.
                await using var saveTransaction = await _uow.BeginTransactionAsync();
                transactionStarted = true;

                if (!isUpdate)
                {
                    // ============= CREATE =============
                    var result = await _stockDocumentService.CreateAsync(documentDto);
                    if (!result.Success)
                    {
                        HideLoadingIfShown();
                        MessageBox.Show(result.Message ?? UiText.T("تعذر حفظ سند الإخراج.", "The stock-out document could not be saved."),
                            UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }

                    if (result.Success)
                    {
                        var movementResult = await _stockService.PostMovementsAsync(
                            BuildStockMovements(expandedItems, TransactionType.Adjustment, $"Stock out document #{documentDto.DocumentNumber}", movementMultiplier,
                                stockDocumentId: result.Data?.Id, referenceNumber: documentDto.DocumentNumber));
                        if (!movementResult.Success)
                        {
                            HideLoadingIfShown();
                            MessageBox.Show(movementResult.Message ?? UiText.T("فشل تحديث المخزون.", "Failed to update stock."), UiText.T("خطأ", "Error"));
                            return;
                        }
                        _currentDocumentId = result.Data?.Id;
                    }


                    await saveTransaction.CommitAsync();
                    committed = true;

                    HideLoadingIfShown();
                    MessageBox.Show(UiText.T("تم إنشاء السند بنجاح.", "The document was created successfully."), UiText.T("نجاح", "Success"),
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    // ============= UPDATE =============
                    var result = await _stockDocumentService.UpdateAsync(documentDto);
                    if (!result.Success)
                    {
                        HideLoadingIfShown();
                        MessageBox.Show(result.Message ?? UiText.T("تعذر تعديل سند الإخراج.", "The stock-out document could not be updated."),
                            UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }

                    if (result.Success)
                    {
                        // 1️⃣ Return original quantities to stock (reverse)
                        var reverseResult = await _stockService.PostMovementsAsync(
                            BuildStockMovements(_originalItems, TransactionType.Adjustment, $"Reverse stock out document #{documentDto.DocumentNumber}",
                                multiplier: _originalOperationType == StockOutOperationType.CustomerSaleReturn ? -1m : 1m,
                                stockDocumentId: _currentDocumentId, referenceNumber: documentDto.DocumentNumber));
                        if (!reverseResult.Success)
                        {
                            HideLoadingIfShown();
                            MessageBox.Show(reverseResult.Message ?? UiText.T("فشل عكس حركة المخزون.", "Failed to reverse the stock movement."), UiText.T("خطأ", "Error"));
                            return;
                        }
               
                        // 2️⃣ Add new quantities
                        var applyResult = await _stockService.PostMovementsAsync(
                            BuildStockMovements(expandedItems, TransactionType.Adjustment, $"Update stock out document #{documentDto.DocumentNumber}", movementMultiplier,
                                stockDocumentId: _currentDocumentId, referenceNumber: documentDto.DocumentNumber));
                        if (!applyResult.Success)
                        {
                            HideLoadingIfShown();
                            MessageBox.Show(applyResult.Message ?? UiText.T("فشل تحديث حركة المخزون.", "Failed to update the stock movement."), UiText.T("خطأ", "Error"));
                            return;
                        }
                    }

                    await saveTransaction.CommitAsync();
                    committed = true;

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
                if (transactionStarted && !committed)
                    _db.ChangeTracker.Clear();
                HideLoadingIfShown();
            }
        }
        private void ClearForm()
        {
            VoucherNumberTxt.Text = GenerateDocumentNumber();
            DatePickerInvoice.SelectedDate = DateTime.Now;
            RaccoonWarehouse.Helpers.WarehousePicker.Reset(WarehouseComboBox);
            ResetSupplierFilter();
            SupplierComboBox.SelectedIndex = -1;
            CustomerComboBox.SelectedIndex = -1;
            SelectReason("Damage");
            PaymentTypeComboBox.SelectedIndex = 0;

            NotesTxt.Text = "";
            Items.Clear();
            _itemUnits.Clear();
            _availableByUnit.Clear();
            _currentDocumentId = null;
            _originalItems.Clear();
            _originalOperationType = StockOutOperationType.Damage;


            EditableDocumentGrid.RefreshItems(ProductsGrid);
        }
        private string GenerateDocumentNumber()
        {
            // Example: prefix + current timestamp or sequential number
            string prefix = "DOC";
            string datePart = DateTime.Now.ToString("yyyyMMddHHmmss");
            return $"{prefix}-{datePart}";
        }

        // The chosen day with the current time; today when nothing is picked.
        private DateTime GetDocumentDate()
        {
            var now = DateTime.Now;
            var day = DatePickerInvoice.SelectedDate?.Date ?? now.Date;
            return day == now.Date ? now : day.Add(now.TimeOfDay);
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
            decimal multiplier = -1m,
            int? stockDocumentId = null,
            string? referenceNumber = null)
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
                    StockDocumentId = stockDocumentId,
                    ReferenceNumber = referenceNumber,
                    Notes = notes
                };
            }
        }

        private IEnumerable<StockMovementPostDto> BuildStockMovements(
            IEnumerable<StockItemReadDto> items,
            TransactionType transactionType,
            string notes,
            decimal multiplier = -1m,
            int? stockDocumentId = null,
            string? referenceNumber = null)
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
                    StockDocumentId = stockDocumentId,
                    ReferenceNumber = referenceNumber,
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
                // Same full catalog search as the purchase invoice (all words, barcode, supplier filter).
                var searchWindow = new PurchaseProductSearchWindow(
                    _productService,
                    _stockService,
                    async row => await AddProductFromSearchAsync(row),
                    supplierId: SupplierComboBox.SelectedValue is int supplierId && supplierId > 0 ? supplierId : null,
                    onlyInStock: true)
                {
                    Owner = this
                };

                EditableDocumentGrid.ShowSearchDialog(searchWindow, ProductsGrid, Items, QuantityColumn);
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
            var isCustomerSaleReturn = GetSelectedOperationType() == StockOutOperationType.CustomerSaleReturn;
            if (!isCustomerSaleReturn && availableQty <= 0)
            {
                MessageBox.Show(
                    UiText.T("هذا المنتج/الوحدة غير متوفر حالياً في المخزون.", "This product/unit is currently unavailable in stock."),
                    UiText.T("تنبيه", "Notice"));
                return false;
            }

            // The requested quantity plus what is already on this voucher for the same unit
            // must not exceed what is in stock (all lots of that unit).
            var requestedQty = row.Quantity > 0m ? row.Quantity : 1m;
            var alreadyOnVoucher = Items
                .Where(existing => existing.ProductId == row.Product.Id && existing.ProductUnitId == row.ProductUnitId)
                .Sum(existing => existing.Quantity);
            if (!isCustomerSaleReturn && requestedQty + alreadyOnVoucher > availableQty)
            {
                var remaining = Math.Max(0m, availableQty - alreadyOnVoucher);
                MessageBox.Show(
                    UiText.T($"الكمية المطلوبة أكبر من المتوفر. المتوفر: {remaining:0.###}",
                        $"The requested quantity is greater than the available stock. Available: {remaining:0.###}"),
                    UiText.T("تنبيه", "Notice"));
                return false;
            }

            var quantityPerUnit = unit.QuantityPerUnit > 0m ? unit.QuantityPerUnit : 1m;
            var item = new StockItemWriteDto
            {
                ProductId = row.Product.Id,
                ProductUnitId = row.ProductUnitId,
                Quantity = requestedQty,
                QuantityPerUnitSnapshot = quantityPerUnit,
                BaseQuantity = requestedQty * quantityPerUnit,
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
            _availableByUnit[(row.Product.Id, row.ProductUnitId)] = availableQty;
            EditableDocumentGrid.RefreshItems(ProductsGrid);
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
                        EditableDocumentGrid.RefreshItems(ProductsGrid);
                    }
                }
            }
        }

        private void BackBtn_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }


        #region AddProductHandle 


      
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
            if (!_permissions.Can(StockOperationsArea, PermissionOperation.Print)) return;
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
            => RaccoonWarehouse.Helpers.Pdf.DocumentPrintRuntime.Preview(new RaccoonWarehouse.Helpers.Pdf.Reports.StockOutReportDocument(doc), this);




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
            var searchWindow = new SearchStockInWindow(_stockDocumentService, false, _productService, _stockService, _userService, _allSuppliers)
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
            // Customer returns are no longer recorded here; an old one would reopen under the wrong reason.
            if (doc.OperationType == StockOutOperationType.CustomerSaleReturn)
            {
                MessageBox.Show(
                    UiText.T("هذا مرتجع بيع قديم من سند الإخراج ولا يمكن تعديله. سجّل المرتجعات من شاشة مرتجع المبيعات.",
                        "This is an old customer return from stock-out and cannot be edited. Record returns from the sales return screen."),
                    UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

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
            ResetSupplierFilter();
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

            EditableDocumentGrid.RefreshItems(ProductsGrid);
            PrintBtn.Visibility = Visibility.Visible;
            NewStockOutBtn.Visibility = Visibility.Visible;
        }





        #region Supplier filter (same behaviour as the purchase invoice)

        private void SetSupplierSource(IEnumerable<UserReadDto>? users)
        {
            _allSuppliers = (users ?? Enumerable.Empty<UserReadDto>())
                .GroupBy(user => user.Id)
                .Select(group => group.First())
                .OrderBy(user => user.Name)
                .ToList();
            SupplierComboBox.DisplayMemberPath = "Name";
            SupplierComboBox.SelectedValuePath = "Id";
            SupplierComboBox.ItemsSource = _allSuppliers;
        }

        // Puts the full list back before selecting a supplier by id (a filtered list may not contain it).
        private void ResetSupplierFilter()
        {
            if (!ReferenceEquals(SupplierComboBox.ItemsSource, _allSuppliers))
                SupplierComboBox.ItemsSource = _allSuppliers;
        }

        private void SupplierComboBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            SupplierComboBox.SelectedItem = null;
            Dispatcher.BeginInvoke(new Action(() => FilterSupplierList(SupplierComboBox.Text)), System.Windows.Threading.DispatcherPriority.Input);
        }

        private void SupplierComboBox_KeyUp(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Back || e.Key == Key.Delete)
            {
                SupplierComboBox.SelectedItem = null;
                FilterSupplierList(SupplierComboBox.Text);
            }
        }

        private void FilterSupplierList(string text)
        {
            if (_allSuppliers == null) return;

            var filtered = _allSuppliers
                .Where(c => c.Name != null &&
                            c.Name.Contains(text, StringComparison.OrdinalIgnoreCase))
                .ToList();

            SupplierComboBox.ItemsSource = filtered;
            SupplierComboBox.SelectedItem = null;
            SupplierComboBox.SelectedIndex = -1;
            SupplierComboBox.Text = text;
            SupplierComboBox.IsDropDownOpen = filtered.Count > 0;
        }

        #endregion

        #region Editable products grid (same keyboard behaviour as the purchase invoice)

        private void ProductsGrid_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            EditableDocumentGrid.HandlePreviewKeyDown(ProductsGrid, Items, e);
        }

        private void ProductsGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
        {
            if (e.EditAction != DataGridEditAction.Commit || e.Row.Item is not StockItemWriteDto line)
                return;

            var property = (e.Column as DataGridBoundColumn)?.Binding is System.Windows.Data.Binding binding
                ? binding.Path?.Path : null;

            if (e.EditingElement is TextBox textBox)
            {
                if (property == nameof(StockItemWriteDto.Quantity))
                {
                    if (!EditableDocumentGrid.TryParseDecimal(textBox.Text, out var quantity) || quantity <= 0)
                    {
                        MessageBox.Show(UiText.T("الكمية يجب أن تكون أكبر من صفر.", "Quantity must be greater than zero."), UiText.T("تنبيه", "Notice"));
                        textBox.Text = line.Quantity.ToString("0.######", CultureInfo.InvariantCulture);
                    }
                    else if (GetSelectedOperationType() != StockOutOperationType.CustomerSaleReturn
                             && _availableByUnit.TryGetValue((line.ProductId, line.ProductUnitId), out var availableQty)
                             && quantity + Items.Where(other => !ReferenceEquals(other, line)
                                                                && other.ProductId == line.ProductId
                                                                && other.ProductUnitId == line.ProductUnitId)
                                                 .Sum(other => other.Quantity) > availableQty)
                    {
                        var otherLines = Items.Where(other => !ReferenceEquals(other, line)
                                                              && other.ProductId == line.ProductId
                                                              && other.ProductUnitId == line.ProductUnitId)
                                              .Sum(other => other.Quantity);
                        var remaining = Math.Max(0m, availableQty - otherLines);
                        MessageBox.Show(
                            UiText.T($"الكمية المطلوبة أكبر من المتوفر. المتوفر: {remaining:0.###}",
                                $"The requested quantity is greater than the available stock. Available: {remaining:0.###}"),
                            UiText.T("تنبيه", "Notice"));
                        textBox.Text = line.Quantity.ToString("0.######", CultureInfo.InvariantCulture);
                    }
                    else
                    {
                        line.Quantity = quantity;
                        line.BaseQuantity = quantity * (line.QuantityPerUnitSnapshot > 0 ? line.QuantityPerUnitSnapshot : 1m);
                        textBox.Text = quantity.ToString("0.######", CultureInfo.InvariantCulture);
                    }
                }
                else if (property == nameof(StockItemWriteDto.PurchasePrice))
                {
                    if (!EditableDocumentGrid.TryParseDecimal(textBox.Text, out var price) || price < 0)
                    {
                        MessageBox.Show(UiText.T("سعر الشراء يجب أن يكون رقماً غير سالب.", "Purchase price must be a non-negative number."), UiText.T("تنبيه", "Notice"));
                        textBox.Text = line.PurchasePrice.ToString("0.000", CultureInfo.InvariantCulture);
                    }
                    else
                    {
                        line.PurchasePrice = price;
                        textBox.Text = price.ToString("0.000", CultureInfo.InvariantCulture);
                    }
                }
            }

            // StockItemWriteDto does not raise change notifications, so refresh after the commit.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!IsLoaded)
                    return;

                // No Items.Refresh() here: it rebuilt every row after each committed cell, which closed
                // the cell that Enter had just opened and took the keyboard focus out of the grid.
                EditableDocumentGrid.RefreshRowCells(ProductsGrid, line);
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        // ===================== Unit list of a grid line =====================

        // The unit cell was opened: load the product's units once, then show the list.
        private async void LineUnitComboBox_Loaded(object sender, RoutedEventArgs e)
        {
            if (sender is not ComboBox comboBox
                || comboBox.DataContext is not StockItemWriteDto line
                || line.ProductId <= 0)
                return;

            try
            {
                if (line.Units.Count == 0)
                {
                    var productId = line.ProductId;
                    var unitsResult = await _productUnitService
                        .GetAllWriteDtoWithFilteringAndIncludeAsync(
                            pu => pu.ProductId == productId,
                            pu => pu.Unit);

                    if (line.Units.Count == 0 && unitsResult?.Data != null)
                    {
                        foreach (var unit in unitsResult.Data)
                            line.Units.Add(unit);
                    }
                }

                // Same unit as the line, so this does not count as a change.
                comboBox.SelectedValue = line.ProductUnitId;
                if (comboBox.IsLoaded && comboBox.Items.Count > 1)
                    comboBox.IsDropDownOpen = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("حدث خطأ أثناء تحميل الوحدات", "An error occurred while loading units")}: {ex.Message}",
                                UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // Another unit was picked for the line: check the stock of that unit (same check as adding
        // a line), then the line takes that unit's factor and prices.
        private async void LineUnitComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // Do not let the list's selection event reach the grid.
            e.Handled = true;

            if (sender is not ComboBox comboBox
                || comboBox.DataContext is not StockItemWriteDto line
                || e.AddedItems.Count == 0
                || e.AddedItems[0] is not ProductUnitWriteDto unit
                || unit.Id <= 0
                || unit.Id == line.ProductUnitId)
                return;

            try
            {
                var productId = line.ProductId;
                var unitId = unit.Id;
                var stockResult = await _stockService.GetAllWithFilteringAndIncludeAsync(
                    s => s.ProductId == productId && s.ProductUnitId == unitId && s.Quantity > 0);
                var availableQty = stockResult.Data?.Sum(s => s.Quantity) ?? 0m;

                if (!IsLoaded || !Items.Contains(line) || unit.Id == line.ProductUnitId)
                    return;

                var isCustomerSaleReturn = GetSelectedOperationType() == StockOutOperationType.CustomerSaleReturn;
                var otherLines = Items
                    .Where(other => !ReferenceEquals(other, line)
                                    && other.ProductId == line.ProductId
                                    && other.ProductUnitId == unit.Id)
                    .Sum(other => other.Quantity);

                if (!isCustomerSaleReturn && availableQty <= 0)
                {
                    MessageBox.Show(
                        UiText.T("هذا المنتج/الوحدة غير متوفر حالياً في المخزون.", "This product/unit is currently unavailable in stock."),
                        UiText.T("تنبيه", "Notice"));
                    if (comboBox.IsLoaded)
                        ProductsGrid.CancelEdit(DataGridEditingUnit.Cell);
                    return;
                }

                if (!isCustomerSaleReturn && line.Quantity + otherLines > availableQty)
                {
                    var remaining = Math.Max(0m, availableQty - otherLines);
                    MessageBox.Show(
                        UiText.T($"الكمية المطلوبة أكبر من المتوفر. المتوفر: {remaining:0.###}",
                            $"The requested quantity is greater than the available stock. Available: {remaining:0.###}"),
                        UiText.T("تنبيه", "Notice"));
                    if (comboBox.IsLoaded)
                        ProductsGrid.CancelEdit(DataGridEditingUnit.Cell);
                    return;
                }

                var quantityPerUnit = unit.QuantityPerUnit > 0m ? unit.QuantityPerUnit : 1m;
                line.ProductUnitId = unit.Id;
                line.UnitName = unit.Unit?.Name ?? line.UnitName;
                line.QuantityPerUnitSnapshot = quantityPerUnit;
                line.BaseQuantity = line.Quantity * quantityPerUnit;
                line.PurchasePrice = unit.PurchasePrice;
                line.SalePrice = unit.SalePrice;
                line.LineDiscountAmount = Math.Min(line.LineDiscountAmount, Math.Max(0m, line.Quantity * line.PurchasePrice));
                _itemUnits[line] = unit.Id;
                _availableByUnit[(line.ProductId, unit.Id)] = availableQty;

                // The stock check takes a moment: when the keyboard has already moved to another cell,
                // the list is gone and the edit open now is that cell's, so it is left alone.
                if (comboBox.IsLoaded)
                    ProductsGrid.CommitEdit(DataGridEditingUnit.Cell, true);
                EditableDocumentGrid.RefreshRowCells(ProductsGrid, line);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("حدث خطأ أثناء تغيير الوحدة", "An error occurred while changing the unit")}: {ex.Message}",
                                UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
                if (comboBox.IsLoaded)
                    ProductsGrid.CancelEdit(DataGridEditingUnit.Cell);
            }
        }

        private async Task OpenSelectedProductCardAsync()
        {
            ProductsGrid.CommitEdit(DataGridEditingUnit.Cell, true);
            ProductsGrid.CommitEdit(DataGridEditingUnit.Row, true);

            var line = ProductsGrid.CurrentItem as StockItemWriteDto
                ?? ProductsGrid.SelectedItem as StockItemWriteDto;
            if (line == null || line.ProductId <= 0)
            {
                MessageBox.Show(
                    UiText.T("يجب تحديد الصنف قبل التحديث.", "Select a product before updating."),
                    UiText.T("تنبيه", "Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            await WindowManager.ShowDialogAsync<global::RaccoonWarehouse.Products.UpdateProduct>(
                WindowSizeType.MediumRectangle,
                window => window.Initialize(line.ProductId));
        }

        #endregion

        private void ProductsGrid_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            var scrollViewer = FindParent<ScrollViewer>(ProductsGrid);
            if (scrollViewer == null)
                return;

            scrollViewer.ScrollToVerticalOffset(scrollViewer.VerticalOffset - e.Delta);
            e.Handled = true;
        }

        private static T? FindParent<T>(DependencyObject child) where T : DependencyObject
        {
            var parent = VisualTreeHelper.GetParent(child);
            while (parent != null)
            {
                if (parent is T match)
                    return match;

                parent = VisualTreeHelper.GetParent(parent);
            }

            return null;
        }


        #endregion
    }
}






