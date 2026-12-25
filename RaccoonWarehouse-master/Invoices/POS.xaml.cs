#region Usings
using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Cashers;
using RaccoonWarehouse.Application.Service.CustomerRequests;
using RaccoonWarehouse.CustomerRequests;
using RaccoonWarehouse.LostCustomers;
using RaccoonWarehouse.Application.Service.FinancialTransactions;
using RaccoonWarehouse.Application.Service.Accounting;
using RaccoonWarehouse.Application.Service.Invoices;
using RaccoonWarehouse.Application.Service.Products;
using RaccoonWarehouse.Application.Service.ProductUnits;
using RaccoonWarehouse.Application.Service.Sales;
using RaccoonWarehouse.Application.Service.Stocks;
using RaccoonWarehouse.Application.Service.StockTransactions;
using RaccoonWarehouse.Application.Service.StockDocuments;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Application.Service.Units;
using RaccoonWarehouse.Application.Service.Settings;
using RaccoonWarehouse.Auth;
using RaccoonWarehouse.Common;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse;
using RaccoonWarehouse.Domain.Cashiers;
using RaccoonWarehouse.Domain.Cashiers.DTOs;
using RaccoonWarehouse.Domain.Checks.DTOs;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.FinancialTransactions.DTOs;
using RaccoonWarehouse.Domain.InvoiceLines.DTOs;
using RaccoonWarehouse.Domain.Invoices;
using RaccoonWarehouse.Domain.Invoices.DTOs;
using RaccoonWarehouse.Domain.Products.DTOs;
using RaccoonWarehouse.Domain.Products;
using RaccoonWarehouse.Domain.ProductUnits;
using RaccoonWarehouse.Domain.ProductUnits.DTOs;
using RaccoonWarehouse.Domain.POS.DTOs;
using RaccoonWarehouse.Domain.Stock;
using RaccoonWarehouse.Domain.Stock.DTOs;
using RaccoonWarehouse.Domain.StockTransactions.DTOs;
using RaccoonWarehouse.Domain.StockDocuments.DTOs;
using RaccoonWarehouse.Domain.StockItems.DTOs;
using RaccoonWarehouse.Domain.Settings;
using RaccoonWarehouse.Domain.SubCategories.DTOs;
using RaccoonWarehouse.Domain.Users.DTOs;
using RaccoonWarehouse.Domain.Units.DTOs;
using RaccoonWarehouse.Domain.Units;
using RaccoonWarehouse.FinancialTransactions;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Helpers.Pdf;
using RaccoonWarehouse.Helpers.Pdf.Reports;
using RaccoonWarehouse.Navigation;
using RaccoonWarehouse.POS;
using RaccoonWarehouse.Products;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using MessageBox = RaccoonWarehouse.Common.Diagnostics.LoggedMessageBox;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Threading;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using UnitListKeyboard = RaccoonWarehouse.Helpers.UnitListKeyboard;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using System.Windows.Shapes;
using System.Windows.Threading;
#endregion
namespace RaccoonWarehouse.Invoices
{
    public partial class POS : Window
    {
        // POS workflow map:
        // 1. Window/session initialization and draft invoice state
        // 2. Product browse, barcode lookup, and product suggestions
        // 3. Invoice-line editing, units, pricing, totals, and focus recovery
        // 4. Stock availability and FEFO allocation
        // 5. Customer, return, and exchange workflows
        // 6. Checkout validation, payment, financial posting, and printing
        // 7. Held invoices, reports, cashier session, and shared UI helpers

        private sealed class ReturnInvoiceLine : InvoiceLineWriteDto
        {
            private decimal _displayQuantity;
            private decimal _returnedQuantity;

            public new decimal Quantity
            {
                get => _displayQuantity;
                set
                {
                    if (_displayQuantity == value)
                        return;

                    _displayQuantity = value;
                    OnPropertyChanged();
                }
            }

            public decimal ReturnedQuantity
            {
                get => _returnedQuantity;
                set
                {
                    if (_returnedQuantity == value)
                        return;

                    _returnedQuantity = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(LineTotal));
                    OnPropertyChanged(nameof(DisplayUnitPrice));
                }
            }

            public decimal ReturnableQuantity { get; set; }

            // Filled only for a unit that is sold in pieces; zero parts means an ordinary line.
            // The limit is the total number of pieces. Pieces sold as pieces go back first at the
            // piece price; the rest opens a sold unit at the unit price divided by its pieces.
            public decimal RetailPartsPerUnit { get; set; }
            public decimal RetailWholeUnitPrice { get; set; }
            public decimal RetailPiecePrice { get; set; }
            public decimal RetailWholeUnitCost { get; set; }
            public decimal RetailPieceCost { get; set; }
            public decimal ReturnablePackPieces { get; set; }
            public decimal ReturnableLoosePieces { get; set; }
            public bool IsRetailLine => RetailPartsPerUnit >= 2m;

            // UnitPrice holds an equivalent price for the W.PPP quantity; show the piece price instead.
            // A line that returns pieces shows the price actually refunded per piece.
            public new decimal DisplayUnitPrice => RetailPiecePriceSnapshot
                ?? (RetailPiecePrice > 0m ? RetailPiecePrice : UnitPrice);

            // Return quantities are entered as positive user input, but the
            // displayed line amount must clearly represent an outgoing return.
            public new decimal LineTotal => -(ReturnedQuantity * UnitPrice);

            public static ReturnInvoiceLine FromSnapshot(InvoiceLineWriteDto snapshot, decimal originalQuantity, decimal returnableQuantity)
            {
                var line = new ReturnInvoiceLine
                {
                    ProductId = snapshot.ProductId,
                    ProductName = snapshot.ProductName,
                    ProductUnitId = snapshot.ProductUnitId,
                    ProductUnit = snapshot.ProductUnit,
                    Product = snapshot.Product,
                    SelectedProduct = snapshot.SelectedProduct,
                    QuantityPerUnitSnapshot = snapshot.QuantityPerUnitSnapshot,
                    RetailPartsPerUnitSnapshot = snapshot.RetailPartsPerUnitSnapshot,
                    RetailPiecePriceSnapshot = snapshot.RetailPiecePriceSnapshot,
                    RetailPieceCostSnapshot = snapshot.RetailPieceCostSnapshot,
                    UnitPrice = snapshot.UnitPrice,
                    UnitCost = snapshot.UnitCost,
                    PurchaseAcquisitionCost = snapshot.PurchaseAcquisitionCost,
                    AvailableQuantitySnapshot = snapshot.AvailableQuantitySnapshot,
                    UnitNameSnapshot = snapshot.UnitNameSnapshot,
                    UnitName = snapshot.UnitName,
                    TaxExempt = snapshot.TaxExempt,
                    TaxRate = snapshot.TaxRate,
                    ExpiryDate = snapshot.ExpiryDate,
                    OriginalInvoiceId = snapshot.OriginalInvoiceId,
                    ReturnableQuantity = returnableQuantity
                };

                // Keep the original invoice quantity visible, but require the
                // user to enter the quantity that should actually be returned.
                var baseLine = (InvoiceLineWriteDto)line;
                baseLine.Quantity = originalQuantity;
                baseLine.LineSubTotal = 0m;
                baseLine.TaxAmount = 0m;
                baseLine.ProfitBeforeTax = 0m;
                baseLine.Profit = 0m;
                line.baseQuantityForReturn = originalQuantity *
                    (line.QuantityPerUnitSnapshot > 0 ? line.QuantityPerUnitSnapshot : 1m);
                line.Quantity = originalQuantity;
                line.ReturnedQuantity = 0m;
                return line;
            }

            private decimal baseQuantityForReturn
            {
                set => base.BaseQuantity = value;
            }
        }

        private readonly IServiceProvider _serviceProvider;
        private readonly IInvoiceService _invoiceService;
        private readonly IProductService _productService;
        private readonly IProductUnitService _productUnitService;
        private readonly IUnitService _unitService;
        private readonly IUserService _userService;
        private readonly IStockService _stockService;
        private readonly IStockTransactionService _stockTransactionService;
        private readonly ICashierSessionService _cashierSessionService;
        private readonly IUserSession _userSession;
        private readonly IPermissionService _permissionService;
        private readonly IFinancialTransactionService _financialService;
        private readonly IAccountingService _accountingService;
        private readonly ISaleCheckoutService _saleCheckoutService;
        private readonly IRefundAuthorizationCodeService _refundAuthorizationCodeService;
        private readonly IJordanEInvoiceService _jordanEInvoiceService;
        private readonly IJordanEInvoiceSettingsService _jordanEInvoiceSettingsService;
        private readonly ICustomerRequestService _customerRequestService;
        private CustomerRequestSaleDraft? _activeCustomerRequestSale;
        private bool _isProcessingPayment;
        private bool _isHoldingInvoice;

        private Popup _currentPopup;
        private TextBox _currentEditingTextBox;
        private string _currentCasherName;
        public string CurrentCasherName
        {
            get => _currentCasherName;
            set
            {
                if (_currentCasherName != value)
                {
                    _currentCasherName = value;
                    OnPropertyChanged(nameof(CurrentCasherName));
                }
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        private InvoiceLineWriteDto? GetSelectedInvoiceLine()
        {
            if (InvoiceGrid.CurrentCell.Item is InvoiceLineWriteDto cellItem)
                return cellItem;

            if (InvoiceGrid.SelectedCells.Count > 0)
                return InvoiceGrid.SelectedCells[0].Item as InvoiceLineWriteDto;

            return InvoiceGrid.SelectedItem as InvoiceLineWriteDto;
        }

        private void FocusBarcodeInput()
        {
            BarcodeTextBox.Focus();
            Keyboard.Focus(BarcodeTextBox);
            BarcodeTextBox.SelectAll();
        }

        private void FocusBarcodeInputDeferred()
        {
            Dispatcher.BeginInvoke(new Action(FocusBarcodeInput), System.Windows.Threading.DispatcherPriority.Input);
        }

        private void ClearInvoiceDiscountSelection()
        {
            if (DiscountTextBox == null)
                return;

            DiscountTextBox.SelectionLength = 0;
            DiscountTextBox.CaretIndex = DiscountTextBox.Text?.Length ?? 0;
        }

        private DataGridColumn? GetBarcodeColumn(DataGrid grid)
        {
            return grid.Columns.FirstOrDefault(column =>
                column.Header?.ToString()?.Contains("Barcode", StringComparison.OrdinalIgnoreCase) == true);
        }

        private static bool IsEmptyBarcodeLine(InvoiceLineWriteDto line)
        {
            return line.ProductId <= 0 &&
                   line.ProductUnitId <= 0 &&
                   string.IsNullOrWhiteSpace(line.ProductName) &&
                   line.UnitPrice == 0m &&
                   line.UnitCost == 0m;
        }

        private InvoiceLineWriteDto EnsureEmptyBarcodeLine()
        {
            var emptyLine = _invoiceLines.FirstOrDefault(IsEmptyBarcodeLine);

            if (emptyLine != null)
                return emptyLine;

            emptyLine = new InvoiceLineWriteDto();
            _invoiceLines.Add(emptyLine);
            return emptyLine;
        }

        private void FocusBarcodeGridCellDeferred()
        {
            ClearInvoiceDiscountSelection();
            Dispatcher.BeginInvoke(() =>
            {
                ClearInvoiceDiscountSelection();
                if (_currentInvoice.InvoiceType is InvoiceType.Return or InvoiceType.PurchaseReturn)
                {
                    FocusFirstReturnQuantityCell();
                    return;
                }

                var barcodeColumn = GetBarcodeColumn(InvoiceGrid);
                if (barcodeColumn == null)
                    return;

                var emptyLine = EnsureEmptyBarcodeLine();
                MoveGridFocusToCell(InvoiceGrid, emptyLine, barcodeColumn);
            }, System.Windows.Threading.DispatcherPriority.Input);
        }

        private void RefreshInvoiceGridAfterEdit()
        {
            Dispatcher.BeginInvoke(() =>
            {
                try
                {
                    if (InvoiceGrid.Items is IEditableCollectionView editableView &&
                        (editableView.IsAddingNew || editableView.IsEditingItem))
                    {
                        return;
                    }

                    InvoiceGrid.Items.Refresh();
                }
                catch (InvalidOperationException)
                {
                    // The collection can still be completing an AddNew/EditItem
                    // transaction after the product-search callback returns.
                    // The collection change is already visible, so no refresh is required.
                }
            }, DispatcherPriority.ContextIdle);
        }

        private void AddEmptyBarcodeLineAndFocus(DataGrid grid)
        {
            var emptyLine = new InvoiceLineWriteDto();
            _invoiceLines.Add(emptyLine);

            var barcodeColumn = GetBarcodeColumn(grid);
            if (barcodeColumn != null)
            {
                grid.Dispatcher.BeginInvoke(
                    new Action(() => MoveGridFocusToCell(grid, emptyLine, barcodeColumn)),
                    System.Windows.Threading.DispatcherPriority.Input);
            }
        }

        private static bool HeaderMatches(DataGridColumn column, string arabicHeader)
        {
            var headerText = column.Header?.ToString();
            if (string.IsNullOrWhiteSpace(headerText))
                return false;

            return headerText.Contains(arabicHeader, StringComparison.Ordinal)
                || headerText.Contains(UiText.Translate(arabicHeader), StringComparison.Ordinal);
        }

        private static DataGridColumn? FindColumnByHeader(DataGrid grid, string arabicHeader)
        {
            return grid.Columns.FirstOrDefault(column => HeaderMatches(column, arabicHeader));
        }

        private InvoiceReadDto? _lastSavedInvoice;


        private InvoiceWriteDto _currentInvoice;
        private ObservableCollection<UserReadDto> _allCustomers;
        private List<UserReadDto> _allSuppliers = new();
        private bool _isFilteringCustomers;
        private bool _isNavigatingCustomerChoices;
        private readonly DispatcherTimer _customerSearchDebounceTimer = new() { Interval = TimeSpan.FromMilliseconds(280) };
        private string _customerSearchText = string.Empty;
        private readonly DispatcherTimer _dateTimeTimer = new() { Interval = TimeSpan.FromSeconds(1) };
        private readonly ILoadingService _loading;
        private ObservableCollection<ProductReadDto> Products { get; set; }
            = new ObservableCollection<ProductReadDto>();
        public ObservableCollection<SubCategoryReadDto> SubCategories { get; } = new();
        public ObservableCollection<ProductReadDto> FilteredProducts { get; } = new();
        private const decimal MinimumSellableQuantity = 10m;
        private const int ProductDropdownPageSize = 10;
        private const int ProductStockFetchSize = 40;
        private const int BrowsePageSize = 72;
        private int _browsePageNumber = 1;
        private bool _browseHasMore = true;
        private bool _browseIsLoading;
        private bool _pendingBrowseReload;
        private CancellationTokenSource? _browseLoadCts;
        private readonly SemaphoreSlim _posDataOperationSemaphore = new(1, 1);
        private readonly DispatcherTimer _browseSearchDebounceTimer = new() { Interval = TimeSpan.FromMilliseconds(280) };
        private InvoiceLineWriteDto? _pendingFefoEditedLine;
        private bool _hasPendingFefoSplit;
        private bool _isProcessingPendingFefoSplit;
        private readonly HashSet<InvoiceLineWriteDto> _quantityEditsProcessedByEnter = new();
        private int _posResetVersion;
        private readonly HashSet<int> _loadedProductIds = new();
        private readonly Dictionary<(int ProductId, int ProductUnitId), StockReadDto> _stockLookup = new();
        private readonly Dictionary<int, List<ProductUnitReadDto>> _hydratedProductUnits = new();
        private readonly Dictionary<int, ProductReadDto> _hydratedProducts = new();
        private readonly SemaphoreSlim _addProductGate = new(1, 1);
        private ScrollViewer? _productDropdownScrollViewer;
        private readonly DispatcherTimer _productSearchResetTimer = new() { Interval = TimeSpan.FromSeconds(1.2) };
        private string _productSearchText = string.Empty;
        private string _browseSearchText = string.Empty;
        private int? _selectedBrowseSubCategoryId;
        private int _comboSearchVersion;
        private int _popupSearchVersion;
        private bool _suppressUnitSelectionChanged;
        // Line whose unit list was asked for with the Down arrow before its units were loaded.
        private InvoiceLineWriteDto? _openUnitListForLine;
        private bool _isLoadingHeldInvoice;
        private bool _isLoadingReturnInvoice;
        private string? _configuredPurchaseReturnInvoiceNumber;
        private bool _returnPasswordConfirmed;
        private bool _invoiceDiscountIsPercentage;
        private decimal _invoiceDiscountPercent;
        private bool _isUpdatingInvoiceDiscountText;
        private InvoiceWriteDto? _returnOriginalInvoice;
        private Dictionary<PaymentType, decimal>? _returnPaymentLimits;
        private Dictionary<PaymentType, decimal>? _returnPreviousPaymentAmounts;
        private ObservableCollection<InvoiceLineWriteDto> _invoiceLines
            = new ObservableCollection<InvoiceLineWriteDto>();
        private readonly IPosRowColorRuleService _rowColorRuleService;
        private IReadOnlyList<PosRowColorRule> _startupColorRules = Array.Empty<PosRowColorRule>();
        private bool _isRefreshingPosData;
        private readonly TaskCompletionSource _posStartupReady =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _isOpeningProductSearch;

        #region Construction and initialization
        public POS(
                   IServiceProvider serviceProvider, IProductService productService,
                   IProductUnitService productUnitService,
                   IUnitService unitService,
                   IStockService stockService, IUserService userService,
                   IInvoiceService invoiceService, ILoadingService loading,
                   IStockTransactionService stockTransactionService,
                   ICashierSessionService cashierSessionService,
                   IUserSession userSession,
                   IPermissionService permissionService,
                   IFinancialTransactionService financialService,
                   IAccountingService accountingService,
                   ISaleCheckoutService saleCheckoutService,
                   IPosRowColorRuleService rowColorRuleService,
                   IRefundAuthorizationCodeService refundAuthorizationCodeService,
                    IJordanEInvoiceService jordanEInvoiceService,
                    IJordanEInvoiceSettingsService jordanEInvoiceSettingsService,
                    ICustomerRequestService customerRequestService
            )
        {
            #region Dependency initialization
            _serviceProvider = serviceProvider;
            _productService = productService;
            _productUnitService = productUnitService;
            _unitService = unitService;
            _invoiceService = invoiceService;
            _userService = userService;
            _stockService = stockService;
            _stockTransactionService = stockTransactionService;
            _loading = loading;
            _cashierSessionService = cashierSessionService;
            _userSession = userSession;
            _permissionService = permissionService;
            _financialService = financialService;
            _accountingService = accountingService;
            _saleCheckoutService = saleCheckoutService;
            _rowColorRuleService = rowColorRuleService;
            _refundAuthorizationCodeService = refundAuthorizationCodeService;
            _jordanEInvoiceService = jordanEInvoiceService;
            _jordanEInvoiceSettingsService = jordanEInvoiceSettingsService;
            _customerRequestService = customerRequestService;

            
            InitializeComponent();
            this.DataContext = this;
            UiText.ApplyWindow(this);
            var canOpenPurchaseInvoice = _permissionService.HasPermission("Purchasing.PurchaseInvoices", PermissionLevel.Manage);
            PurchaseInvoiceBtn.Visibility = canOpenPurchaseInvoice ? Visibility.Visible : Visibility.Collapsed;
            PurchaseInvoiceShortcutChip.Visibility = canOpenPurchaseInvoice ? Visibility.Visible : Visibility.Collapsed;
            ExpiredLotsBtn.Visibility = _permissionService.HasPermission("Inventory.StockReports.ExpiringStock", PermissionLevel.View)
                ? Visibility.Visible
                : Visibility.Collapsed;
            ApplyPosFeaturePermissions();
            _productSearchResetTimer.Tick += ProductSearchResetTimer_Tick;
            _browseSearchDebounceTimer.Tick += BrowseSearchDebounceTimer_Tick;
            _customerSearchDebounceTimer.Tick += CustomerSearchDebounceTimer_Tick;
            _dateTimeTimer.Tick += DateTimeTimer_Tick;
            Loaded += POS_Loaded;
            Closed += POS_Closed;
            ProductUnitService.UnitsChanged += PartialSaleUnitsChanged;
        }

        private bool HasPosPermission(string areaKey)
            => _permissionService.HasPermission(areaKey, PermissionLevel.Manage);

        private bool EnsurePosPermission(string areaKey)
        {
            if (HasPosPermission(areaKey))
                return true;

            MessageBox.Show(
                UiText.T("لا تملك صلاحية تنفيذ هذه العملية.", "You do not have permission to perform this operation."),
                UiText.T("الصلاحية مرفوضة", "Permission denied"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return false;
        }

        private void ApplyPosFeaturePermissions()
        {
            SetPosFeatureVisibility(InsuranceInvoiceBtn, "Sales.PointOfSale.InsuranceSales");
            // Insurance sales are a pharmacy feature: other activities never see the button.
            if (!RaccoonWarehouse.Domain.Settings.BusinessProfile.OffersInsurance)
                InsuranceInvoiceBtn.Visibility = Visibility.Collapsed;
            SetPosFeatureVisibility(HoldSaleBtn, "Sales.PointOfSale.HoldResume");
            SetPosFeatureVisibility(ResumeHoldBtn, "Sales.PointOfSale.HoldResume");
            // Exchange is switched off until its discount handling is reviewed.
            ExchangeItemBtn.Visibility = Visibility.Collapsed;
            SetPosFeatureVisibility(ReturnItemBtn, "Sales.PointOfSale.Returns");
            SetPosFeatureVisibility(DiscountBtn, "Sales.PointOfSale.Discounts");
            SetPosFeatureVisibility(OpenReceiptBtn, "Sales.PointOfSale.CashOperations");
            SetPosFeatureVisibility(OpenPaymentBtn, "Sales.PointOfSale.CashOperations");
            SetPosFeatureVisibility(ChangePaymentMethodBtn, "Sales.PointOfSale.PaymentMethods");
            SetPosFeatureVisibility(FinishSaleBtn, "Sales.PointOfSale.RetailSales");
        }

        private void SetPosFeatureVisibility(Control control, string areaKey)
            => control.Visibility = HasPosPermission(areaKey) ? Visibility.Visible : Visibility.Collapsed;

        #endregion

        public void ConfigureAsPurchaseReturn(string invoiceNumber)
        {
            _configuredPurchaseReturnInvoiceNumber = string.IsNullOrWhiteSpace(invoiceNumber)
                ? null
                : invoiceNumber.Trim();
        }
        #endregion


        // ===================== WINDOW LIFECYCLE AND INITIAL DATA =====================
        private async void POS_Loaded(object sender, RoutedEventArgs e)
        {
            var startupCompleted = false;
            try
            {
                UiText.ApplyTranslations(this);
                _loading.Show();
                IsEnabled = false;
                _loading.UpdateProgress(
                    0,
                    UiText.T("جاري تجهيز نقطة البيع...", "Preparing the point of sale..."),
                    UiText.T("بدء تحميل البيانات", "Starting data loading"));
                if (!TryGetActiveCashierSession(out var session))
                {
                    Close();
                    return;
                }

                CreateNewInvoice();
                _ = RefreshMultiLotProductsAsync(); // also loads the sale price source and the lot selection setting before the first item
                CurrentCasherName = session.CashierName;
                InvoiceGrid.ItemsSource = _invoiceLines;
                CashierName.Text = CurrentCasherName.ToString();
                UpdateDateTimeDisplay();
                _dateTimeTimer.Start();
                ProductSearchBox.Clear();
                BarcodeTextBox.Clear();

                // Start POS lookups and the large product catalog together.
                // The loading window remains visible until both operations
                // finish, while the async database calls keep the UI thread
                // responsive.
                _loading.UpdateProgress(
                    15,
                    UiText.T("جاري تحميل بيانات نقطة البيع...", "Loading point-of-sale data..."),
                    UiText.T("تحميل العملاء والموردين", "Loading customers and suppliers"));
                _loading.UpdateProgress(
                    30,
                    UiText.T("جاري تجهيز كتالوج المنتجات...", "Preparing the product catalog..."),
                    UiText.T("بدء تحميل العملاء والكتالوج", "Starting customers and catalog loading"));

                var customerLoadTask = LoadPosStartupDataInBackgroundAsync();

                // Warm the large product catalog during POS startup.
                // A separate scope keeps its DbContext isolated from the POS
                // scope, so both startup operations can run concurrently
                // without sharing a DbContext instance.
                ProductSearchWindow.InvalidateCatalogCache();
                _rowColorRuleService.InvalidateCache();
                _loading.UpdateProgress(
                    40,
                    UiText.T("جاري تحميل قواعد عرض المنتجات...", "Loading product display rules..."),
                    UiText.T("تجهيز ألوان المنتجات", "Preparing product colors"));
                var catalogLoadTask = WarmProductCatalogInBackgroundAsync();
                await Task.WhenAll(customerLoadTask, catalogLoadTask);
                _startupColorRules = await catalogLoadTask;
                await LoadCustomerRequestSaleAsync(CustomerRequestSaleContext.Take());
                if (!string.IsNullOrWhiteSpace(_configuredPurchaseReturnInvoiceNumber))
                    await Dispatcher.InvokeAsync(() => ReturnItemBtn_Click(this, new RoutedEventArgs()));
                _loading.UpdateProgress(
                    100,
                    UiText.T("اكتمل تحميل كتالوج المنتجات", "Product catalog loaded"),
                    UiText.T("نقطة البيع جاهزة", "Point of sale is ready"));
                startupCompleted = true;

                // The product-card/category browse area is hidden. Products for
                // the invoice selector are loaded lazily when its dropdown opens.
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("حدث خطأ أثناء تحميل البيانات", "An error occurred while loading data")}: {ex.Message}", UiText.T("خطأ", "Error"),
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                if (startupCompleted)
                    _posStartupReady.TrySetResult();
                else
                    _posStartupReady.TrySetCanceled();

                _loading.Hide();
                IsEnabled = true;
                FocusBarcodeGridCellDeferred();

            }
        }

        private async Task LoadPosStartupDataInBackgroundAsync()
        {
            // This loads both customer and supplier lookup data used by POS
            // and its product search window. Let failures reach POS_Loaded so
            // the loading window cannot close as if startup had completed.
            await LoadCustomersAsync();
        }

        private async Task<IReadOnlyList<PosRowColorRule>> WarmProductCatalogInBackgroundAsync()
        {
            using var scope = _serviceProvider.CreateScope();
            var stockService = scope.ServiceProvider.GetRequiredService<IStockService>();
            // Warm shared rules before the large catalog using this isolated context.
            var colorRules = scope.ServiceProvider.GetRequiredService<IPosRowColorRuleService>();
            var loadedColorRules = await colorRules.GetRulesAsync();
            _loading.UpdateProgress(
                60,
                UiText.T("جاري تحميل كتالوج المنتجات...", "Loading the product catalog..."),
                UiText.T("تم تحميل ألوان المنتجات", "Product colors loaded"));
            await ProductSearchWindow.WarmCatalogCacheAsync(stockService);
            return loadedColorRules;
        }

        private async Task RefreshPosDataAsync()
        {
            if (_isRefreshingPosData || !IsLoaded)
                return;

            _isRefreshingPosData = true;
            var selectedCustomerId = (CustomerComboBox.SelectedItem as UserReadDto)?.Id
                ?? _currentInvoice.CustomerId;

            try
            {
                _loading.Show();
                _loading.UpdateProgress(
                    10,
                    UiText.T("جاري تحديث بيانات نقطة البيع...", "Refreshing point-of-sale data..."),
                    UiText.T("تحديث العملاء والموردين", "Refreshing customers and suppliers"));

                // Invalidate both shared caches before reloading all POS lookup data.
                ProductSearchWindow.InvalidateCatalogCache();
                _rowColorRuleService.InvalidateCache();

                await LoadCustomersAsync(selectedCustomerId);
                _loading.UpdateProgress(
                    35,
                    UiText.T("جاري تحديث كتالوج المنتجات...", "Refreshing the product catalog..."),
                    UiText.T("تحميل قواعد الألوان", "Loading color rules"));

                _loading.UpdateProgress(
                    45,
                    UiText.T("جاري تحديث ملخصات المخزون...", "Refreshing stock summaries..."),
                    UiText.T("مزامنة الكميات الجديدة", "Synchronizing new quantities"));
                await _stockService.RefreshAllStockSummariesAsync();

                _loading.UpdateProgress(
                    70,
                    UiText.T("جاري إعادة تحميل كتالوج المنتجات...", "Reloading the product catalog..."),
                    UiText.T("تحديث الأسعار واللوتات والكميات", "Updating prices, lots, and quantities"));
                _startupColorRules = await WarmProductCatalogInBackgroundAsync();
                await LoadBrowseSubCategoriesAsync();
                await ReloadBrowseAsync();
                ProductSearchWindow.NotifyCatalogSnapshotReloaded();

                // Reclassify existing invoice rows using the refreshed color rules.
                RecalculateTotals();
                _loading.UpdateProgress(
                    100,
                    UiText.T("اكتمل تحديث بيانات نقطة البيع", "Point-of-sale data refreshed"),
                    UiText.T("المنتجات والألوان محدثة", "Products and colors are up to date"));
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"{UiText.T("تعذر تحديث بيانات نقطة البيع", "Could not refresh point-of-sale data")}: {ex.Message}",
                    UiText.T("خطأ", "Error"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                _loading.Hide();
                _isRefreshingPosData = false;
            }
        }

        private async void OpenInsuranceInvoiceBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!RaccoonWarehouse.Domain.Settings.BusinessProfile.OffersInsurance) return;
            if (!EnsurePosPermission("Sales.PointOfSale.InsuranceSales")) return;
            try { await OpenPosInsuranceDetailsAsync(); }
            catch (Exception ex) { MessageBox.Show(ex.Message, UiText.T("خطأ", "Error")); }
        }

        private void CreateCustomerRequestBtn_Click(object sender, RoutedEventArgs e)
        { var window = _serviceProvider.GetRequiredService<CustomerRequestCreateWindow>(); window.Owner = this; window.ShowDialog(); }

        private void ManageCustomerRequestsBtn_Click(object sender, RoutedEventArgs e)
        { var window = _serviceProvider.GetRequiredService<CustomerRequestsWindow>(); window.Owner = this; window.ShowDialog(); }

        private void ExpiredLotsBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!_permissionService.HasPermission("Inventory.StockReports.ExpiringStock", PermissionLevel.View))
                return;

            WindowManager.ShowDialog<RaccoonWarehouse.Stocks.StockLotsWindow>(
                WindowSizeType.LargeRectangle, window => window.ShowExpiredOnly = true);
        }

        private void LostCustomerBtn_Click(object sender, RoutedEventArgs e)
        { var window = _serviceProvider.GetRequiredService<LostCustomerCreateWindow>(); window.Owner = this; window.ShowDialog(); }

        private async Task LoadCustomerRequestSaleAsync(CustomerRequestSaleDraft? draft)
        {
            if (draft == null) return;
            _activeCustomerRequestSale = draft;
            await LoadCustomersAsync(draft.CustomerId);
            foreach (var item in draft.Lines)
            {
                var productResult = await _productService.GetByIdWithUnitsAsync(item.ProductId);
                if (productResult.Success && productResult.Data != null)
                    await AddProductToInvoiceAsync(productResult.Data, false, item.ProductUnitId, item.Quantity, item.UnitPrice);
            }
            MessageBox.Show("تم نقل الكميات المتاحة إلى نقطة البيع. أكمل البيع من خلال إجراءات POS المعتادة.\nتنبيه: العربون المسجل على الطلب لا يُخصم من الفاتورة.", "طلب عميل");
        }

        private async Task LoadCustomersAsync(int? selectCustomerId = null)
        {
            var result = await _userService.GetAllAsync();
            var users = result?.Data ?? new List<UserReadDto>();
            _allCustomers = new ObservableCollection<UserReadDto>(users);
            _allSuppliers = users
                .Where(user => user.Role == UserRole.Supplier)
                .OrderBy(user => user.Name)
                .ToList();
            CustomerComboBox.ItemsSource = _allCustomers;
            CustomerComboBox.SelectedIndex = -1;

            if (selectCustomerId.HasValue)
            {
                var selectedCustomer = _allCustomers.FirstOrDefault(customer => customer.Id == selectCustomerId.Value);
                if (selectedCustomer != null)
                {
                    CustomerComboBox.SelectedItem = selectedCustomer;
                    _currentInvoice.CustomerId = selectedCustomer.Id;
                }
            }
        }

        private async Task<bool> EnsureCustomerCreditAllowedAsync(decimal invoiceAmount)
        {
            if (CustomerComboBox.SelectedItem is not UserReadDto customer)
            {
                ShowPaymentValidationMessage(UiText.T("يرجى اختيار الزبون.", "Please choose the customer."), UiText.T("تنبيه", "Notice"));
                return false;
            }

            if (customer.Role != UserRole.Customer)
                return true;

            if (customer.CreditStatus is CreditStatus.Blocked or CreditStatus.Suspended)
            {
                ShowPaymentValidationMessage(
                    UiText.T(
                        "حساب هذا الزبون الائتماني موقوف. لا يمكن إنشاء فاتورة آجل له.",
                        "This customer credit account is blocked. A credit invoice cannot be created."),
                    UiText.T("تنبيه", "Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return false;
            }

            if (customer.CreditLimit <= 0m)
                return true;

            var statementService = _serviceProvider.GetRequiredService<IUserStatementService>();
            var currentBalance = await statementService.GetCurrentBalanceAsync(customer.Id);
            var previousCreditAmount = _currentInvoice.Id > 0 && _lastSavedInvoice?.PaymentType == PaymentType.Credit
                ? -(_lastSavedInvoice?.TotalAmount ?? 0m)
                : 0m;
            var projectedBalance = currentBalance + invoiceAmount + previousCreditAmount;

            if (projectedBalance > customer.CreditLimit)
            {
                ShowPaymentValidationMessage(
                    UiText.T(
                        $"الحد الائتماني للزبون تم تجاوزه.\nالرصيد الحالي: {currentBalance:N3}\nالحد الائتماني: {customer.CreditLimit:N3}\nالرصيد المتوقع بعد الفاتورة: {projectedBalance:N3}",
                        $"The customer credit limit was exceeded.\nCurrent balance: {currentBalance:N3}\nCredit limit: {customer.CreditLimit:N3}\nProjected balance after invoice: {projectedBalance:N3}"),
                    UiText.T("تنبيه", "Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return false;
            }

            return true;
        }

        private void POS_Closed(object? sender, EventArgs e)
        {
            _partialSaleWindowClosed = true;
            ProductUnitService.UnitsChanged -= PartialSaleUnitsChanged;
            _productSearchResetTimer.Tick -= ProductSearchResetTimer_Tick;
            _browseSearchDebounceTimer.Tick -= BrowseSearchDebounceTimer_Tick;
            _customerSearchDebounceTimer.Stop();
            _customerSearchDebounceTimer.Tick -= CustomerSearchDebounceTimer_Tick;
            _dateTimeTimer.Stop();
            _dateTimeTimer.Tick -= DateTimeTimer_Tick;
            _browseLoadCts?.Cancel();
            _browseLoadCts?.Dispose();
        }
        private string GenerateInvoiceNumber()
        {
            return (DateTime.Now.Ticks % 90000 + 10000).ToString();
        }

        private void DateTimeTimer_Tick(object? sender, EventArgs e)
        {
            UpdateDateTimeDisplay();
        }

        private void UpdateDateTimeDisplay()
        {
            var now = DateTime.Now;
            CurrentDateTextBlock.Text = now.ToString("yyyy/MM/dd");
            CurrentTimeTextBlock.Text = now.ToString("hh:mm:ss tt");
        }
        //Create new invoice
        private void CreateNewInvoice()
        {
            CreateNewInvoice(InvoiceType.Sale, null);
        }

        private void CreateNewInvoice(
             InvoiceType invoiceType,
             string? originalInvoiceNumber = null)
        {
            if (!TryGetActiveCashierSession(out var session))
                return;

            ResetDistributedInvoiceDiscount();
            _invoiceLines.Clear();
            _invoiceLines.Add(new InvoiceLineWriteDto());

            _currentInvoice = new InvoiceWriteDto
            {
                InvoiceNumber = GenerateInvoiceNumber(),
                FalconInvoiceNumber = string.Empty,
                InvoiceType = invoiceType,
                OriginalInvoiceId = originalInvoiceNumber,
                OpenedAt = DateTime.Now,
                InvoiceLines = _invoiceLines,
                TotalAmount = 0,
                IsPOS = true,
                CasherId = session.CashierId,
                CashierSessionId = session.Id
            };

            // ✅ UI
            _returnPasswordConfirmed = false;
            _returnOriginalInvoice = null;
            CurrentDateTextBlock.Text = DateTime.Now.ToString("yyyy/MM/dd");

            ConfigureReturnGrid(false);
            RecalculateTotals();
        }

        private DataGridColumn? GetReturnQuantityColumn(DataGrid grid)
        {
            return grid.Columns.FirstOrDefault(column =>
                column.Header?.ToString()?.Contains("Returned Quantity", StringComparison.OrdinalIgnoreCase) == true);
        }

        private void ConfigureReturnGrid(bool returnMode)
        {
            var returnColumn = GetReturnQuantityColumn(InvoiceGrid);
            if (returnColumn != null)
                returnColumn.Visibility = returnMode ? Visibility.Visible : Visibility.Collapsed;

            foreach (var column in InvoiceGrid.Columns)
            {
                if (column == returnColumn)
                {
                    column.IsReadOnly = !returnMode;
                    continue;
                }

                if (!returnMode)
                {
                    // Restore the normal sale grid after leaving return/exchange mode.
                    // These calculated/display-only columns remain read-only.
                    column.IsReadOnly = HeaderMatches(column, "الصنف") ||
                                        HeaderMatches(column, "المتوفر") ||
                                        HeaderMatches(column, "الإجمالي");
                    continue;
                }

                if (returnMode)
                {
                    column.IsReadOnly = true;
                }
            }

            InvoiceGrid.CanUserDeleteRows = !returnMode;
        }

        private void FocusFirstReturnQuantityCell()
        {
            var column = GetReturnQuantityColumn(InvoiceGrid);
            var line = _invoiceLines.OfType<ReturnInvoiceLine>().FirstOrDefault();
            if (column != null && line != null)
                MoveGridFocusToCell(InvoiceGrid, line, column);
        }

        private void PrepareGridForReturnLoad()
        {
            // A return replaces the current draft. Cancel only the active grid edit
            // so the existing normal-sale edit/save flow is not changed.
            try
            {
                InvoiceGrid.CancelEdit(DataGridEditingUnit.Cell);
                InvoiceGrid.CancelEdit(DataGridEditingUnit.Row);
            }
            catch (InvalidOperationException)
            {
                // The grid may already be outside an edit transaction.
            }
        }

        private void HandleReturnGridKey(DataGrid grid, KeyEventArgs e)
        {
            if (grid.CurrentCell.Item is not ReturnInvoiceLine line)
                return;

            var returnColumn = GetReturnQuantityColumn(grid);
            if (returnColumn == null)
                return;

            e.Handled = true;
            if (grid.CurrentCell.Column != returnColumn)
            {
                MoveGridFocusToCell(grid, line, returnColumn);
                return;
            }

            try
            {
                grid.CommitEdit(DataGridEditingUnit.Cell, true);
                grid.CommitEdit(DataGridEditingUnit.Row, true);
            }
            catch { }

            var rowIndex = grid.Items.IndexOf(line);
            var targetRowIndex = e.Key == Key.Up ? rowIndex - 1 : rowIndex + 1;
            if (e.Key is Key.Enter or Key.Down or Key.Up)
            {
                if (targetRowIndex >= 0 && targetRowIndex < grid.Items.Count && grid.Items[targetRowIndex] is ReturnInvoiceLine targetLine)
                    MoveGridFocusToCell(grid, targetLine, returnColumn);
            }
        }
        #region Keyboard navigation and grid editing
        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (_isLoadingHeldInvoice)
            {
                e.Handled = true;
                return;
            }

            var pressedKey = e.Key == Key.System ? e.SystemKey : e.Key;
            if (pressedKey == Key.F10)
            {
                if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
                    DailyReportBtn_Click(this, new RoutedEventArgs());
                else
                    ReturnItemBtn_Click(this, new RoutedEventArgs());

                e.Handled = true;
                return;
            }

            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                switch (e.Key)
                {
                    case Key.D1:
                    case Key.NumPad1:
                        CashPaymentBtn_Click(this, new RoutedEventArgs());
                        e.Handled = true;
                        return;
                    case Key.D2:
                    case Key.NumPad2:
                        VisaPaymentBtn_Click(this, new RoutedEventArgs());
                        e.Handled = true;
                        return;
                    case Key.D3:
                    case Key.NumPad3:
                        MasterCardPaymentBtn_Click(this, new RoutedEventArgs());
                        e.Handled = true;
                        return;
                    case Key.D4:
                    case Key.NumPad4:
                        DebitPaymentBtn_Click(this, new RoutedEventArgs());
                        e.Handled = true;
                        return;
                    case Key.D5:
                    case Key.NumPad5:
                        CheckPaymentBtn_Click(this, new RoutedEventArgs());
                        e.Handled = true;
                        return;
                    case Key.D6:
                    case Key.NumPad6:
                        MobilePaymentBtn_Click(this, new RoutedEventArgs());
                        e.Handled = true;
                        return;
                    case Key.D7:
                    case Key.NumPad7:
                        CreditPaymentBtn_Click(this, new RoutedEventArgs());
                        e.Handled = true;
                        return;
                    case Key.D:
                        DiscountBtn_Click(this, new RoutedEventArgs());
                        e.Handled = true;
                        return;
                    case Key.H:
                        HoldSaleBtn_Click(this, new RoutedEventArgs());
                        e.Handled = true;
                        return;
                    case Key.R:
                        _ = RefreshPosDataAsync();
                        e.Handled = true;
                        return;
                    case Key.F7:
                        OpenPayment_Click(this, new RoutedEventArgs());
                        e.Handled = true;
                        return;
                    case Key.F8:
                        OpenPurchaseInvoiceBtn_Click(this, new RoutedEventArgs());
                        e.Handled = true;
                        return;
                }
            }

            switch (e.Key)
            {
                case Key.F1:
                    SearchProductBtn_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                    break;

                case Key.F2:
                    FinishSaleBtn_Click(this, null);
                    e.Handled = true;
                    break;

                case Key.F3:
                    DeleteItemBtn_Click(this, null);
                    e.Handled = true;
                    break;

                case Key.F4:
                    NewInvoiceBtn_Click(this, null);
                    e.Handled = true;
                    break;

                case Key.F5:
                    HoldSaleBtn_Click(this, null);
                    e.Handled = true;
                    break;

                case Key.F6:
                    ResumeHoldBtn_Click(this, null);
                    e.Handled = true;
                    break;

                case Key.F7:
                    OpenReceipt_Click(this, null);
                    e.Handled = true;
                    break;

                case Key.F8:
                    _ = OpenSelectedProductCardAsync();
                    e.Handled = true;
                    break;

                case Key.F9:
                    PrintBtn_Click(this, null);
                    e.Handled = true;
                    break;

                case Key.F11:
                    DiscountBtn_Click(this, null);
                    e.Handled = true;
                    break;

                case Key.F12:
                    CreditPaymentBtn_Click(this, null);
                    e.Handled = true;
                    break;

                case Key.Escape:
                    // Esc inside an open unit list closes the list only.
                    if (UnitListKeyboard.FindOpenList(e.OriginalSource, InvoiceUnitColumn) != null)
                        return;

                    CancelInvoiceBtn_Click(this, null);
                    e.Handled = true;
                    break;

                case Key.Delete:
                    DeleteItemBtn_Click(this, null);
                    e.Handled = true;
                    break;
            }
        }

        private void OpenPurchaseInvoiceBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!_permissionService.HasPermission("Purchasing.PurchaseInvoices", PermissionLevel.Manage))
                return;

            WindowManager.Show<PayInvoice>(WindowSizeType.FullScreen);
        }

        private void InvoiceGrid_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            InvoiceGrid_PreviewKeyDownUpdated(sender, e);
            return;

            if (e.Key != Key.Enter &&
                e.Key != Key.Left &&
                e.Key != Key.Right &&
                e.Key != Key.Up &&
                e.Key != Key.Down)
                return;
            if (_currentPopup != null && _currentPopup.IsOpen)
            {
                if (e.Key == Key.Down ||
                    e.Key == Key.Up ||
                    e.Key == Key.Enter ||
                    e.Key == Key.Escape)
                {
                    e.Handled = true;
                    return;
                }
            }
            var grid = (DataGrid)sender;

            if (grid.CurrentCell.Item == null)
                return;

            int rowIndex = grid.Items.IndexOf(grid.CurrentCell.Item);
            int colIndex = grid.Columns.IndexOf(grid.CurrentCell.Column);

            bool isRtl = grid.FlowDirection == FlowDirection.RightToLeft;

            if (e.Key == Key.Enter)
            {
                var currentColumnHeader = grid.CurrentCell.Column?.Header?.ToString();
                var currentLine = grid.CurrentCell.Item as InvoiceLineWriteDto;
                var isQuantityColumn = grid.CurrentCell.Column != null && HeaderMatches(grid.CurrentCell.Column, "الكمية");

                // Commit edit - handle errors gracefully
                try
                {
                    // Commit cell edit
                    grid.CommitEdit(DataGridEditingUnit.Cell, true);

                    // Commit row edit
                    grid.CommitEdit(DataGridEditingUnit.Row, true);
                }
                catch (Exception ex)
                {
                    // If commit fails, cancel edit and continue
                    try
                    {
                        grid.CancelEdit(DataGridEditingUnit.Cell);
                        grid.CancelEdit(DataGridEditingUnit.Row);
                    }
                    catch { }
                    System.Diagnostics.Debug.WriteLine($"Commit error: {ex.Message}");
                }

                // Recalculate totals
                RecalculateTotals();

                var quantityHeader = UiText.Translate("الكمية");
                var priceHeader = UiText.Translate("السعر");

                if (currentLine != null && grid.CurrentCell.Column != null && HeaderMatches(grid.CurrentCell.Column, "الصنف"))
                {
                    MoveGridFocusToNextEditableCell(grid, currentLine, colIndex, isRtl);
                }

                if (isQuantityColumn && currentLine != null && !currentLine.PartialSaleResolved)
                {
                    _pendingFefoEditedLine = currentLine;
                    _hasPendingFefoSplit = true;

                    grid.Dispatcher.BeginInvoke(async () =>
                    {
                        var targetLine = await ProcessPendingFefoSplitAsync();
                        MoveGridFocusToColumn(grid, targetLine ?? currentLine, priceHeader);
                    }, DispatcherPriority.Background);
                }
                else if (grid.CurrentCell.Column != null && HeaderMatches(grid.CurrentCell.Column, "السعر"))
                {
                    FocusBarcodeInput();
                }

                e.Handled = true;
                return;
            }

            else
            {
                switch (e.Key)
                {
                    case Key.Left:
                        colIndex += isRtl ? 1 : -1;
                        break;

                    case Key.Right:
                        colIndex += isRtl ? -1 : 1;
                        break;

                    case Key.Up:
                        rowIndex--;
                        break;

                    case Key.Down:
                        rowIndex++;
                        break;
                }

            }

            // Handle row overflow
            if (colIndex < 0 || colIndex >= grid.Columns.Count)
            {
                colIndex = isRtl ? grid.Columns.Count - 1 : 0;
                rowIndex++;
            }

            if (rowIndex < 0 || rowIndex >= grid.Items.Count)
                return;

            // 🔁 SKIP READ-ONLY COLUMNS
            while (colIndex >= 0 &&
                   colIndex < grid.Columns.Count &&
                   grid.Columns[colIndex].IsReadOnly)
            {
                colIndex += isRtl ? -1 : 1;

                if (colIndex < 0 || colIndex >= grid.Columns.Count)
                    return;
            }

            var nextCell = new DataGridCellInfo(
                grid.Items[rowIndex],
                grid.Columns[colIndex]);

            grid.CurrentCell = nextCell;
            grid.ScrollIntoView(nextCell.Item, nextCell.Column);
            grid.BeginEdit();

            e.Handled = true;
        }

        private async void InvoiceGrid_PreviewKeyDownUpdated(object sender, KeyEventArgs e)
        {
            if (sender is not DataGrid grid ||
                e.Key is not (Key.Enter or Key.Left or Key.Right or Key.Up or Key.Down) ||
                grid.CurrentCell.Item == null ||
                grid.CurrentCell.Column == null)
            {
                return;
            }

            var currentItem = grid.CurrentCell.Item;
            var currentColumn = grid.CurrentCell.Column;
            var rowIndex = grid.Items.IndexOf(currentItem);

            if (_currentInvoice.InvoiceType is InvoiceType.Return or InvoiceType.PurchaseReturn)
            {
                HandleReturnGridKey(grid, e);
                return;
            }

            if (TryHandleUnitListKey(grid, currentItem, currentColumn, e))
                return;

            if (e.Key == Key.Enter)
            {
                if (currentItem is InvoiceLineWriteDto barcodeLine &&
                    currentColumn.Header?.ToString()?.Contains("Barcode", StringComparison.OrdinalIgnoreCase) == true)
                {
                    e.Handled = true;
                    var barcodeCell = FindCell(grid, barcodeLine, currentColumn);
                    var barcodeEditor = Keyboard.FocusedElement as TextBox
                        ?? (barcodeCell == null ? null : FindVisualChild<TextBox>(barcodeCell));
                    var barcode = barcodeEditor?.Text.Trim();
                    if (string.IsNullOrWhiteSpace(barcode))
                        return;

                    if (!await ProcessBarcodeAsync(barcode, barcodeLine))
                        return;

                    grid.CommitEdit(DataGridEditingUnit.Cell, true);
                    grid.CommitEdit(DataGridEditingUnit.Row, true);
                    if (barcodeLine.ProductId <= 0)
                        _invoiceLines.Remove(barcodeLine);
                    AddEmptyBarcodeLineAndFocus(grid);
                    return;
                }

                // A price that cannot be edited here is passed over like the other display cells.
                var isPriceColumn = HeaderMatches(currentColumn, "السعر") && !IsDisplayOnlyColumn(currentColumn);
                if (isPriceColumn && currentItem is InvoiceLineWriteDto priceLine)
                {
                    var priceCell = FindCell(grid, priceLine, currentColumn);
                    var priceEditor = Keyboard.FocusedElement as TextBox
                        ?? (priceCell == null ? null : FindVisualChild<TextBox>(priceCell));

                    if (priceEditor != null && TryParseDecimalInput(priceEditor.Text, out var enteredPrice))
                    {
                        priceEditor.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                        priceLine.UnitPrice = enteredPrice;
                        RecalculateLineFromCurrentValues(priceLine);
                    }
                }

                var isQuantityColumn = HeaderMatches(currentColumn, "الكمية");
                if (isQuantityColumn && currentItem is InvoiceLineWriteDto quantityLine)
                {
                    var quantityCell = FindCell(grid, quantityLine, currentColumn);
                    var quantityEditor = Keyboard.FocusedElement as TextBox
                        ?? (quantityCell == null ? null : FindVisualChild<TextBox>(quantityCell));

                    if (quantityEditor != null)
                    {
                        var quantityProcessed = await ProcessQuantityEditAsync(quantityLine, quantityEditor);
                        if (quantityProcessed)
                            _quantityEditsProcessedByEnter.Add(quantityLine);
                        if (!quantityProcessed)
                        {
                            RecalculateTotals();
                            e.Handled = true;
                            return;
                        }
                    }
                }

                try
                {
                    grid.CommitEdit(DataGridEditingUnit.Cell, true);
                    grid.CommitEdit(DataGridEditingUnit.Row, true);
                }
                catch { }

                if (isPriceColumn)
                {
                    RecalculateTotals();
                    FocusBarcodeInputDeferred();
                    e.Handled = true;
                    return;
                }

                if (currentItem is InvoiceLineWriteDto currentLine &&
                    HeaderMatches(currentColumn, "الكمية") &&
                    _currentInvoice.InvoiceType != InvoiceType.Sale && !currentLine.PartialSaleResolved)
                {
                    _pendingFefoEditedLine = currentLine;
                    _hasPendingFefoSplit = true;
                    grid.Dispatcher.BeginInvoke(async () =>
                    {
                        var targetLine = await ProcessPendingFefoSplitAsync() ?? currentLine;
                        MoveGridFocusAfterEnter(grid, targetLine, grid.Items.IndexOf(targetLine), currentColumn);
                    }, DispatcherPriority.Background);
                }
                else
                {
                    RecalculateTotals();
                    MoveGridFocusAfterEnter(grid, currentItem, rowIndex, currentColumn);
                }

                e.Handled = true;
                return;
            }

            if (e.Key is Key.Left or Key.Right)
            {
                try
                {
                    grid.CommitEdit(DataGridEditingUnit.Cell, true);
                    grid.CommitEdit(DataGridEditingUnit.Row, true);
                }
                catch { }

                var nextColumn = FindAdjacentEditableColumn(grid, currentColumn, e.Key == Key.Left);
                if (nextColumn != null)
                    MoveGridFocusToCell(grid, currentItem, nextColumn);

                e.Handled = true;
                return;
            }

            var targetRowIndex = e.Key == Key.Up ? rowIndex - 1 : rowIndex + 1;
            if (targetRowIndex >= 0 && targetRowIndex < grid.Items.Count)
            {
                var targetItem = grid.Items[targetRowIndex];
                var targetColumn = currentColumn.IsReadOnly
                    ? GetEditableColumns(grid).FirstOrDefault()
                    : currentColumn;
                if (targetColumn != null)
                    MoveGridFocusToCell(grid, targetItem, targetColumn);
            }

            e.Handled = true;
        }

        // Down on the unit cell opens its list instead of moving to the line below, and the keys pressed
        // inside the open list belong to the list. With a single unit there is nothing to choose, so
        // Down moves on. Returns true when the key needs nothing more from the grid.
        private bool TryHandleUnitListKey(DataGrid grid, object item, DataGridColumn column, KeyEventArgs e)
        {
            _openUnitListForLine = null;

            if (UnitListKeyboard.FindOpenList(e.OriginalSource, InvoiceUnitColumn) != null)
                return true;

            if (e.Key != Key.Down ||
                e.KeyboardDevice.Modifiers != ModifierKeys.None ||
                column != InvoiceUnitColumn ||
                item is not InvoiceLineWriteDto line ||
                line.ProductId <= 0)
                return false;

            var cell = FindCell(grid, line, column);
            var unitList = cell == null ? null : FindVisualChild<ComboBox>(cell);
            if (unitList?.ItemsSource != null)
            {
                if (!UnitListKeyboard.Open(unitList))
                    return false;

                e.Handled = true;
                return true;
            }

            // The cell is not open for editing, or its units are still loading:
            // InvoiceUnitCombo_Loaded opens the list when they arrive.
            _openUnitListForLine = line;
            if (unitList == null)
                MoveGridFocusToCell(grid, line, column);

            e.Handled = true;
            return true;
        }

        private void MoveGridFocusAfterEnter(DataGrid grid, object item, int rowIndex, DataGridColumn currentColumn)
        {
            if (rowIndex < 0)
                return;

            // Enter on the quantity ends the line: on to the next barcode. The same from a price that
            // cannot be edited here (reached with the mouse). Discount and unit are reached with the arrows.
            var priceColumn = FindColumnByHeader(grid, "السعر");
            if (priceColumn != null && IsDisplayOnlyColumn(priceColumn) &&
                (currentColumn == priceColumn || HeaderMatches(currentColumn, "الكمية")))
            {
                FocusBarcodeGridCellDeferred();
                return;
            }

            var nextColumn = FindAdjacentEditableColumn(grid, currentColumn, moveLeft: true);
            var targetRowIndex = rowIndex;
            if (nextColumn == null)
            {
                targetRowIndex++;
                if (targetRowIndex >= grid.Items.Count)
                {
                    AddEmptyBarcodeLineAndFocus(grid);
                    return;
                }

                var editableColumns = GetEditableColumns(grid);
                nextColumn = grid.FlowDirection == FlowDirection.RightToLeft
                    ? editableColumns.LastOrDefault()
                    : editableColumns.FirstOrDefault();

                // The empty line at the end accepts a barcode only; its other cells have nothing to edit.
                if (grid.Items[targetRowIndex] is InvoiceLineWriteDto targetLine && IsEmptyBarcodeLine(targetLine))
                    nextColumn = GetBarcodeColumn(grid) ?? nextColumn;
            }

            if (nextColumn != null)
                MoveGridFocusToCell(grid, grid.Items[targetRowIndex], nextColumn);
        }

        private DataGridColumn? FindAdjacentEditableColumn(DataGrid grid, DataGridColumn currentColumn, bool moveLeft)
        {
            var columns = GetEditableColumns(grid);
            var currentIndex = columns.IndexOf(currentColumn);
            if (currentIndex < 0)
            {
                if (!IsDisplayOnlyColumn(currentColumn))
                    return columns.FirstOrDefault();

                // Reached with the mouse: go on from its own place in the line.
                var towardsNext = moveLeft == (grid.FlowDirection == FlowDirection.RightToLeft);
                return towardsNext
                    ? columns.FirstOrDefault(column => column.DisplayIndex > currentColumn.DisplayIndex)
                    : columns.LastOrDefault(column => column.DisplayIndex < currentColumn.DisplayIndex);
            }

            var step = grid.FlowDirection == FlowDirection.RightToLeft
                ? (moveLeft ? 1 : -1)
                : (moveLeft ? -1 : 1);
            var targetIndex = currentIndex + step;
            return targetIndex >= 0 && targetIndex < columns.Count
                ? columns[targetIndex]
                : null;
        }

        private static List<DataGridColumn> GetEditableColumns(DataGrid grid)
        {
            return grid.Columns
                .Where(column => column.Visibility == Visibility.Visible
                    && !column.IsReadOnly
                    && !IsDisplayOnlyColumn(column))
                .OrderBy(column => column.DisplayIndex)
                .ToList();
        }

        // A template column without an editing template (the sale price) has no editor to open, even while
        // its IsReadOnly is false: ConfigureReturnGrid clears that flag for each new sale invoice. If the
        // column gets an editing template, the arrows and Enter stop on it again.
        private static bool IsDisplayOnlyColumn(DataGridColumn column)
        {
            return column is DataGridTemplateColumn
            {
                CellEditingTemplate: null,
                CellEditingTemplateSelector: null
            };
        }

        private void MoveGridFocusToCell(DataGrid grid, object item, DataGridColumn column)
        {
            grid.Dispatcher.BeginInvoke(() =>
            {
                ClearInvoiceDiscountSelection();
                var targetCell = new DataGridCellInfo(item, column);
                grid.SelectedCells.Clear();
                grid.SelectedCells.Add(targetCell);
                grid.SelectedIndex = grid.Items.IndexOf(item);
                grid.CurrentCell = targetCell;
                grid.ScrollIntoView(item, column);
                grid.UpdateLayout();
                grid.Focus();
                Keyboard.Focus(grid);

                // Read-only columns (expiry, available quantity, tax, total) must
                // never enter edit mode; otherwise WPF attempts a TwoWay binding
                // against their calculated display properties.
                if (column.IsReadOnly)
                    return;

                grid.BeginEdit();
                grid.UpdateLayout();

                var cell = FindCell(grid, item, column);
                var textBox = cell == null ? null : FindVisualChild<TextBox>(cell);
                if (textBox != null)
                {
                    textBox.Focus();
                    Keyboard.Focus(textBox);
                    textBox.SelectAll();
                    return;
                }

                var comboBox = cell == null ? null : FindVisualChild<ComboBox>(cell);
                if (comboBox != null)
                {
                    comboBox.Focus();
                    Keyboard.Focus(comboBox);
                }
            }, DispatcherPriority.Background);
        }

        private static DataGridCell? FindCell(DataGrid grid, object item, DataGridColumn column)
        {
            if (grid.ItemContainerGenerator.ContainerFromItem(item) is not DataGridRow row)
                return null;

            return FindVisualChildren<DataGridCell>(row)
                .FirstOrDefault(cell => cell.Column == column);
        }

        #endregion
        private void RequestBrowseReload()
        {
            _pendingBrowseReload = true;
            if (!_browseIsLoading)
            {
                _ = ReloadBrowseAsync();
            }
        }

        private async Task LoadBrowseSubCategoriesAsync()
        {
            await _posDataOperationSemaphore.WaitAsync();
            try
            {
                var result = await _stockService.GetPosBrowseSubCategoriesAsync();
                if (result == null || !result.Success || result.Data == null)
                    return;

                SubCategories.Clear();
                foreach (var subCategory in result.Data)
                    SubCategories.Add(subCategory);

                SyncCategoryTabSelection();
            }
            catch
            {
                // Keep POS usable even if subcategory loading fails.
            }
            finally
            {
                _posDataOperationSemaphore.Release();
            }
        }

        private void BrowseSearchDebounceTimer_Tick(object? sender, EventArgs e)
        {
            _browseSearchDebounceTimer.Stop();
            RequestBrowseReload();
        }

        private async Task ReloadBrowseAsync()
        {
            _pendingBrowseReload = false;
            _browsePageNumber = 1;
            _browseHasMore = true;

            Products.Clear();
            ProductSuggestions.Clear();
            FilteredProducts.Clear();
            _loadedProductIds.Clear();

            await LoadNextBrowsePageAsync(reset: true);
        }

        private async Task LoadNextBrowsePageAsync(bool reset = false)
        {
            if (_browseIsLoading || !_browseHasMore)
                return;

            _browseIsLoading = true;
            var loadingShown = false;
            await _posDataOperationSemaphore.WaitAsync();

            _browseLoadCts?.Cancel();
            _browseLoadCts?.Dispose();
            _browseLoadCts = new CancellationTokenSource();
            var token = _browseLoadCts.Token;

            try
            {
                if (reset)
                {
                    _loading.Show();
                    loadingShown = true;
                }

                var result = await _stockService.GetPosBrowsePageAsync(
                    _browsePageNumber,
                    BrowsePageSize,
                    _browseSearchText,
                    _selectedBrowseSubCategoryId);

                if (token.IsCancellationRequested)
                    return;

                if (result == null || !result.Success || result.Data == null)
                {
                    MessageBox.Show(result?.Message ?? UiText.T("خطأ عند تحميل المنتجات", "Error loading products"), UiText.T("خطأ", "Error"));
                    _browseHasMore = false;
                    return;
                }

                var items = result.Data.Items?.ToList() ?? new List<PosBrowseItemDto>();
                foreach (var item in items)
                {
                    if (item.ProductId <= 0 || !_loadedProductIds.Add(item.ProductId))
                        continue;

                    var product = MapBrowseItemToProduct(item);

                    Products.Add(product);
                    FilteredProducts.Add(product);
                    ProductSuggestions.Add(product);
                }

                _browseHasMore = (_browsePageNumber * BrowsePageSize) < result.Data.TotalCount &&
                                items.Count == BrowsePageSize;

                if (items.Count > 0)
                    _browsePageNumber++;
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested)
                    MessageBox.Show($"{UiText.T("خطأ عند تحميل المنتجات", "Error loading products")}: {ex.Message}", UiText.T("خطأ", "Error"));
            }
            finally
            {
                _browseIsLoading = false;
                if (loadingShown)
                    _loading.Hide();

                if (_pendingBrowseReload && !_browseIsLoading)
                    _ = ReloadBrowseAsync();

                _posDataOperationSemaphore.Release();
            }
        }

        private void SyncCategoryTabSelection()
        {
            foreach (var toggleButton in FindVisualChildren<ToggleButton>(CategoryTabsControl))
            {
                if (toggleButton.Tag is SubCategoryReadDto subCategory)
                {
                    toggleButton.IsChecked = _selectedBrowseSubCategoryId.HasValue &&
                                             subCategory.Id == _selectedBrowseSubCategoryId.Value;
                }
                else
                {
                    toggleButton.IsChecked = false;
                }
            }
        }

        private void CategoryTabButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not ToggleButton toggleButton || toggleButton.Tag is not SubCategoryReadDto subCategory)
                return;

            _selectedBrowseSubCategoryId = toggleButton.IsChecked == true ? subCategory.Id : null;
            SyncCategoryTabSelection();
            RequestBrowseReload();
        }

        private void ProductSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            _browseSearchText = ProductSearchBox.Text.Trim();
            _browseSearchDebounceTimer.Stop();
            _browseSearchDebounceTimer.Start();
        }

        private async void ProductCardsScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            // Infinite scroll: load the next page when the user is near the bottom.
            if (e.ExtentHeight <= 0 || e.ViewportHeight <= 0)
                return;

            if (e.VerticalOffset + e.ViewportHeight < e.ExtentHeight - 240)
                return;

            await LoadNextBrowsePageAsync();
        }

        private async void ProductCard_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button || button.Tag is not ProductReadDto product)
                return;

            await AddProductToInvoiceAsync(product, moveFocusToQuantity: false);
            FocusBarcodeGridCellDeferred();
        }

        private async Task LoadSellableProductsAsync()
        {
            // Phase 1: use the lightweight POS browse API instead of loading full stock graphs.
            var result = await _stockService.GetPosBrowsePageAsync(1, BrowsePageSize, null, null);
            if (result == null || !result.Success || result.Data == null)
                return;

            Products.Clear();
            ProductSuggestions.Clear();
            _loadedProductIds.Clear();

            foreach (var item in result.Data.Items ?? Array.Empty<PosBrowseItemDto>())
            {
                if (item.ProductId <= 0 || !_loadedProductIds.Add(item.ProductId))
                    continue;

                var product = MapBrowseItemToProduct(item);

                Products.Add(product);
                ProductSuggestions.Add(product);
            }
        }

        private Task EnsureSelectedProductVisibleAsync(ProductReadDto? selectedProduct)
        {
            if (selectedProduct == null || _loadedProductIds.Contains(selectedProduct.Id))
                return Task.CompletedTask;

            _loadedProductIds.Add(selectedProduct.Id);
            Products.Add(selectedProduct);
            ProductSuggestions.Add(selectedProduct);
            return Task.CompletedTask;
        }

        private static ProductReadDto MapBrowseItemToProduct(PosBrowseItemDto item)
        {
            return new ProductReadDto
            {
                Id = item.ProductId,
                Name = item.Name,
                ITEMCODE = item.ItemCode,
                SubCategoryId = item.SubCategoryId,
                TaxExempt = item.TaxExempt,
                TaxRate = item.TaxRate,
                CurrentStockQuantity = item.AvailableQuantity,
                CurrentSalePrice = item.CurrentSalePrice,
                LastCostIncludingTax = item.LastCostIncludingTax,
                AverageCostIncludingTax = item.AverageCostIncludingTax
            };
        }

        // ===================== INVOICE TOTALS AND LINE PRICING =====================
        private decimal CalculateGrossSalesBeforeInvoiceDiscount()
        {
            var isReturnInvoice = _currentInvoice.InvoiceType is InvoiceType.Return or InvoiceType.PurchaseReturn;
            return isReturnInvoice
                ? _invoiceLines.Sum(line => line is ReturnInvoiceLine returnLine
                    ? -(returnLine.ReturnedQuantity * line.UnitPrice)
                    : line.Quantity * line.UnitPrice)
                : _invoiceLines.Sum(line => line.LineTotal);
        }

        private void RecalculateTotals()
        {
            RefreshDistributedInvoiceDiscount();
            RefreshRemainingAfterSale();
            var isReturnInvoice = _currentInvoice.InvoiceType is InvoiceType.Return or InvoiceType.PurchaseReturn;

            decimal GetSignedLineTotal(InvoiceLineWriteDto line)
                => line is ReturnInvoiceLine returnLine
                    ? -(returnLine.ReturnedQuantity * line.UnitPrice)
                    : line.Quantity * line.UnitPrice;

            decimal GetSignedLineSubtotal(InvoiceLineWriteDto line)
            {
                if (line is not ReturnInvoiceLine returnLine)
                    return line.LineSubTotal;

                var signedTotal = -(returnLine.ReturnedQuantity * line.UnitPrice);
                var divisor = line.TaxExempt ? 1m : 1m + Math.Max(0m, line.TaxRate) / 100m;
                return line.TaxExempt || divisor <= 0m
                    ? signedTotal
                    : Math.Round(signedTotal / divisor, 3);
            }

            var grossSales = CalculateGrossSalesBeforeInvoiceDiscount();
            _currentInvoice.SubTotal = isReturnInvoice
                ? _invoiceLines.Sum(GetSignedLineSubtotal)
                : _invoiceLines.Sum(l => l.LineSubTotal);
            _currentInvoice.TotalTax = isReturnInvoice
                ? _invoiceLines.Sum(line => GetSignedLineTotal(line) - GetSignedLineSubtotal(line))
                : _invoiceLines.Sum(l => l.TaxAmount);
            _currentInvoice.TotalCOGS = isReturnInvoice
                ? _invoiceLines.Sum(line => line is ReturnInvoiceLine returnLine
                    ? -(returnLine.ReturnedQuantity * line.UnitCost)
                    : line.Quantity * line.UnitCost)
                : _invoiceLines.Sum(l => l.Quantity * l.UnitCost);
            // Distributed discounts are already included in LineTotal.
            // Keep legacy held-invoice header amounts until the user replaces them.
            var requestedDiscount = _hasDistributedInvoiceDiscount
                ? 0m
                : _currentInvoice.DiscountAmount ?? 0m;
            var discount = grossSales > 0m
                ? Math.Clamp(requestedDiscount, 0m, grossSales)
                : 0m;
            _currentInvoice.DiscountAmount = discount;
            _currentInvoice.NetSales = _currentInvoice.SubTotal - discount;
            _currentInvoice.GrossProfit = _currentInvoice.NetSales - _currentInvoice.TotalCOGS;
            _currentInvoice.TotalAmount = grossSales - discount;

            foreach (var line in _invoiceLines)
            {
                var decision = _rowColorRuleService.Classify(
                    line.ExpiryDate == default ? null : line.ExpiryDate,
                    line.AvailableQuantitySnapshot,
                    line.LineDiscountPercent,
                    line.SelectedProduct?.SubCategoryId,
                    line.SelectedProduct?.SubCategory?.Name,
                    scope: "POS",
                    productId: line.ProductId);
                line.RowBackground = decision.BackgroundColor;
                line.RowForeground = decision.ForegroundColor;
                line.RowAccent = decision.AccentColor;
                line.RefreshCalculatedProperties();
            }

            TotalTextBlock.Text = _currentInvoice.TotalAmount.ToString("0.000");
            _isUpdatingInvoiceDiscountText = true;
            try
            {
                if (!DiscountTextBox.IsKeyboardFocusWithin)
                    DiscountTextBox.Text = GetInvoiceDiscountInputText(discount);
            }
            finally
            {
                _isUpdatingInvoiceDiscountText = false;
            }
            DiscountSummaryText.Text = (_hasDistributedInvoiceDiscount
                ? _invoiceDiscountRows.Values.Sum()
                : discount).ToString("0.000");
            NetTotalText.Text = _currentInvoice.TotalAmount.ToString("0.000");

            var invoiceItemCount = _invoiceLines.Count(line => line.ProductId > 0);
            var invoiceQuantity = _invoiceLines
                .Where(line => line.ProductId > 0)
                .Sum(line => Math.Abs(line.Quantity));

            InvoiceItemBadge.Text = $"{invoiceItemCount} صنف";
            StatusItemCount.Text = $"العدد: {invoiceItemCount}";
            StatusQtyCount.Text = $"الكمية: {invoiceQuantity:0.000}";
            StatusTotal.Text = $"الإجمالي: {_currentInvoice.TotalAmount:0.000}";
            UpdateInsuranceSummary();
        }
        #region Product, unit, stock, and pricing helpers
        private async Task<bool> ApplyLinePricingFromProductAsync(
            InvoiceLineWriteDto line,
            ProductReadDto product,
            int? preferredUnitId = null,
            decimal? knownUnitPurchasePrice = null,
            bool deferProductResolution = false)
        {
            var shouldApplyDefaultDiscount = line.UnitPrice == 0m
                && line.LineDiscountAmount == 0m;

            if (!deferProductResolution && !HasHydratedUnits(product))
                product = await ResolveProductWithUnitsAsync(product);

            var productUnits = product.ProductUnits?.ToList() ?? new List<ProductUnitReadDto>();
            if (productUnits.Count == 0)
                return false;

            var selectedUnit = preferredUnitId.HasValue
                ? productUnits.FirstOrDefault(unit => unit.Id == preferredUnitId.Value)
                : ProductUnitSelector.GetDefaultSaleUnit(productUnits) ?? productUnits.FirstOrDefault();

            if (selectedUnit == null)
                return false;

            // Product Search already has the selected unit's current cost. Reuse
            // it for that path instead of loading the full stock graph again.
            // FEFO allocation remains the authoritative stock/cost validation.
            StockReadDto? stock = null;
            PosProductSearchResultDto? cachedStockRow = null;
            if (!knownUnitPurchasePrice.HasValue)
            {
                // Reuse the POS stock snapshot when the product was loaded by
                // the browse/search flow. FEFO allocation remains authoritative
                // for the final cost and availability.
                if (!_stockLookup.TryGetValue((product.Id, selectedUnit.Id), out stock))
                {
                    // Use the POS catalog cache (loaded at startup) before going to the remote database.
                    cachedStockRow = ProductSearchWindow.GetCachedStockRow(product.Id, selectedUnit.Id);
                    if (cachedStockRow is not { StockQuantity: > 0m })
                    {
                        cachedStockRow = null;
                        var stocks = await GetAvailableStocksForProductAsync(product.Id);
                        stock = stocks.FirstOrDefault(item => item.ProductUnitId == selectedUnit.Id);
                    }
                }
            }

            var quantityPerUnit = selectedUnit.QuantityPerUnit > 0 ? selectedUnit.QuantityPerUnit : 1m;
            // The stock setting decides: the lot price or the product card price.
            var unitPrice = SalePricePolicy.Pick(
                stock?.SalePrice > 0m ? stock.SalePrice : cachedStockRow?.StockSalePrice ?? 0m,
                selectedUnit.SalePrice);
            var lineTotal = line.Quantity * unitPrice;
            var unitCost = knownUnitPurchasePrice
                ?? stock?.PurchasePrice
                ?? (cachedStockRow?.StockPurchasePrice > 0m ? cachedStockRow.StockPurchasePrice : (decimal?)null)
                ?? selectedUnit.PurchasePrice;
            var costTotal = line.Quantity * unitCost;
            var taxExempt = product.TaxExempt ?? false;
            var taxRate = taxExempt ? 0m : Math.Max(0m, product.TaxRate ?? 0m);
            var divisor = 1m + taxRate / 100m;
            var lineSubTotal = taxExempt || divisor <= 0m
                ? lineTotal
                : Math.Round(lineTotal / divisor, 3);

            line.SelectedProduct = product;
            line.ProductId = product.Id;
            line.ProductName = product.Name;
            line.ProductUnitId = selectedUnit.Id;
            line.ProductUnit = MapProductUnit(selectedUnit);
            line.QuantityPerUnitSnapshot = quantityPerUnit;
            line.BaseQuantity = line.Quantity * line.QuantityPerUnitSnapshot;
            line.UnitPrice = unitPrice;
            line.UnitCost = unitCost;
            line.ExpiryDate = product.CurrentExpiryDate ?? stock?.ExpiryDate ?? cachedStockRow?.ExpiryDate ?? default;
            line.TaxExempt = taxExempt;
            line.TaxRate = taxRate;
            line.LineSubTotal = lineSubTotal;
            line.TaxAmount = Math.Round(lineTotal - lineSubTotal, 3);
            line.ProfitBeforeTax = lineSubTotal - costTotal;
            line.Profit = line.ProfitBeforeTax;
            line.AvailableQuantitySnapshot = product.CurrentStockQuantity;
            line.UnitNameSnapshot = selectedUnit.Unit?.Name;

            if (shouldApplyDefaultDiscount)
            {
                var defaultDiscountPercent = _rowColorRuleService.GetDefaultDiscountPercent(
                    product.SubCategoryId,
                    product.SubCategory?.Name,
                    scope: "POS",
                    productId: product.Id);

                if (defaultDiscountPercent is > 0m)
                {
                    var candidatePercent = Math.Clamp(defaultDiscountPercent.Value, 0m, 100m);
                    if (!IsLineDiscountBlocked(line, candidatePercent))
                    {
                        line.LineDiscountIsPercentage = true;
                        line.LineDiscountPercent = candidatePercent;
                        line.LineDiscountInput = $"{candidatePercent:0.000}%";
                        RecalculateLineFromCurrentValues(line);
                    }
                }
            }

            return true;
        }
        #endregion

        private static bool TryCommitZeroQuantity(InvoiceLineWriteDto line, TextBox textBox)
        {
            if (!string.IsNullOrWhiteSpace(textBox.Text) &&
                (!TryParseDecimalInput(textBox.Text, out var quantity) || quantity != 0m))
                return false;

            line.Quantity = 0m;
            line.BaseQuantity = 0m;
            line.LineSubTotal = 0m;
            line.TaxAmount = 0m;
            line.ProfitBeforeTax = 0m;
            line.Profit = 0m;
            line.PartialSaleResolved = false;
            textBox.Text = 0m.ToString("0.000", CultureInfo.InvariantCulture);
            return true;
        }

        private async Task<bool> ProcessQuantityEditAsync(InvoiceLineWriteDto line, TextBox textBox)
        {
            if (TryCommitZeroQuantity(line, textBox))
                return true;

            if (!TryParseDecimalInput(textBox.Text, out var quantity) ||
                quantity < 0m || HasMoreThanThreeDecimalPlaces(quantity))
            {
                MessageBox.Show(
                    UiText.T("كمية غير صالحة", "Invalid quantity"),
                    UiText.T("تنبيه", "Notice"));
                return false;
            }

            if (_currentInvoice.InvoiceType == InvoiceType.Sale && quantity == decimal.Truncate(quantity))
            {
                var stock = ProductSearchWindow.GetCachedStockQuantity(line.ProductId, line.ProductUnitId);
                if (stock.HasValue)
                {
                    var factor = line.QuantityPerUnitSnapshot > 0m ? line.QuantityPerUnitSnapshot : 1m;
                    var otherBaseQuantity = _invoiceLines
                        .Where(other => other != line && other.ProductId == line.ProductId && other.Quantity > 0m)
                        .Sum(other => other.BaseQuantity);
                    var available = Math.Max(0m, stock.Value - otherBaseQuantity / factor);
                    line.AvailableQuantitySnapshot = stock.Value;
                    if (quantity > available + StockQuantityTolerance)
                    {
                        textBox.Text = line.Quantity.ToString("0.000", CultureInfo.InvariantCulture);
                        ShowPaymentValidationMessage(
                            UiText.Translate("الكمية المتوفرة") + $" {FormatLineStock(line, available)}",
                            UiText.T("تنبيه", "Notice"));
                        return false;
                    }
                }

                RestoreRegularPricingAfterPartialSale(line);
                line.PartialSaleResolved = false;

                // More than the chosen lot holds: keep what it covers here and let the
                // cashier choose the lot for the rest once the cell edit has finished.
                var lotUnits = decimal.Truncate(line.PreferredLotQuantity ?? 0m);
                if (lotUnits >= 1m && quantity > lotUnits && line.SelectedProduct != null)
                {
                    var product = line.SelectedProduct;
                    var unitId = line.ProductUnitId;
                    var unitPrice = line.UnitPrice;
                    var extraQuantity = quantity - lotUnits;
                    quantity = lotUnits;
                    textBox.Text = quantity.ToString("0.000", CultureInfo.InvariantCulture);
                    _ = Dispatcher.BeginInvoke(new Action(async () =>
                    {
                        try
                        {
                            await AddProductToInvoiceAsync(
                                product,
                                moveFocusToQuantity: false,
                                preferredUnitId: unitId,
                                quantity: extraQuantity,
                                unitPriceOverride: unitPrice,
                                cachedAvailableQuantity: stock,
                                deferStockAllocation: true);
                        }
                        catch (Exception ex)
                        {
                            MessageBox.Show(ex.Message, UiText.T("خطأ", "Error"));
                        }
                    }), DispatcherPriority.Background);
                }

                line.Quantity = quantity;
                RecalculateLineFromCurrentValues(line);
                return true;
            }

            // Partial sale is off for this activity: settle a decimal quantity here, before the piece
            // stock check and before the line is touched, so the line stays exactly as it was.
            if (!RaccoonWarehouse.Domain.Settings.BusinessProfile.OffersPartialSale &&
                quantity != decimal.Truncate(quantity))
            {
                // A piece quantity that is already on the line (held invoice, exchange of an old
                // piece sale) is not new input: leave the line alone when it was not changed.
                if (quantity == Math.Abs(line.Quantity))
                    return true;

                // Put the old quantity back first, so a commit raised while the message is open reads it.
                textBox.Text = line.Quantity.ToString("0.000", CultureInfo.InvariantCulture);
                RefusePartialQuantityWhenNotOffered(quantity);
                return false;
            }

            // Pieces are checked against the product's whole stock (all lots) before the line changes.
            if (_currentInvoice.InvoiceType == InvoiceType.Sale && line.ProductUnit is { AllowFractionalSale: true } pieceUnit)
            {
                var pieceStock = ProductSearchWindow.GetCachedStockQuantity(line.ProductId, line.ProductUnitId);
                if (pieceStock.HasValue)
                {
                    var pieceFactor = line.QuantityPerUnitSnapshot > 0m ? line.QuantityPerUnitSnapshot : 1m;
                    var otherBaseQuantity = _invoiceLines
                        .Where(other => other != line && other.ProductId == line.ProductId && other.Quantity > 0m)
                        .Sum(other => other.BaseQuantity);
                    var availableUnits = Math.Max(0m, pieceStock.Value - otherBaseQuantity / pieceFactor);
                    if (ToRealUnitQuantity(quantity, true, pieceUnit.FractionalPartsPerUnit) >
                        availableUnits + StockQuantityTolerance)
                    {
                        textBox.Text = line.Quantity.ToString("0.000", CultureInfo.InvariantCulture);
                        ShowPaymentValidationMessage(
                            UiText.Translate("الكمية المتوفرة") + $" {FormatLineStock(line, availableUnits)}",
                            UiText.T("تنبيه", "Notice"));
                        return false;
                    }
                }
            }

            RestoreRegularPricingAfterPartialSale(line);
            line.PartialSaleResolved = false;
            var partialSale = await ResolvePartialSaleAsync(line, quantity);
            if (!partialSale.Success)
            {
                textBox.Text = line.Quantity.ToString("0.000", CultureInfo.InvariantCulture);
                return false;
            }

            quantity = partialSale.Quantity;
            if (quantity == decimal.Truncate(quantity))
                line.PartialSaleResolved = false;
            textBox.Text = quantity.ToString("0.000", CultureInfo.InvariantCulture);

            if (_currentInvoice.InvoiceType is InvoiceType.Return or InvoiceType.Exchange)
            {
                line.Quantity = -quantity;
                line.BaseQuantity = -quantity * (line.QuantityPerUnitSnapshot > 0 ? line.QuantityPerUnitSnapshot : 1m);
                RecalculateLineFromCurrentValues(line);
                return true;
            }

            line.Quantity = quantity;
            var cachedQuantity = _currentInvoice.InvoiceType == InvoiceType.Sale
                ? ProductSearchWindow.GetCachedStockQuantity(line.ProductId, line.ProductUnitId)
                : null;
            var availableQuantity = cachedQuantity
                ?? await GetAvailableQuantityForProductUnitAsync(line.ProductId, line.ProductUnitId);
            line.AvailableQuantitySnapshot = availableQuantity;
            if (availableQuantity <= 0m)
            {
                MessageBox.Show(
                    UiText.T(
                        $"الصنف {line.ProductName} غير متوفر حالياً في المخزون، وتمت إزالته من الفاتورة.",
                        $"The item {line.ProductName} is currently unavailable in stock and was removed from the invoice."),
                    UiText.T("تنبيه", "Notice"));
                _invoiceLines.Remove(line);
                return false;
            }

            // quantity is now in the stored W.PPP form; compare it with the stock in real units.
            var requestedUnits = line.ProductUnit is { AllowFractionalSale: true } resolvedUnit &&
                ProductUnitService.TrySplitNormalizedRetailQuantity(
                    quantity, resolvedUnit.FractionalPartsPerUnit, out var requestedWholeUnits, out var requestedPieces)
                ? requestedWholeUnits + requestedPieces / resolvedUnit.FractionalPartsPerUnit
                : quantity;
            if (requestedUnits > availableQuantity + StockQuantityTolerance)
            {
                MessageBox.Show(
                    UiText.T(
                        $"الكمية المطلوبة للصنف {line.ProductName} أكبر من الكمية المتوفرة. سيتم تعديل الكمية إلى الكمية المتوفرة.",
                        $"The requested quantity for {line.ProductName} is greater than available stock. The quantity will be adjusted to the available quantity."),
                    UiText.T("تنبيه", "Notice"));
                line.Quantity = availableQuantity;
                textBox.Text = availableQuantity.ToString("0.000", CultureInfo.InvariantCulture);
            }

            RecalculateLineFromCurrentValues(line);
            return true;
        }

        private void RestoreRegularPricingAfterPartialSale(InvoiceLineWriteDto line)
        {
            if (!line.PartialSaleResolved)
                return;

            line.UnitPrice = GetDefaultSalePrice(line);

            if (_stockLookup.TryGetValue((line.ProductId, line.ProductUnitId), out var stock) &&
                stock.PurchasePrice > 0m)
            {
                line.UnitCost = stock.PurchasePrice;
                return;
            }

            var productUnit = FindProductForLine(line)?.ProductUnits?
                .FirstOrDefault(unit => unit.Id == line.ProductUnitId);
            if (productUnit?.PurchasePrice > 0m)
                line.UnitCost = productUnit.PurchasePrice;
        }

        private async void InvoiceGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
        {
            if (e.EditAction != DataGridEditAction.Commit || e.Row.Item is not InvoiceLineWriteDto line)
                return;

            var textBox = e.EditingElement as TextBox;
            if (textBox == null && (HeaderMatches(e.Column, "الكمية") || e.Column == GetReturnQuantityColumn(InvoiceGrid)))
                textBox = FindVisualChild<TextBox>(e.EditingElement);
            if (textBox == null)
                return;

            var header = e.Column.Header?.ToString();
            if (string.IsNullOrWhiteSpace(header))
                return;

            // Line discounts are committed by the editor's LostFocus handler.
            // The textbox uses an explicit binding, so relying on the grid
            // commit event alone can leave the edited value unapplied.
            if (header.Contains("Discount", StringComparison.OrdinalIgnoreCase))
                return;

            if (header.Contains("Discount", StringComparison.OrdinalIgnoreCase))
            {
                var rawDiscount = textBox.Text.Trim();
                if (_invoiceDiscountRows.ContainsKey(line) &&
                    string.Equals(rawDiscount, line.LineDiscountInput.Trim(), StringComparison.Ordinal))
                    return;
                var isPercentage = rawDiscount.EndsWith('%');
                var enteredDiscount = isPercentage ? rawDiscount[..^1].Trim() : rawDiscount;
                var grossLineTotal = Math.Abs(line.Quantity * line.UnitPrice);

                if (!TryParseDecimalInput(enteredDiscount, out var discountValue) || discountValue < 0m)
                {
                    MessageBox.Show(
                        UiText.T("أدخل الخصم كقيمة مثل 0.200 أو كنسبة مثل 1%.", "Enter a discount amount such as 0.200 or a percentage such as 1%."),
                        UiText.T("تنبيه", "Notice"));
                    textBox.Text = line.LineDiscountInput;
                }
                else
                {
                    var discountAmount = isPercentage
                        ? Math.Round(grossLineTotal * discountValue / 100m, 3, MidpointRounding.AwayFromZero)
                        : Math.Round(discountValue, 3, MidpointRounding.AwayFromZero);
                    var valid = isPercentage ? discountValue <= 100m : discountAmount <= grossLineTotal;

                    if (!valid)
                    {
                        MessageBox.Show(
                            UiText.T("الخصم يجب ألا يتجاوز إجمالي السطر.", "The discount cannot exceed the line total."),
                            UiText.T("تنبيه", "Notice"));
                        textBox.Text = line.LineDiscountInput;
                    }
                    else
                    {
                        var candidateDiscountPercent = grossLineTotal <= 0m
                            ? 0m
                            : Math.Round(discountAmount / grossLineTotal * 100m, 3, MidpointRounding.AwayFromZero);
                        if (IsLineDiscountBlocked(line, candidateDiscountPercent))
                        {
                            textBox.Text = line.LineDiscountInput;
                            return;
                        }

                        DetachDistributedInvoiceDiscount(line);
                        line.LineDiscountIsPercentage = isPercentage;
                        line.LineDiscountAmount = discountAmount;
                        line.LineDiscountInput = isPercentage
                            ? $"{discountValue:0.000}%"
                            : $"{discountAmount:0.000}";
                        textBox.Text = line.LineDiscountInput;
                    }
                }

                RecalculateLineFromCurrentValues(line);
                RecalculateTotals();
                return;
            }

            if (_currentInvoice.InvoiceType is InvoiceType.Return or InvoiceType.PurchaseReturn &&
                e.Row.Item is ReturnInvoiceLine returnLine &&
                header.Contains("Returned Quantity", StringComparison.OrdinalIgnoreCase))
            {
                var returnMessage = string.Empty;
                if (!TryParseDecimalInput(textBox.Text, out var returnedQuantity) ||
                    !TrySetReturnedQuantity(returnLine, returnedQuantity, out returnMessage))
                {
                    MessageBox.Show(
                        string.IsNullOrEmpty(returnMessage)
                            ? UiText.T($"الكمية المرتجعة يجب أن تكون بين صفر و{returnLine.ReturnableQuantity:0.000}.", $"Returned quantity must be between zero and {returnLine.ReturnableQuantity:0.000}.")
                            : returnMessage,
                        UiText.T("تنبيه", "Notice"));
                    returnLine.ReturnedQuantity = 0m;
                    line.Quantity = 0m;
                    textBox.Text = 0m.ToString("0.000", CultureInfo.InvariantCulture);
                }
                else
                {
                    // The cell binding writes the text back on commit, so it must hold the stored
                    // form (0.4 typed for four pieces is kept as 0.004).
                    textBox.Text = returnLine.ReturnedQuantity.ToString("0.000", CultureInfo.InvariantCulture);
                }

                RecalculateTotals();
                return;
            }

            if (header.Contains("Discount", StringComparison.OrdinalIgnoreCase) || header.Contains("خصم"))
            {
                var enteredDiscount = textBox.Text.Trim().TrimEnd('%');
                if (!TryParseDecimalInput(enteredDiscount, out var discountPercent) ||
                    discountPercent < 0m || discountPercent > 100m)
                {
                    MessageBox.Show(
                        UiText.T("نسبة الخصم يجب أن تكون بين 0 و 100.", "Discount percentage must be between 0 and 100."),
                        UiText.T("تنبيه", "Notice"));
                    textBox.Text = line.LineDiscountPercent.ToString("0.000", CultureInfo.InvariantCulture);
                }
                else
                {
                    if (IsLineDiscountBlocked(line, discountPercent))
                    {
                        textBox.Text = line.LineDiscountPercent.ToString("0.000", CultureInfo.InvariantCulture);
                        return;
                    }

                    DetachDistributedInvoiceDiscount(line);
                    line.LineDiscountPercent = discountPercent;
                    textBox.Text = line.LineDiscountPercent.ToString("0.000", CultureInfo.InvariantCulture);
                }

                RecalculateLineFromCurrentValues(line);
                RecalculateTotals();
                return;
            }

            if (HeaderMatches(e.Column, "الكمية"))
            {
                if (_quantityEditsProcessedByEnter.Remove(line))
                    return;

                if (TryCommitZeroQuantity(line, textBox))
                {
                    RecalculateTotals();
                    return;
                }

                if (_currentInvoice.InvoiceType == InvoiceType.Sale)
                {
                    await ProcessQuantityEditAsync(line, textBox);
                    RecalculateTotals();
                    return;
                }

                // A new edit must pass through partial-sale validation again.
                line.PartialSaleResolved = false;
                if (!TryParseDecimalInput(textBox.Text, out var quantity) ||
                    quantity < 0 || HasMoreThanThreeDecimalPlaces(quantity))
                {
                    MessageBox.Show(UiText.T("كمية غير صالحة", "Invalid quantity"), UiText.T("تنبيه", "Notice"));
                    line.Quantity = _currentInvoice.InvoiceType is InvoiceType.Return or InvoiceType.Exchange
                        ? -Math.Max(Math.Abs(line.Quantity), 1m)
                        : 1m;
                }
                else
                {
                    var partialSale = await ResolvePartialSaleAsync(line, quantity);
                    if (!partialSale.Success)
                    {
                        textBox.Text = line.Quantity.ToString("0.000", CultureInfo.InvariantCulture);
                        return;
                    }
                    quantity = partialSale.Quantity;
                    if (quantity == decimal.Truncate(quantity))
                        line.PartialSaleResolved = false;
                    textBox.Text = quantity.ToString("0.000", CultureInfo.InvariantCulture);

                    if (_currentInvoice.InvoiceType is InvoiceType.Return or InvoiceType.Exchange)
                    {
                        line.Quantity = -quantity;
                        line.BaseQuantity = -quantity * (line.QuantityPerUnitSnapshot > 0 ? line.QuantityPerUnitSnapshot : 1m);
                        RecalculateTotals();
                        return;
                    }

                    line.Quantity = quantity;

                    var availableQuantity = await GetAvailableQuantityForProductUnitAsync(line.ProductId, line.ProductUnitId);
                    line.AvailableQuantitySnapshot = availableQuantity;
                    if (availableQuantity <= 0)
                    {
                        MessageBox.Show(
                            UiText.T(
                                $"الصنف {line.ProductName} غير متوفر حالياً في المخزون، وتمت إزالته من الفاتورة.",
                                $"The item {line.ProductName} is currently unavailable in stock and was removed from the invoice."),
                            UiText.T("تنبيه", "Notice"));

                        _invoiceLines.Remove(line);
                        RecalculateTotals();
                        return;
                    }

                    if (quantity > availableQuantity)
                    {
                        MessageBox.Show(
                            UiText.T(
                                $"الكمية المطلوبة للصنف {line.ProductName} أكبر من الكمية المتوفرة. الكمية المطلوبة: {quantity:0.000}، الكمية المتوفرة: {availableQuantity:0.000}. سيتم تعديل الكمية إلى الكمية المتوفرة.",
                                $"The requested quantity for {line.ProductName} is greater than available stock. Requested: {quantity:0.000}, available: {availableQuantity:0.000}. The quantity will be adjusted to the available quantity."),
                            UiText.T("تنبيه", "Notice"));

                        line.Quantity = availableQuantity;
                        textBox.Text = availableQuantity.ToString("0.000");
                    }
                }
            }
            else if (header.Contains("السعر") || header.Contains(UiText.Translate("السعر")))
            {
                var originalUnitPrice = line.UnitPrice;

                if (!TryParseDecimalInput(textBox.Text, out var unitPrice))
                {
                    MessageBox.Show(UiText.T("يرجى إدخال سعر صحيح.", "Please enter a valid price."), UiText.T("تنبيه", "Notice"));
                }
                else
                {
                    line.UnitPrice = unitPrice;
                }
            }
            else
            {
                return;
            }

            if (HeaderMatches(e.Column, "الكمية") && !line.PartialSaleResolved)
            {
                _pendingFefoEditedLine = line;
                _hasPendingFefoSplit = true;
                return;
            }

            RecalculateLineFromCurrentValues(line);
            RecalculateTotals();
        }

        private async void InvoiceGrid_CurrentCellChanged(object? sender, EventArgs e)
        {
            await ProcessPendingFefoSplitAsync();
        }

        #region Stock availability and FEFO allocation
        private async Task<InvoiceLineWriteDto?> ProcessPendingFefoSplitAsync()
        {
            if (!_hasPendingFefoSplit || _pendingFefoEditedLine == null || _isProcessingPendingFefoSplit)
                return null;

            var pendingLine = _pendingFefoEditedLine;
            var resetVersion = _posResetVersion;
            _pendingFefoEditedLine = null;
            _hasPendingFefoSplit = false;
            _isProcessingPendingFefoSplit = true;

            try
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    InvoiceGrid.CommitEdit(DataGridEditingUnit.Cell, true);
                    InvoiceGrid.CommitEdit(DataGridEditingUnit.Row, true);
                }, DispatcherPriority.Background);

                if (resetVersion != _posResetVersion)
                    return null;

                return await SplitEditedLineByFefoAsync(pendingLine);
            }
            finally
            {
                _isProcessingPendingFefoSplit = false;
            }
        }
        private bool TryGetActiveCashierSession(out CashierSessionReadDto? session)
        {
            session = _userSession.CurrentCashierSession;
            if (session?.Status == SessionStatus.Open)
                return true;

            ShowPaymentValidationMessage(
                UiText.T("لا توجد جلسة الصيدلي مفتوحة. الرجاء فتح جلسة أولاً.", "There is no open pharmacist session. Please open a session first."),
                UiText.T("خطأ", "Error"),
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            RefreshSessionButtons();
            return false;
        }


        // ===================== BARCODE PROCESSING AND PRODUCT INSERTION =====================
        private async void BarcodeTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;

            var barcode = BarcodeTextBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(barcode)) return;

            e.Handled = true;
            BarcodeTextBox.Clear();
            try
            {
                await ProcessBarcodeAsync(barcode);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, UiText.T("خطأ", "Error"));
            }
            finally
            {
                EnsureEmptyBarcodeLine();
                FocusBarcodeInput();
            }
            return;

            BarcodeTextBox.Clear();
            await _addProductGate.WaitAsync();
            try
            {
                //var result = await _productService.(barcode);
                var result = await _productService.GetAllWithFilteringAndIncludeAsync(
                            p => p.ITEMCODE.ToString() == barcode ||
                                 p.ProductUnits!.Any(unit => unit.AlternateBarcode == barcode),
                            new Expression<Func<Product, object>>[]
                            {
                                p => p.SubCategory,
                                p => p.Brand,
                                p => p.ProductUnits
                            });
                if (result == null || result.Data == null || result.Data.Count == 0)
                {
                    var createProductPrompt = MessageBox.Show(
                        UiText.T(
                            "الصنف غير موجود. هل تريد إنشاءه الآن؟",
                            "The item was not found. Do you want to create it now?"),
                        UiText.T("تنبيه", "Notice"),
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question);

                    if (createProductPrompt == MessageBoxResult.Yes)
                    {
                        var createProductWindow = _serviceProvider.GetRequiredService<CreateProduct>();
                        createProductWindow.Owner = this;
                        createProductWindow.InitialItemCode = barcode;
                        createProductWindow.ShowDialog();
                    }

                    return;
                }
                var product = result.Data.FirstOrDefault();
                if (product == null)
                {
                    MessageBox.Show(UiText.T("الصنف غير موجود.", "The item was not found."), UiText.T("تنبيه", "Notice"));
                    return;
                }

                await AddProductToInvoiceCoreAsync(product, moveFocusToQuantity: false);

            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, UiText.T("خطأ", "Error"));
            }
            finally
            {
                _addProductGate.Release();
                EnsureEmptyBarcodeLine();
                FocusBarcodeInput();
            }
        }

        private async Task<ProductReadDto?> FindProductByBarcodeAsync(string barcode)
        {
            var normalizedBarcode = BarcodeLookup.Normalize(barcode);
            if (string.IsNullOrWhiteSpace(normalizedBarcode))
                return null;

            // GS1 QR codes start with AI 01 followed by the 14-digit GTIN.
            // Use that GTIN for the same lookup used by a normal barcode scan.
            var lookupBarcode = normalizedBarcode;

            List<PosProductSearchResultDto> rows;
            if (ProductSearchWindow.TryGetCachedBarcodeRows(lookupBarcode, out var cachedRows))
            {
                rows = cachedRows.ToList();
            }
            else
            {
                var searchResult = await _stockService.SearchPosProductsAsync(null, lookupBarcode, 100);
                rows = searchResult?.Data ?? new List<PosProductSearchResultDto>();
            }
            var productGroups = rows.GroupBy(row => row.ProductId).ToList();

            var exactGroup = productGroups.FirstOrDefault(group => group.Any(row =>
                BarcodeLookup.MatchesItemCode(row.ItemCode, lookupBarcode) ||
                (!string.IsNullOrWhiteSpace(row.AlternateBarcode) &&
                 string.Equals(row.AlternateBarcode.Trim(), lookupBarcode, StringComparison.OrdinalIgnoreCase))));

            // SearchPosProductsAsync performs an exact indexed lookup for
            // alternate barcodes. Catalog rows expose only the legacy primary
            // barcode, so one returned product group is also an exact match.
            if (exactGroup == null && productGroups.Count == 1)
                exactGroup = productGroups[0];

            // Barcode input must never fall back to the first broad search result.
            // A scanner may send a prefix/control character or an unknown code; in
            // either case, selecting another product would be unsafe.
            if (exactGroup == null)
                return null;

            var selectedRows = exactGroup;

            var firstRow = selectedRows.First();
            var productUnits = selectedRows
                .GroupBy(row => row.ProductUnitId)
                .Select(group => group.First())
                .Select(row => new ProductUnitReadDto
                {
                    Id = row.ProductUnitId,
                    ProductId = row.ProductId,
                    AlternateBarcode = row.AlternateBarcode,
                    SalePrice = row.UnitSalePrice,
                    PurchasePrice = row.UnitPurchasePrice,
                    QuantityPerUnit = row.QuantityPerUnit,
                    AllowFractionalSale = row.AllowFractionalSale,
                    FractionalPartsPerUnit = row.FractionalPartsPerUnit,
                    FractionalPartName = row.FractionalPartName,
                    FractionalSalePrice = row.FractionalSalePrice,
                    FractionalSaleCost = row.FractionalSaleCost,
                    IsBaseUnit = row.IsBaseUnit,
                    IsDefaultSaleUnit = row.IsDefaultSaleUnit,
                    IsDefaultPurchaseUnit = row.IsDefaultPurchaseUnit,
                    Unit = new UnitReadDto { Id = 0, Name = row.UnitName }
                })
                .ToList();

            // Matched through the extra barcodes table: keep the scanned code for display only.
            var matchedByStoredBarcode = selectedRows.Any(row =>
                BarcodeLookup.MatchesItemCode(row.ItemCode, lookupBarcode) ||
                (!string.IsNullOrWhiteSpace(row.AlternateBarcode) &&
                 string.Equals(row.AlternateBarcode.Trim(), lookupBarcode, StringComparison.OrdinalIgnoreCase)));
            if (!matchedByStoredBarcode)
                foreach (var unit in productUnits)
                    unit.AlternateBarcodes = new List<string> { lookupBarcode };

            return new ProductReadDto
            {
                Id = firstRow.ProductId,
                Name = firstRow.ProductName,
                ITEMCODE = firstRow.ItemCode,
                TaxExempt = firstRow.TaxExempt,
                TaxRate = firstRow.TaxRate,
                CurrentExpiryDate = selectedRows
                    .Where(row => row.ExpiryDate.HasValue)
                    .OrderBy(row => row.ExpiryDate)
                    .Select(row => row.ExpiryDate)
                    .FirstOrDefault(),
                ProductUnits = productUnits
            };
        }

        private async Task<bool> ProcessBarcodeAsync(string barcode, InvoiceLineWriteDto? targetLine = null)
        {
            await _addProductGate.WaitAsync();
            try
            {
                barcode = BarcodeLookup.Normalize(barcode);
                if (string.IsNullOrWhiteSpace(barcode))
                    return false;

                var product = await FindProductByBarcodeAsync(barcode);
                if (product == null)
                {
                    var localizedCreateProductPrompt = MessageBox.Show(
                        UiText.T(
                            "الصنف غير موجود. هل تريد إنشاءه الآن؟",
                            "The item was not found. Do you want to create it now?"),
                        UiText.T("تنبيه", "Notice"),
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question);

                    if (localizedCreateProductPrompt == MessageBoxResult.Yes)
                    {
                        var createProductWindow = _serviceProvider.GetRequiredService<CreateProduct>();
                        createProductWindow.Owner = this;
                        createProductWindow.InitialItemCode = barcode;
                        createProductWindow.ShowDialog();
                    }

                    return false;

                    var createProductPrompt = MessageBox.Show(
                        UiText.T("الصنف غير موجود. هل تريد إنشاءه الآن؟", "The item was not found. Do you want to create it now?"),
                        UiText.T("تنبيه", "Notice"),
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question);

                    if (createProductPrompt == MessageBoxResult.Yes)
                    {
                        var createProductWindow = _serviceProvider.GetRequiredService<CreateProduct>();
                        createProductWindow.Owner = this;
                        createProductWindow.InitialItemCode = barcode;
                        createProductWindow.ShowDialog();
                    }

                    return false;
                }

                var preferredUnitId = product.ProductUnits?
                    .FirstOrDefault(unit =>
                        !string.IsNullOrWhiteSpace(unit.AlternateBarcode) &&
                        string.Equals(unit.AlternateBarcode.Trim(), barcode.Trim(), StringComparison.OrdinalIgnoreCase))?
                    .Id;

                var selectedUnitId = preferredUnitId
                    ?? ProductUnitSelector.GetDefaultSaleUnit(product.ProductUnits ?? Array.Empty<ProductUnitReadDto>())?.Id
                    ?? product.ProductUnits?.FirstOrDefault()?.Id;
                decimal? cachedAvailableQuantity = null;
                decimal? knownUnitPurchasePrice = null;
                decimal? cachedSalePrice = null;
                var deferStockAllocation = false;

                // Use the catalog warmed during POS startup for barcode scans.
                // Final lot allocation and stock validation remain authoritative
                // when the invoice is saved.
                if (ProductSearchWindow.TryGetCachedBarcodeRows(barcode, out var cachedRows))
                {
                    var cachedRow = cachedRows.FirstOrDefault(row => row.ProductUnitId == selectedUnitId);
                    if (cachedRow == null || cachedRow.StockQuantity <= 0m)
                    {
                        ShowPaymentValidationMessage(
                            UiText.T("هذا الصنف غير متوفر حالياً في المخزون.", "This product is currently unavailable in stock."),
                            UiText.T("تنبيه", "Notice"),
                            MessageBoxButton.OK,
                            MessageBoxImage.Information);
                        return false;
                    }

                    cachedAvailableQuantity = cachedRow.StockQuantity;
                    knownUnitPurchasePrice = cachedRow.StockPurchasePrice > 0m
                        ? cachedRow.StockPurchasePrice
                        : cachedRow.UnitPurchasePrice;
                    cachedSalePrice = SalePricePolicy.Pick(cachedRow.StockSalePrice, cachedRow.UnitSalePrice);
                    deferStockAllocation = true;
                }

                if (targetLine != null)
                {
                    // Use the same fast insertion path as product search. The
                    // final invoice save still performs authoritative allocation.
                    return await AddProductToInvoiceCoreAsync(
                        product,
                        moveFocusToQuantity: false,
                        preferredUnitId: selectedUnitId,
                        unitPriceOverride: cachedSalePrice,
                        knownUnitPurchasePrice: knownUnitPurchasePrice,
                        cachedAvailableQuantity: cachedAvailableQuantity,
                        deferStockAllocation: deferStockAllocation);
                }

                return await AddProductToInvoiceCoreAsync(
                    product,
                    moveFocusToQuantity: false,
                    preferredUnitId: selectedUnitId,
                    unitPriceOverride: cachedSalePrice,
                    knownUnitPurchasePrice: knownUnitPurchasePrice,
                    cachedAvailableQuantity: cachedAvailableQuantity,
                    deferStockAllocation: deferStockAllocation);
            }
            finally
            {
                _addProductGate.Release();
            }
        }

        private async void ProductBarcodeTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter || sender is not TextBox textBox ||
                textBox.DataContext is not InvoiceLineWriteDto line)
                return;

            var barcode = textBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(barcode))
                return;

            e.Handled = true;
            if (!await ProcessBarcodeAsync(barcode, line))
            {
                FocusBarcodeGridCellDeferred();
                return;
            }

            InvoiceGrid.CommitEdit(DataGridEditingUnit.Cell, true);
            InvoiceGrid.CommitEdit(DataGridEditingUnit.Row, true);
            if (line.ProductId <= 0)
                _invoiceLines.Remove(line);
            AddEmptyBarcodeLineAndFocus(InvoiceGrid);
            return;

            try
            {
                var product = await FindProductByBarcodeAsync(barcode);
                if (product == null)
                {
                    MessageBox.Show(
                        UiText.T("الصنف غير موجود.", "The item was not found."),
                        UiText.T("تنبيه", "Notice"));
                    return;
                }

                line.Quantity = 1m;
                if (!await ApplyLinePricingFromProductAsync(line, product))
                {
                    MessageBox.Show(
                        UiText.T("لا توجد وحدات معرفة لهذا الصنف.", "There are no units defined for this item."),
                        UiText.T("تنبيه", "Notice"));
                    return;
                }

                RecalculateTotals();
                InvoiceGrid.CommitEdit(DataGridEditingUnit.Cell, true);
                InvoiceGrid.CommitEdit(DataGridEditingUnit.Row, true);

                AddEmptyBarcodeLineAndFocus(InvoiceGrid);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, UiText.T("خطأ", "Error"));
            }
        }

        private async Task<bool> EnsureAllFractionalSalesConfiguredAsync()
        {
            if (_currentInvoice.InvoiceType is InvoiceType.Return or InvoiceType.Exchange or InvoiceType.PurchaseReturn)
                return true;

            // Shortcuts are converted at the point of entry. Never reinterpret
            // stored quantities or stock-lot fractions as new keyboard input.
            foreach (var line in _invoiceLines.Where(line => line.ProductId > 0 && line.Quantity > 0m &&
                         line.Quantity != decimal.Truncate(line.Quantity) && !line.PartialSaleResolved))
            {
                // Partial sale is off for this activity: one neutral message, and the save stays blocked.
                if (RefusePartialQuantityWhenNotOffered(line.Quantity))
                    return false;

                // Payment can be clicked while the asynchronous cell-commit
                // handler is still finishing. Re-run the configured in-memory
                // resolution so a valid partial line is not rejected because
                // its UI-only marker has not been restored yet.
                if (await TryResolveConfiguredPartialSaleAsync(line))
                    continue;

                MessageBox.Show(this,
                    UiText.T("أعد إدخال الكمية الجزئية من حقل الكمية ليتم تحويلها إلى أشرطة كاملة قبل الحفظ.",
                        "Re-enter the partial quantity in the quantity field so it is converted to whole tapes before saving."),
                    UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            return true;
        }

        private async Task<bool> TryResolveConfiguredPartialSaleAsync(InvoiceLineWriteDto line)
        {
            if (!TryGetPartialSaleUnits(line, out var units))
                return false;

            var source = units.FirstOrDefault(unit => unit.Id == line.ProductUnitId);
            if (source == null || !source.AllowFractionalSale ||
                ProductUnitService.IsTapeUnitName(source.Unit?.Name) ||
                source.QuantityPerUnit <= 0m || source.FractionalPartsPerUnit < 2m ||
                source.FractionalPartsPerUnit != decimal.Truncate(source.FractionalPartsPerUnit))
                return false;

            var fractionalPrice = source.FractionalSalePrice;
            var fractionalCost = source.FractionalSaleCost;
            if (fractionalPrice is null or <= 0m || fractionalCost is null or < 0m)
                return false;

            if (!ProductUnitService.TryConvertPartialQuantity(line.Quantity, source.FractionalPartsPerUnit, out _))
                return false;

            var resolution = await ResolvePartialSaleAsync(line, line.Quantity);
            return resolution.Success && line.PartialSaleResolved;
        }

        private async Task<bool> AddProductToInvoiceAsync(
            ProductReadDto product,
            bool moveFocusToQuantity = true,
            int? preferredUnitId = null,
            decimal quantity = 1m,
            decimal? unitPriceOverride = null,
            decimal? knownUnitPurchasePrice = null,
            decimal? cachedAvailableQuantity = null,
            bool deferStockAllocation = false)
        {
            await _addProductGate.WaitAsync();
            try
            {
                return await AddProductToInvoiceCoreAsync(
                    product,
                    moveFocusToQuantity,
                    preferredUnitId,
                    quantity,
                    unitPriceOverride,
                    knownUnitPurchasePrice,
                    cachedAvailableQuantity,
                    deferStockAllocation);
            }
            finally
            {
                _addProductGate.Release();
            }
        }

        private async Task<bool> AddProductToInvoiceCoreAsync(
            ProductReadDto product,
            bool moveFocusToQuantity = true,
            int? preferredUnitId = null,
            decimal quantity = 1m,
            decimal? unitPriceOverride = null,
            decimal? knownUnitPurchasePrice = null,
            decimal? cachedAvailableQuantity = null,
            bool deferStockAllocation = false)
        {
            if (product == null || quantity <= 0)
            {
                if (quantity <= 0)
                    MessageBox.Show(UiText.T("الكمية يجب أن تكون أكبر من صفر.", "Quantity must be greater than zero."), UiText.T("تنبيه", "Notice"));
                return false;
            }

            if (_currentInvoice.InvoiceType is InvoiceType.Return or InvoiceType.PurchaseReturn)
                return await AddProductToReturnInvoiceCoreAsync(product, preferredUnitId, quantity);

            // Partial sale is off for this activity. A decimal quantity from the search window arrives
            // with deferStockAllocation, which skips the partial-sale gate below: stop it here, before
            // any line is created. Returns were routed away on the line above and are not affected.
            if (RefusePartialQuantityWhenNotOffered(quantity))
                return false;

            var timing = System.Diagnostics.Stopwatch.StartNew();
            var stepTiming = System.Diagnostics.Stopwatch.StartNew();
            LogPosTiming("add item start", timing, stepTiming);

            // 1. Resolve the catalog product and its sale units.
            if (!HasHydratedUnits(product))
                product = await ResolveProductWithUnitsAsync(product);
            LogPosTiming("add item resolve product and units", timing, stepTiming);

            var productUnits = product.ProductUnits?.ToList() ?? new List<ProductUnitReadDto>();
            var selectedUnit = (preferredUnitId.HasValue ? productUnits.FirstOrDefault(unit => unit.Id == preferredUnitId.Value) : null) ?? ProductUnitSelector.GetDefaultSaleUnit(productUnits) ?? productUnits.FirstOrDefault();
            if (selectedUnit == null)
            {
                MessageBox.Show(
                    UiText.T(
                        "الصنف موجود في النظام لكن لا توجد له وحدات معرفة.",
                        "The item exists in the system, but no units are defined for it."),
                    UiText.T("تنبيه", "Notice"));
                return false;
            }

            if (!ValidateProductSalePolicy(product))
                return false;

            var availableBeforeInsert = cachedAvailableQuantity;
            if (!deferStockAllocation)
            {
                // Trust a positive quantity from the POS catalog cache; FEFO allocation right after is authoritative.
                var cachedQuantity = ProductSearchWindow.GetCachedStockQuantity(product.Id, selectedUnit.Id);
                availableBeforeInsert = cachedQuantity is > 0m
                    ? cachedQuantity
                    : await GetAvailableQuantityForProductUnitAsync(product.Id, selectedUnit.Id);
            }

            if (!deferStockAllocation && availableBeforeInsert <= 0m)
            {
                ShowPaymentValidationMessage(
                    $"The item {product.Name} is currently unavailable in stock and was not added to the invoice.",
                    UiText.T("تنبيه", "Notice"));
                FocusBarcodeGridCellDeferred();
                return false;
            }

            if (!deferStockAllocation && quantity != decimal.Truncate(quantity))
            {
                var partialLine = new InvoiceLineWriteDto
                {
                    ProductId = product.Id,
                    ProductName = product.Name,
                    ProductUnitId = selectedUnit.Id,
                    ProductUnit = MapProductUnit(selectedUnit),
                    SelectedProduct = product,
                    Quantity = quantity,
                    UnitPrice = unitPriceOverride ?? selectedUnit.SalePrice
                };
                var partialSale = await ResolvePartialSaleAsync(partialLine, quantity);
                if (!partialSale.Success)
                    return false;
                quantity = partialSale.Quantity;
                product = partialLine.SelectedProduct!;
                selectedUnit = product.ProductUnits!.First(unit => unit.Id == partialLine.ProductUnitId);
                unitPriceOverride = partialLine.UnitPrice;
                knownUnitPurchasePrice = partialLine.UnitCost;
            }

            // 2. Merge with an existing unit line or prepare a new invoice line.
            var isMixedQuantity = quantity != decimal.Truncate(quantity);
            var (hasSeveralLots, lotParts) = await ChooseLotsForAddAsync(product, selectedUnit, quantity);
            LogPosTiming("add item lot selection", timing, stepTiming);
            foreach (var (chosenLot, partQuantity) in lotParts)
            {
            // With several lots, only a line of the same lot can take the quantity.
            var existingLine = isMixedQuantity ? null : _invoiceLines
                .FirstOrDefault(l => l.ProductId == product.Id &&
                                     l.ProductUnitId == selectedUnit.Id &&
                                     (!hasSeveralLots || l.PreferredStockLotId == chosenLot?.StockLotId) &&
                                     !l.PartialSaleResolved);

            if (existingLine != null)
            {
                existingLine.Quantity += partQuantity;
                existingLine.UnitNameSnapshot =
                    selectedUnit.Unit?.Name
                    ?? existingLine.UnitNameSnapshot
                    ?? existingLine.ProductUnit?.Unit?.Name;
            }
            else
            {
                var line = _invoiceLines.FirstOrDefault(l =>
                    l.ProductId <= 0 &&
                    l.ProductUnitId <= 0 &&
                    string.IsNullOrWhiteSpace(l.ProductName) &&
                    l.UnitPrice == 0m &&
                    l.UnitCost == 0m);

                if (line == null)
                {
                    line = new InvoiceLineWriteDto();
                    _invoiceLines.Add(line);
                }

                line.Quantity = partQuantity;
                if (!await ApplyLinePricingFromProductAsync(
                        line,
                        product,
                        selectedUnit.Id,
                        knownUnitPurchasePrice,
                        deferProductResolution: deferStockAllocation))
                {
                    MessageBox.Show(UiText.T("لا توجد وحدات معرفة لهذا الصنف.", "There are no units defined for this item."), UiText.T("تنبيه", "Notice"));
                    return false;
                }
                if (unitPriceOverride.HasValue)
                    line.UnitPrice = unitPriceOverride.Value;
                if (chosenLot != null)
                {
                    line.PreferredStockLotId = chosenLot.StockLotId;
                    line.PreferredLotQuantity = chosenLot.AvailableQuantity;
                    line.ExpiryDate = chosenLot.ExpiryDate ?? default;
                    if (!isMixedQuantity && chosenLot.SalePrice > 0m)
                        line.UnitPrice = chosenLot.SalePrice;
                }
                if (isMixedQuantity)
                {
                    // Preserve the partial-sale resolution through FEFO line
                    // splitting so a selected lot's regular sale price cannot
                    // overwrite the configured per-piece price.
                    line.PartialSaleResolved = true;
                    line.BaseQuantity = ProductUnitService.TryConvertNormalizedRetailQuantityToBaseQuantity(
                        quantity,
                        selectedUnit.FractionalPartsPerUnit,
                        selectedUnit.QuantityPerUnit,
                        out var resolvedBaseQuantity)
                        ? resolvedBaseQuantity
                        : line.BaseQuantity;
                }

                LogPosTiming("add item apply pricing", timing, stepTiming);
            }
            }
            if (hasSeveralLots)
            {
                foreach (var lotLine in _invoiceLines.Where(l => l.ProductId == product.Id && l.ProductUnitId == selectedUnit.Id))
                    RecalculateLineFromCurrentValues(lotLine);
            }
            // 3. Allocate available stock using FEFO and refresh line snapshots.
            var targetUnitId = selectedUnit.Id;
            var availableAfterAllocation = deferStockAllocation || hasSeveralLots
                ? null
                : await SplitDraftLinesByFefoAsync(product.Id, targetUnitId, askForLot: false);
            LogPosTiming("add item FEFO allocation", timing, stepTiming);
            // SplitDraftLinesByFefoAsync already performs the authoritative
            // allocation check. If no split is needed (for example, a manually
            // discounted existing line), retain the initial availability value
            // instead of issuing another database lookup.
            var refreshedAvailableQuantity = availableAfterAllocation ?? availableBeforeInsert ?? 0m;
            LogPosTiming("add item available quantity", timing, stepTiming);
            foreach (var invoiceLine in _invoiceLines.Where(l => l.ProductId == product.Id && l.ProductUnitId == targetUnitId))
            {
                invoiceLine.AvailableQuantitySnapshot = refreshedAvailableQuantity;
                invoiceLine.UnitNameSnapshot =
                    selectedUnit.Unit?.Name
                    ?? invoiceLine.UnitNameSnapshot
                    ?? invoiceLine.ProductUnit?.Unit?.Name;
            }

            // 4. Recalculate totals and restore the cashier's expected focus.
            RecalculateTotals();
            LogPosTiming("add item UI refresh and totals", timing, stepTiming);
            PosPerformanceLogger.Write("add item total", timing.ElapsedMilliseconds, timing.ElapsedMilliseconds);

            if (moveFocusToQuantity)
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (InvoiceGrid.Items.Count == 0)
                        return;

                    var targetLine = _invoiceLines
                        .LastOrDefault(l => l.ProductId == product.Id && l.ProductUnitId == targetUnitId)
                        ?? _invoiceLines.LastOrDefault();
                    if (targetLine == null)
                        return;

                    MoveGridFocusToColumn(InvoiceGrid, targetLine, "الكمية");
                }), System.Windows.Threading.DispatcherPriority.Input);
            }

            return true;
        }

        // Products known to have more than one active lot, so adding a single-lot product
        // does not cost a database round trip.
        private static readonly TimeSpan MultiLotProductsLifetime = TimeSpan.FromMinutes(3);
        private HashSet<int>? _multiLotProductIds;
        private DateTime _multiLotProductsLoadedAt;
        private bool _isLoadingMultiLotProducts;

        private async Task RefreshMultiLotProductsAsync()
        {
            if (_isLoadingMultiLotProducts)
                return;

            _isLoadingMultiLotProducts = true;
            try
            {
                using var scope = _serviceProvider.CreateScope();
                var stockService = scope.ServiceProvider.GetRequiredService<IStockService>();
                _multiLotProductIds = await stockService.GetMultiLotProductIdsAsync();
                _multiLotProductsLoadedAt = DateTime.UtcNow;
                // Same background pass: pick up a change of the sale price source or of who chooses the lot, made on another computer.
                await scope.ServiceProvider.GetRequiredService<IInventoryCostingSettingsService>().LoadPosPoliciesAsync();
            }
            catch (Exception ex)
            {
                // Without the list every add simply reads the product's lots.
                System.Diagnostics.Debug.WriteLine($"[POS lots] {ex.Message}");
            }
            finally
            {
                _isLoadingMultiLotProducts = false;
            }
        }

        /// <summary>
        /// Shows the lots of a product that has several, so the cashier chooses the one being sold.
        /// A null lot means the program picks it when the invoice is saved.
        /// </summary>
        private async Task<(bool HasSeveralLots, List<(PosStockLotOptionDto? Lot, decimal Quantity)> Parts)> ChooseLotsForAddAsync(
            ProductReadDto product,
            ProductUnitReadDto unit,
            decimal quantity)
        {
            var parts = new List<(PosStockLotOptionDto? Lot, decimal Quantity)>();
            var listIsFresh = _multiLotProductIds != null &&
                DateTime.UtcNow - _multiLotProductsLoadedAt < MultiLotProductsLifetime;
            if (!listIsFresh)
                _ = RefreshMultiLotProductsAsync();

            // Setting "automatic": no lot window; the lots are taken in the automatic issue order.
            if (PosLotSelectionPolicy.Current == PosLotSelectionMode.Automatic)
            {
                parts.Add((null, quantity));
                return (false, parts);
            }

            if (listIsFresh && !_multiLotProductIds!.Contains(product.Id))
            {
                parts.Add((null, quantity));
                return (false, parts);
            }

            var result = await _stockService.GetPosStockLotOptionsAsync(product.Id, unit.Id);
            if (!result.Success || result.Data is not { Count: > 1 })
            {
                parts.Add((null, quantity));
                return (false, parts);
            }

            // Leave out what this invoice already takes from each lot.
            var factor = unit.QuantityPerUnit > 0m ? unit.QuantityPerUnit : 1m;
            var productLines = _invoiceLines
                .Where(line => line.ProductId == product.Id && line.Quantity > 0m && line.PreferredStockLotId is > 0)
                .ToList();
            foreach (var option in result.Data)
            {
                option.AvailableQuantity -= productLines
                    .Where(line => line.PreferredStockLotId == option.StockLotId)
                    .Sum(line => line.BaseQuantity) / factor;
            }
            var options = result.Data.Where(option => option.AvailableQuantity > 0m).ToList();
            var lastLotId = productLines.LastOrDefault()?.PreferredStockLotId;

            var isWholeQuantity = quantity == decimal.Truncate(quantity);
            var remaining = quantity;
            while (remaining > 0m && options.Count > 0)
            {
                var lot = options[0];
                if (options.Count > 1)
                {
                    var picker = new StockLotSelectionWindow(product.Name ?? $"#{product.Id}", options.ToList(), lastLotId)
                    {
                        // The search window (F1) can be open above the POS.
                        Owner = OwnedWindows.OfType<ProductSearchWindow>().FirstOrDefault(window => window.IsVisible)
                            ?? (Window)this
                    };
                    if (picker.ShowDialog() != true || picker.SelectedLot == null)
                        break;
                    lot = picker.SelectedLot;
                }

                // Split only on whole units. Strips, or a lot with just an opened pack left,
                // stay on one line and the save completes them from the next lot.
                var wholeUnits = decimal.Truncate(lot.AvailableQuantity);
                var take = isWholeQuantity && wholeUnits >= 1m ? Math.Min(remaining, wholeUnits) : remaining;
                parts.Add((lot, take));
                options.Remove(lot);
                remaining -= take;
            }

            if (remaining > 0m)
                parts.Add((null, remaining));
            return (true, parts);
        }

        private async Task<decimal?> SplitDraftLinesByFefoAsync(int productId, int productUnitId, bool askForLot = true)
        {
            var matchingLines = _invoiceLines
                .Where(l => l.ProductId == productId && l.ProductUnitId == productUnitId && l.Quantity > 0 && !l.PartialSaleResolved)
                .ToList();

            if (!matchingLines.Any())
                return null;

            // Preserve existing item discounts. Checkout still allocates and
            // validates every stock lot without merging these independent rows.
            if (matchingLines.Any(line => line.LineDiscountAmount > 0m && !_invoiceDiscountRows.ContainsKey(line)))
                return null;

            var templateLine = matchingLines.First();
            var insertIndex = _invoiceLines.IndexOf(templateLine);
            var totalQuantity = matchingLines.Sum(l => l.Quantity);
            var selectedLots = askForLot
                ? await SelectLotsForQuantityAsync(productId, productUnitId, totalQuantity)
                : null;
            var useSelectedLotSalePrice = selectedLots != null;

            var allocationResult = await AllocateInvoiceLinesAsync(productId, productUnitId, totalQuantity, selectedLots);

            if (!allocationResult.Success || allocationResult.Data == null || allocationResult.Data.Count == 0)
                return null;

            foreach (var line in matchingLines)
                _invoiceLines.Remove(line);

            foreach (var allocation in allocationResult.Data)
            {
                var splitLine = new InvoiceLineWriteDto
                {
                    SelectedProduct = templateLine.SelectedProduct,
                    ProductId = templateLine.ProductId,
                    ProductName = templateLine.ProductName,
                    ProductUnitId = templateLine.ProductUnitId,
                    PreferredStockLotId = allocation.StockLotId,
                    ProductUnit = templateLine.ProductUnit,
                    UnitNameSnapshot = templateLine.UnitNameSnapshot,
                    Quantity = allocation.Quantity,
                    QuantityPerUnitSnapshot = allocation.QuantityPerUnitSnapshot,
                    BaseQuantity = allocation.BaseQuantity,
                    PartialSaleResolved = templateLine.PartialSaleResolved,
                    // A manually selected lot supplies the lot-specific sale
                    // price. Automatic FEFO keeps the existing transaction price.
                    UnitPrice = !templateLine.PartialSaleResolved &&
                        useSelectedLotSalePrice && allocation.SalePrice > 0m
                        ? allocation.SalePrice
                        : templateLine.UnitPrice,
                    UnitCost = allocation.PurchasePrice,
                        PurchaseAcquisitionCost = allocation.HasAllocatedPurchaseCost
                            ? Math.Round(allocation.Quantity * allocation.PurchasePrice, 6) : null,
                    TaxExempt = templateLine.TaxExempt,
                    TaxRate = templateLine.TaxRate,
                    ExpiryDate = allocation.ExpiryDate ?? templateLine.ExpiryDate,
                    OriginalInvoiceId = templateLine.OriginalInvoiceId,
                    CreatedDate = templateLine.CreatedDate,
                    UpdatedDate = DateTime.Now
                };

                RecalculateLineFromCurrentValues(splitLine);
                _invoiceLines.Insert(insertIndex++, splitLine);
            }

            var availableAfterAllocation = allocationResult.Data
                .Select(allocation => allocation.AvailableQuantityAfterAllocation)
                .FirstOrDefault();
            return availableAfterAllocation;
        }

        private async Task<InvoiceLineWriteDto?> SplitEditedLineByFefoAsync(InvoiceLineWriteDto sourceLine)
        {
            if (sourceLine.ProductId <= 0 || sourceLine.ProductUnitId <= 0 || sourceLine.Quantity <= 0)
            {
                RecalculateLineFromCurrentValues(sourceLine);
                RecalculateTotals();
                return sourceLine;
            }

            var matchingLines = _invoiceLines
                .Where(l => l.ProductId == sourceLine.ProductId && l.ProductUnitId == sourceLine.ProductUnitId &&
                    l.Quantity > 0 && !l.PartialSaleResolved)
                .ToList();

            if (!matchingLines.Any())
            {
                RecalculateLineFromCurrentValues(sourceLine);
                RecalculateTotals();
                return sourceLine;
            }

            if (matchingLines.Any(line => line.LineDiscountAmount > 0m && !_invoiceDiscountRows.ContainsKey(line)))
            {
                RecalculateLineFromCurrentValues(sourceLine);
                RecalculateTotals();
                return sourceLine;
            }

            var templateLine = matchingLines.FirstOrDefault(l => ReferenceEquals(l, sourceLine)) ?? matchingLines.First();
            var insertIndex = _invoiceLines.IndexOf(matchingLines.First());
            var totalQuantity = matchingLines.Sum(l => l.Quantity);

            // Preserve lot choices already made for this invoice line. A
            // quantity edit should resize the existing allocation rather than
            // reopening the lot picker every time.
            var selectedLots = await GetPreviouslySelectedLotsAsync(
                sourceLine.ProductId, sourceLine.ProductUnitId, matchingLines);
            selectedLots ??= await SelectLotsForQuantityAsync(
                sourceLine.ProductId, sourceLine.ProductUnitId, totalQuantity);
            var allocationResult = await AllocateInvoiceLinesAsync(sourceLine.ProductId, sourceLine.ProductUnitId, totalQuantity, selectedLots);

            if (!allocationResult.Success || allocationResult.Data == null || allocationResult.Data.Count == 0)
            {
                var availableQuantity = await GetAvailableQuantityForProductUnitAsync(sourceLine.ProductId, sourceLine.ProductUnitId);
                if (availableQuantity > 0)
                {
                    var adjustedLots = await SelectLotsForQuantityAsync(sourceLine.ProductId, sourceLine.ProductUnitId, availableQuantity);
                    var adjustedResult = await AllocateInvoiceLinesAsync(sourceLine.ProductId, sourceLine.ProductUnitId, availableQuantity, adjustedLots);
                    if (adjustedResult.Success && adjustedResult.Data != null && adjustedResult.Data.Count > 0)
                    {
                        MessageBox.Show(
                            UiText.T(
                                $"الكمية المطلوبة للصنف {sourceLine.ProductName} غير متوفرة. تم تعديل الكمية إلى الحد الأقصى المتاح: {availableQuantity:0.000}",
                                $"The requested quantity for {sourceLine.ProductName} is not available. The quantity was adjusted to the maximum available: {availableQuantity:0.000}"),
                            UiText.T("تنبيه", "Notice"));

                        return ReplaceInvoiceLinesFromAllocations(
                            matchingLines,
                            templateLine,
                            insertIndex,
                            adjustedResult.Data,
                            useSelectedLotSalePrice: adjustedLots != null);
                    }
                }

                foreach (var line in matchingLines)
                    _invoiceLines.Remove(line);

                RecalculateTotals();
                MessageBox.Show(
                    UiText.T(
                        $"الصنف {sourceLine.ProductName} غير متوفر حالياً في المخزون، وتمت إزالته من الفاتورة.",
                        $"The item {sourceLine.ProductName} is currently unavailable in stock and was removed from the invoice."),
                    UiText.T("تنبيه", "Notice"));
                return null;
            }

            return ReplaceInvoiceLinesFromAllocations(
                matchingLines,
                templateLine,
                insertIndex,
                allocationResult.Data,
                useSelectedLotSalePrice: selectedLots != null);
        }

        private async Task<Result<List<StockLotAllocationDto>>> AllocateInvoiceLinesAsync(
            int productId,
            int productUnitId,
            decimal quantity,
            IReadOnlyList<PosStockLotOptionDto>? selectedLots = null)
        {
            if (selectedLots == null || selectedLots.Count == 0)
            {
                return await _stockService.AllocateOutgoingAsync(new[]
                {
                    new StockAllocationRequestDto
                    {
                        ProductId = productId,
                        ProductUnitId = productUnitId,
                        Quantity = quantity
                    }
                });
            }

            var requests = new List<StockAllocationRequestDto>();
            var remainingQuantity = quantity;
            foreach (var lot in selectedLots)
            {
                if (remainingQuantity <= 0)
                    break;

                var lotQuantity = Math.Min(remainingQuantity, lot.AvailableQuantity);
                if (lotQuantity <= 0)
                    continue;

                requests.Add(new StockAllocationRequestDto
                {
                    RequestIndex = requests.Count,
                    ProductId = productId,
                    ProductUnitId = productUnitId,
                    Quantity = lotQuantity,
                    PreferredStockLotId = lot.StockLotId
                });
                remainingQuantity -= lotQuantity;
            }

            if (remainingQuantity > 0)
            {
                requests.Add(new StockAllocationRequestDto
                {
                    RequestIndex = requests.Count,
                    ProductId = productId,
                    ProductUnitId = productUnitId,
                    Quantity = remainingQuantity
                });
            }

            return await _stockService.AllocateOutgoingAsync(requests);
        }

        private async Task<IReadOnlyList<PosStockLotOptionDto>?> SelectLotsForQuantityAsync(
            int productId,
            int productUnitId,
            decimal quantity)
        {
            if (PosLotSelectionPolicy.Current == PosLotSelectionMode.Automatic)
                return null;

            var optionsResult = await _stockService.GetPosStockLotOptionsAsync(productId, productUnitId);
            if (!optionsResult.Success || optionsResult.Data == null || optionsResult.Data.Count <= 1)
                return null;

            var remainingQuantity = quantity;
            var selectedLots = new List<PosStockLotOptionDto>();
            var selectedLotIds = new HashSet<int>();

            while (remainingQuantity > 0)
            {
                var availableOptions = optionsResult.Data
                    .Where(option => !selectedLotIds.Contains(option.StockLotId))
                    .ToList();
                if (availableOptions.Count == 0)
                    break;

                var productName = _invoiceLines.FirstOrDefault(line => line.ProductId == productId)?.ProductName
                    ?? $"Product #{productId}";
                var picker = new StockLotSelectionWindow(productName, availableOptions)
                {
                    Owner = this
                };

                if (picker.ShowDialog() != true || picker.SelectedLot == null)
                    return null;

                selectedLots.Add(picker.SelectedLot);
                selectedLotIds.Add(picker.SelectedLot.StockLotId);
                remainingQuantity -= Math.Min(remainingQuantity, picker.SelectedLot.AvailableQuantity);
            }

            return selectedLots;
        }

        private async Task<IReadOnlyList<PosStockLotOptionDto>?> GetPreviouslySelectedLotsAsync(
            int productId,
            int productUnitId,
            IReadOnlyList<InvoiceLineWriteDto> matchingLines)
        {
            var selectedLotIds = matchingLines
                .Select(line => line.PreferredStockLotId)
                .Where(id => id.HasValue && id.Value > 0)
                .Select(id => id!.Value)
                .Distinct()
                .ToHashSet();

            if (selectedLotIds.Count == 0)
                return null;

            var optionsResult = await _stockService.GetPosStockLotOptionsAsync(productId, productUnitId);
            if (!optionsResult.Success || optionsResult.Data == null)
                return null;

            var selectedLots = optionsResult.Data
                .Where(option => selectedLotIds.Contains(option.StockLotId))
                .ToList();

            // If a previously selected lot disappeared, reopen the picker so
            // the cashier can choose a valid replacement.
            return selectedLots.Count == selectedLotIds.Count ? selectedLots : null;
        }

        private void RemoveUnavailableBarcodeLine(InvoiceLineWriteDto line)
        {
            _invoiceLines.Remove(line);
            RecalculateTotals();
            ShowPaymentValidationMessage(
                $"The item {line.ProductName} is currently unavailable in stock and was removed from the invoice.",
                UiText.T("تنبيه", "Notice"));
            FocusBarcodeGridCellDeferred();
        }

        // Lots keep six decimals, so a third of a pack is 0.333333; allow for that when comparing.
        private const decimal StockQuantityTolerance = 0.0005m;

        // The cashier's quantity shortcut in real units: 0.2 with three parts per unit is two thirds.
        private static decimal ToRealUnitQuantity(decimal typedQuantity, bool allowsPieces, decimal partsPerUnit)
            => allowsPieces && typedQuantity != decimal.Truncate(typedQuantity) &&
               ProductUnitService.TrySplitPartialQuantity(typedQuantity, partsPerUnit, out var wholeUnits, out var pieces)
                ? wholeUnits + pieces / partsPerUnit
                : typedQuantity;

        // "1 علبة و2 شريط" for a unit sold in pieces, otherwise the plain number.
        private static string FormatLineStock(InvoiceLineWriteDto line, decimal quantityInUnit)
            => ProductUnitService.FormatStockQuantity(
                quantityInUnit,
                // A plain number when the activity does not offer partial sale.
                RaccoonWarehouse.Domain.Settings.BusinessProfile.OffersPartialSale && line.ProductUnit?.AllowFractionalSale == true
                    ? line.ProductUnit.FractionalPartsPerUnit : 0m,
                line.UnitNameSnapshot ?? line.UnitName,
                line.ProductUnit?.FractionalPartName);

        // "المتبقي بعد البيع": the product's stock in all lots less what this invoice takes from it.
        private void RefreshRemainingAfterSale()
        {
            var isSale = _currentInvoice.InvoiceType == InvoiceType.Sale;
            foreach (var line in _invoiceLines)
            {
                if (line.ProductId <= 0 || line.ProductUnitId <= 0)
                    continue;

                var stock = isSale ? ProductSearchWindow.GetCachedStockQuantity(line.ProductId, line.ProductUnitId) : null;
                if (!stock.HasValue)
                {
                    line.RemainingAfterSaleDisplay = FormatLineStock(line, Math.Max(0m, line.AvailableQuantitySnapshot));
                    continue;
                }

                var factor = line.QuantityPerUnitSnapshot > 0m ? line.QuantityPerUnitSnapshot : 1m;
                var takenBaseQuantity = _invoiceLines
                    .Where(other => other.ProductId == line.ProductId && other.Quantity > 0m)
                    .Sum(other => other.BaseQuantity != 0m
                        ? other.BaseQuantity
                        : other.Quantity * (other.QuantityPerUnitSnapshot > 0m ? other.QuantityPerUnitSnapshot : 1m));
                line.RemainingAfterSaleDisplay = FormatLineStock(
                    line, Math.Max(0m, stock.Value - takenBaseQuantity / factor));
            }
        }

        private async Task<decimal> GetAvailableQuantityForProductUnitAsync(int productId, int productUnitId)
        {
            if (productId <= 0 || productUnitId <= 0)
                return 0m;

            var result = await _stockService.GetAvailableQuantityInUnitAsync(productId, productUnitId);
            return result.Success ? result.Data : 0m;
        }

        private InvoiceLineWriteDto? ReplaceInvoiceLinesFromAllocations(
            IEnumerable<InvoiceLineWriteDto> matchingLines,
            InvoiceLineWriteDto templateLine,
            int insertIndex,
            IEnumerable<StockLotAllocationDto> allocations,
            bool useSelectedLotSalePrice = false)
        {
            foreach (var line in matchingLines)
                _invoiceLines.Remove(line);

            InvoiceLineWriteDto? targetLine = null;
            foreach (var allocation in allocations)
            {
                var hasStockLookup = _stockLookup.TryGetValue((allocation.ProductId, allocation.ProductUnitId), out var stockSnapshot);
                var splitLine = new InvoiceLineWriteDto
                {
                    SelectedProduct = templateLine.SelectedProduct,
                    ProductId = templateLine.ProductId,
                    ProductName = templateLine.ProductName,
                    ProductUnitId = templateLine.ProductUnitId,
                    PreferredStockLotId = allocation.StockLotId,
                    Quantity = allocation.Quantity,
                    QuantityPerUnitSnapshot = allocation.QuantityPerUnitSnapshot,
                    BaseQuantity = allocation.BaseQuantity,
                    PartialSaleResolved = templateLine.PartialSaleResolved,
                    ProductUnit = templateLine.ProductUnit,
                    // Preserve the transaction price while FEFO selects the
                    // stock lot and cost.
                    UnitPrice = !templateLine.PartialSaleResolved &&
                        useSelectedLotSalePrice && allocation.SalePrice > 0m
                        ? allocation.SalePrice
                        : templateLine.UnitPrice,
                    UnitCost = allocation.PurchasePrice,
                        PurchaseAcquisitionCost = allocation.HasAllocatedPurchaseCost
                            ? Math.Round(allocation.Quantity * allocation.PurchasePrice, 6) : null,
                    TaxExempt = templateLine.TaxExempt,
                    TaxRate = templateLine.TaxRate,
                    ExpiryDate = allocation.ExpiryDate ?? templateLine.ExpiryDate,
                    OriginalInvoiceId = templateLine.OriginalInvoiceId,
                    CreatedDate = templateLine.CreatedDate,
                    UpdatedDate = DateTime.Now,
                    AvailableQuantitySnapshot = hasStockLookup
                        ? Math.Max(stockSnapshot!.Quantity, 0m)
                        : templateLine.AvailableQuantitySnapshot,
                    UnitNameSnapshot = hasStockLookup
                        ? stockSnapshot!.ProductUnit?.Unit?.Name ?? templateLine.UnitNameSnapshot
                        : templateLine.UnitNameSnapshot
                };

                RecalculateLineFromCurrentValues(splitLine);
                _invoiceLines.Insert(insertIndex++, splitLine);
                targetLine ??= splitLine;
            }

            RecalculateTotals();
            return targetLine;
        }
        private void InvoiceGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {

        }

        private async void FinishSaleBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsurePosPermission("Sales.PointOfSale.RetailSales")) return;
            await OpenSalePaymentWindowAsync();
        }
        private static TransactionType MapStockTransactionType(InvoiceType invoiceType)
        {
            return invoiceType switch
            {
                InvoiceType.Purchase => TransactionType.Purchase,
                InvoiceType.Return => TransactionType.Return,
                InvoiceType.PurchaseReturn => TransactionType.Return,
                _ => TransactionType.Sale
            };
        }

        private static TransactionType MapStockTransactionType(InvoiceType invoiceType, decimal quantity)
        {
            if (invoiceType == InvoiceType.Return)
                return quantity < 0 ? TransactionType.Return : TransactionType.Sale;

            if (invoiceType == InvoiceType.Exchange)
                return quantity < 0 ? TransactionType.Return : TransactionType.Sale;

            return MapStockTransactionType(invoiceType);
        }

        private IEnumerable<StockMovementPostDto> BuildPosStockMovements(IEnumerable<InvoiceLineWriteDto> lines, int invoiceId, CashierSessionReadDto session)
        {
            return lines
                .Where(line => line.ProductId > 0 && line.ProductUnitId > 0 && line.Quantity != 0)
                .Select(line =>
                {
                    var quantityPerUnit = line.QuantityPerUnitSnapshot > 0 ? line.QuantityPerUnitSnapshot : 1m;
                    var baseQuantity = line.BaseQuantity != 0 ? line.BaseQuantity : line.Quantity * quantityPerUnit;
                    var fractionalWriteUnit = line.ProductUnit;
                    var fractionalReadUnit = line.SelectedProduct?.ProductUnits?
                        .FirstOrDefault(unit => unit.Id == line.ProductUnitId)
                        ?? Products.FirstOrDefault(product => product.Id == line.ProductId)?.ProductUnits?
                            .FirstOrDefault(unit => unit.Id == line.ProductUnitId);
                    var allowsFractionalSale = fractionalWriteUnit?.AllowFractionalSale
                        ?? fractionalReadUnit?.AllowFractionalSale
                        ?? false;
                    var fractionalPartsPerUnit = fractionalWriteUnit?.FractionalPartsPerUnit
                        ?? fractionalReadUnit?.FractionalPartsPerUnit
                        ?? 0m;
                    var usesNormalizedRetailQuantity = _currentInvoice.InvoiceType == InvoiceType.Sale &&
                        line.Quantity > 0m && line.PartialSaleResolved;
                    // A returned line keeps the stored W.PPP form of the sale it comes from.
                    var isReturnedRetailLine = line.Quantity < 0m &&
                        _currentInvoice.InvoiceType is InvoiceType.Return or InvoiceType.Exchange;

                    // The final stock movement must not depend on the temporary
                    // PartialSaleResolved UI flag. If the saved unit allows
                    // fractional sale, convert the decimal shorthand here as
                    // the authoritative last step before posting stock.
                    if (allowsFractionalSale &&
                        fractionalPartsPerUnit >= 2m &&
                        fractionalPartsPerUnit == decimal.Truncate(fractionalPartsPerUnit) &&
                        line.Quantity != decimal.Truncate(line.Quantity) &&
                        (usesNormalizedRetailQuantity || isReturnedRetailLine
                            ? ProductUnitService.TryConvertNormalizedRetailQuantityToBaseQuantity(
                                Math.Abs(line.Quantity), fractionalPartsPerUnit, quantityPerUnit, out var convertedBaseQuantity)
                            : ProductUnitService.TryConvertPartialQuantityToBaseQuantity(
                                Math.Abs(line.Quantity), fractionalPartsPerUnit, quantityPerUnit, out convertedBaseQuantity)))
                    {
                        baseQuantity = line.Quantity < 0m
                            ? -convertedBaseQuantity
                            : convertedBaseQuantity;
                    }

                    PosPerformanceLogger.WriteQuantityTrace("pos.build_movement", line.ProductId, line.ProductUnitId,
                        line.Quantity, baseQuantity, quantityPerUnit,
                        $"invoice_number={_currentInvoice.InvoiceNumber}\tinvoice_id={invoiceId}\tline_base_quantity={line.BaseQuantity}\tpartial_resolved={line.PartialSaleResolved}\tallows_fractional_sale={allowsFractionalSale}\tparts_per_unit={fractionalPartsPerUnit}");

                    return new StockMovementPostDto
                    {
                        ProductId = line.ProductId,
                        StockLotId = line.PreferredStockLotId,
                        ProductUnitId = line.ProductUnitId,
                        UsesNormalizedRetailQuantity = usesNormalizedRetailQuantity,
                        Quantity = _currentInvoice.InvoiceType == InvoiceType.PurchaseReturn
                            ? line.Quantity
                            : -line.Quantity,
                        QuantityPerUnitSnapshot = quantityPerUnit,
                        BaseQuantity = _currentInvoice.InvoiceType == InvoiceType.PurchaseReturn
                            ? baseQuantity
                            : -baseQuantity,
                        UnitPrice = line.UnitPrice,
                        PurchasePrice = line.UnitCost,
                        PurchaseAcquisitionCost = line.PurchaseAcquisitionCost.HasValue && line.Quantity < 0
                            ? Math.Round(Math.Abs(line.Quantity) * line.UnitCost, 6) : null,
                        SalePrice = line.UnitPrice,
                        ExpiryDate = line.ExpiryDate,
                        // A sale return goes back to the lots its original sale took from.
                        ReturnOfInvoiceId = line.Quantity < 0m && _currentInvoice.InvoiceType == InvoiceType.Return &&
                                            _returnOriginalInvoice is { Id: > 0 }
                            ? _returnOriginalInvoice.Id
                            : null,
                        ReturnOfInvoiceNumber = _currentInvoice.OriginalInvoiceId,
                        RetailPartsPerUnit = line.Quantity < 0m ? line.RetailPartsPerUnitSnapshot : null,
                        RetailPiecePrice = line.Quantity < 0m ? line.RetailPiecePriceSnapshot : null,
                        TransactionType = MapStockTransactionType(_currentInvoice.InvoiceType, line.Quantity),
                        InvoiceId = invoiceId,
                        CustomerId = _currentInvoice.CustomerId,
                        CasherId = session.CashierId,
                        CashierSessionId = session.Id,
                        TransactionDate = DateTime.Now,
                        Notes = $"POS {_currentInvoice.InvoiceType} #{_currentInvoice.InvoiceNumber}"
                    };
                });
        }
        // ===================== CHECKOUT VALIDATION AND FEFO =====================
        private async Task<bool> ValidateStockAvailabilityAsync()
        {
            var sellableLines = _invoiceLines.Where(l => l.Quantity > 0).ToList();
            var availabilityResult = await _stockService.GetAvailableQuantitiesInUnitsAsync(
                sellableLines.Select(line => new StockAllocationRequestDto
                {
                    ProductId = line.ProductId,
                    ProductUnitId = line.ProductUnitId,
                    Quantity = line.Quantity,
                    PreferredStockLotId = line.PreferredStockLotId
                }));
            var availabilityByKey = (availabilityResult.Data ?? new List<StockAvailabilityDto>())
                .ToDictionary(x => (x.ProductId, x.ProductUnitId), x => x.AvailableQuantity);
            foreach (var line in sellableLines)
            {
                var availableQuantity = availabilityByKey.TryGetValue(
                    (line.ProductId, line.ProductUnitId), out var available)
                    ? available
                    : 0m;
                if (availableQuantity <= 0)
                {
                    ShowPaymentValidationMessage(
                        UiText.T(
                            $"الصنف {line.ProductName} غير موجود في المخزون. لن يتم حفظ الفاتورة.",
                            $"The item {line.ProductName} was not found in stock. The invoice will not be saved."),
                        UiText.T("تنبيه", "Notice"));
                    return false;
                }

                // FEFO validates mixed quantities in base units before checkout.
                if (line.PartialSaleResolved || availableQuantity >= line.Quantity)
                {
                    RecalculateLineFromCurrentValues(line);
                    continue;
                }

                if (availableQuantity > 0)
                {
                    line.Quantity = availableQuantity;
                    RecalculateLineFromCurrentValues(line);
                    ShowPaymentValidationMessage(
                        UiText.T(
                            $"الكمية المطلوبة للصنف {line.ProductName} غير متوفرة. تم تعديل الكمية إلى الحد الأقصى المتاح: {availableQuantity:0.000}",
                            $"The requested quantity for {line.ProductName} is not available. The quantity was adjusted to the maximum available: {availableQuantity:0.000}"),
                        UiText.T("تنبيه", "Notice"));
                }
                else
                {
                    _invoiceLines.Remove(line);
                    ShowPaymentValidationMessage(
                        UiText.T(
                            $"الصنف {line.ProductName} غير متوفر حالياً في المخزون، وتمت إزالته من الفاتورة.",
                            $"The item {line.ProductName} is currently unavailable in stock and was removed from the invoice."),
                        UiText.T("تنبيه", "Notice"));
                }

                RecalculateTotals();
                return false;
            }

            return true;
        }

        private async Task<List<InvoiceLineWriteDto>?> ExpandInvoiceLinesByFefoAsync(IEnumerable<InvoiceLineWriteDto> sourceLines)
        {
            var expandedLines = new List<InvoiceLineWriteDto>();
            var positiveLines = sourceLines.Where(line => line.Quantity > 0).ToList();
            var allocationResult = await _stockService.AllocateOutgoingAsync(
                positiveLines.Select((line, index) => new StockAllocationRequestDto
                {
                    RequestIndex = index,
                    PreferredStockLotId = line.PreferredStockLotId,
                    ProductId = line.ProductId,
                    ProductUnitId = line.ProductUnitId,
                    UsesNormalizedRetailQuantity = _currentInvoice.InvoiceType == InvoiceType.Sale && line.PartialSaleResolved,
                    Quantity = line.Quantity
                }));

            if (!allocationResult.Success || allocationResult.Data == null)
            {
                ShowPaymentValidationMessage(
                    allocationResult.Message ?? UiText.T("تعذر تخصيص المخزون.", "Could not allocate stock."),
                    UiText.T("تنبيه", "Notice"));
                return null;
            }
            var allocationsByRequest = allocationResult.Data
                .GroupBy(allocation => allocation.RequestIndex)
                .ToDictionary(group => group.Key, group => group.ToList());

            if (!TryPrepareAllocatedInvoiceDiscounts(positiveLines, allocationsByRequest, out var allocatedInvoiceDiscounts))
                return null;

            foreach (var returnLine in sourceLines.Where(line => line.Quantity < 0))
            {
                var signedLine = CloneLineSnapshot(returnLine, returnLine.Quantity, returnLine.OriginalInvoiceId);
                RecalculateLineFromCurrentValues(signedLine);
                expandedLines.Add(signedLine);
            }

            for (var index = 0; index < positiveLines.Count; index++)
            {
                var sourceLine = positiveLines[index];

                // A fractional-sale line is already normalized (for example,
                // 0.005 becomes 2.001) and carries the equivalent price that
                // preserves its real mixed total. Keep it as one invoice line;
                // StockService performs the authoritative lot allocation and
                // can split stock consumption without changing invoice totals.
                if (sourceLine.PartialSaleResolved)
                {
                    expandedLines.Add(sourceLine);
                    continue;
                }

                if (!allocationsByRequest.TryGetValue(index, out var lineAllocations) || lineAllocations.Count == 0)
                {
                    ShowPaymentValidationMessage(
                        UiText.T($"تعذر تخصيص المخزون للصنف {sourceLine.ProductName}.", $"Could not allocate stock for item {sourceLine.ProductName}."),
                        UiText.T("تنبيه", "Notice"));
                    return null;
                }

                // A whole-unit sale can hit an opened pack (a lot holding e.g. 0.667). Splitting
                // would create lines like 0.667, which fractional-sale notation misreads as 667
                // pieces. Keep one line; StockService spreads the deduction across lots itself.
                if (sourceLine.Quantity == decimal.Truncate(sourceLine.Quantity) &&
                    lineAllocations.Any(allocation => allocation.Quantity != decimal.Truncate(allocation.Quantity)))
                {
                    expandedLines.Add(sourceLine);
                    continue;
                }

                var allocationIndex = 0;
                foreach (var allocation in lineAllocations)
                {
                    var splitLine = new InvoiceLineWriteDto
                    {
                        SelectedProduct = sourceLine.SelectedProduct,
                        ProductId = sourceLine.ProductId,
                        ProductName = sourceLine.ProductName,
                        ProductUnitId = sourceLine.ProductUnitId,
                         PreferredStockLotId = allocation.StockLotId,
                        ProductUnit = sourceLine.ProductUnit,
                        UnitNameSnapshot = sourceLine.UnitNameSnapshot ?? sourceLine.ProductUnit?.Unit?.Name,
                        Quantity = allocation.Quantity,
                        QuantityPerUnitSnapshot = allocation.QuantityPerUnitSnapshot,
                        BaseQuantity = allocation.BaseQuantity,
                        PartialSaleResolved = sourceLine.PartialSaleResolved,
                        // Preserve the price already shown in the POS invoice.
                        // FEFO must select stock lots, not rewrite the sale price.
                        UnitPrice = sourceLine.UnitPrice,
                        LineDiscountAmount = allocatedInvoiceDiscounts.TryGetValue(index, out var distributedAmounts)
                            ? distributedAmounts[allocationIndex]
                            : sourceLine.Quantity == 0m
                                ? 0m
                                : Math.Round(sourceLine.LineDiscountAmount * allocation.Quantity / sourceLine.Quantity, 3, MidpointRounding.AwayFromZero),
                        UnitCost = allocation.PurchasePrice,
                        PurchaseAcquisitionCost = allocation.HasAllocatedPurchaseCost
                            ? Math.Round(allocation.Quantity * allocation.PurchasePrice, 6) : null,
                        TaxExempt = sourceLine.TaxExempt,
                        TaxRate = sourceLine.TaxRate,
                        ExpiryDate = allocation.ExpiryDate ?? sourceLine.ExpiryDate,
                        OriginalInvoiceId = sourceLine.OriginalInvoiceId,
                        CreatedDate = sourceLine.CreatedDate,
                        UpdatedDate = DateTime.Now
                    };

                    RecalculateLineFromCurrentValues(splitLine);
                    expandedLines.Add(splitLine);
                    allocationIndex++;
                }
            }

            return expandedLines;
        }


        #endregion

        private bool CanSaveInvoice()
        {
            if (_currentInvoice.InvoiceType is InvoiceType.Return or InvoiceType.PurchaseReturn)
            {
                if (!_invoiceLines.OfType<ReturnInvoiceLine>().Any(line => line.ReturnedQuantity > 0))
                {
                    ShowPaymentValidationMessage(UiText.T("يرجى إدخال كمية مرتجعة واحدة على الأقل.", "Enter at least one returned quantity."), UiText.T("تنبيه", "Notice"));
                    return false;
                }

                return true;
            }

            foreach (var emptyLine in _invoiceLines.Where(IsEmptyBarcodeLine).ToList())
                _invoiceLines.Remove(emptyLine);

            if (_invoiceLines.Count == 0)
            {
                ShowPaymentValidationMessage(UiText.T("لا يوجد أصناف في الفاتورة.", "There are no items in the invoice."), UiText.T("تنبيه", "Notice"));
                return false;
            }
            
            if (_invoiceLines.Any(l => l.ProductId <= 0 || l.ProductUnitId <= 0 || l.Quantity == 0))
            {
                ShowPaymentValidationMessage(UiText.T("يوجد صنف ببيانات غير مكتملة أو كمية غير صالحة.", "There is an item with incomplete data or an invalid quantity."), UiText.T("تنبيه", "Notice"));
                return false;
            }

            if (!ValidateInvoiceDiscountPolicies())
                return false;

            if (!ValidateInvoiceSalePolicies())
                return false;

            /* if (CustomerComboBox.SelectedItem == null)
             {
                 MessageBox.Show("يرجى اختيار العميل", "تنبيه");
                 return false;
             }*/

            return true;
        }

        private PosRowColorDecision GetProductSaleDecision(ProductReadDto product, decimal discountPercent = 0m)
            => _rowColorRuleService.Classify(
                product.CurrentExpiryDate,
                product.CurrentStockQuantity,
                discountPercent,
                product.SubCategoryId,
                product.SubCategory?.Name,
                scope: "POS",
                productId: product.Id);

        private PosRowColorDecision GetLineSaleDecision(InvoiceLineWriteDto line, decimal? discountPercent = null)
            => _rowColorRuleService.Classify(
                line.ExpiryDate == default ? null : line.ExpiryDate,
                line.AvailableQuantitySnapshot,
                discountPercent ?? line.LineDiscountPercent,
                line.SelectedProduct?.SubCategoryId,
                line.SelectedProduct?.SubCategory?.Name,
                scope: "POS",
                productId: line.ProductId);

        private bool ValidateProductSalePolicy(ProductReadDto product)
        {
            var decision = GetProductSaleDecision(product);
            if (decision.BlocksSale)
            {
                MessageBox.Show(
                    UiText.T("لا يمكن بيع هذا الصنف حسب قيود نقطة البيع.", "This product cannot be sold because of the active POS rule."),
                    UiText.T("البيع محظور", "Sale blocked"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return false;
            }

            if (!decision.RequiresConfirmation)
                return true;

            var result = MessageBox.Show(
                UiText.T($"الصنف يطابق القاعدة: {decision.RuleName}. هل تريد المتابعة؟",
                    $"This product matches the rule '{decision.RuleName}'. Continue?"),
                UiText.T("تأكيد البيع", "Confirm sale"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            return result == MessageBoxResult.Yes;
        }

        private bool ValidateInvoiceSalePolicies()
        {
            foreach (var line in _invoiceLines.Where(line => line.ProductId > 0 && line.Quantity > 0))
            {
                var decision = GetLineSaleDecision(line);
                if (!decision.BlocksSale)
                    continue;

                MessageBox.Show(
                    UiText.T("لا يمكن بيع أحد الأصناف بسبب قيد نقطة البيع.", "One or more invoice items are blocked by a POS rule."),
                    UiText.T("البيع محظور", "Sale blocked"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return false;
            }

            return true;
        }

        private bool IsLineDiscountBlocked(InvoiceLineWriteDto line, decimal discountPercent)
        {
            var decision = GetLineSaleDecision(line, discountPercent);
            if (!decision.BlocksDiscount)
                return false;

            if (decision.DiscountLimitPercent.HasValue)
            {
                MessageBox.Show(
                    UiText.T(
                        $"\u0644\u0627 \u064a\u0645\u0643\u0646 \u0623\u0646 \u064a\u062a\u062c\u0627\u0648\u0632 \u062e\u0635\u0645 \u0627\u0644\u0635\u0646\u0641 {line.ProductName} \u0646\u0633\u0628\u0629 {decision.DiscountLimitPercent.Value:0.###}% \u062d\u0633\u0628 \u0627\u0644\u0642\u0627\u0639\u062f\u0629 {decision.RuleName}.",
                        $"Discount for {line.ProductName} cannot exceed {decision.DiscountLimitPercent.Value:0.###}% (rule: {decision.RuleName})."),
                    UiText.T("\u0627\u0644\u062e\u0635\u0645 \u0645\u062d\u062f\u0648\u062f", "Discount limit reached"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return true;
            }

            MessageBox.Show(
                UiText.T("لا يسمح بتطبيق خصم على هذا الصنف حسب قاعدة نقطة البيع.", "Discount is blocked for this item by a POS rule."),
                UiText.T("الخصم محظور", "Discount blocked"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return true;
        }

        private bool ValidateInvoiceDiscountPolicies()
        {
            if (!ValidateDistributedInvoiceDiscount())
                return false;

            var saleLines = _invoiceLines
                .Where(line => line.ProductId > 0 && line.Quantity > 0)
                .ToList();

            var rowsToValidate = _hasDistributedInvoiceDiscount
                ? _invoiceDiscountRows.Keys.Where(saleLines.Contains).ToList()
                : saleLines;

            if (!_hasDistributedInvoiceDiscount)
            {
                foreach (var line in rowsToValidate)
                {
                    if (line.LineDiscountPercent > 0m &&
                        IsLineDiscountBlocked(line, line.LineDiscountPercent))
                        return false;
                }
            }

            var grossSales = CalculateGrossSalesBeforeInvoiceDiscount();
            var invoiceDiscountAmount = Math.Abs(_currentInvoice.DiscountAmount ?? 0m);
            var invoiceDiscountPercent = grossSales <= 0m
                ? 0m
                : Math.Round(invoiceDiscountAmount / Math.Abs(grossSales) * 100m, 3, MidpointRounding.AwayFromZero);

            if (invoiceDiscountPercent <= 0m)
                return true;

            return true;
        }

        #region Return and exchange validation helpers
        private async Task<InvoiceWriteDto?> LoadOriginalInvoiceForReturnOrExchangeAsync(string? invoiceNumber)
        {
            if (string.IsNullOrWhiteSpace(invoiceNumber))
                return null;

            var result = await _invoiceService.GetAllWriteDtoWithFilteringAndIncludeAsync(
                invoice => invoice.InvoiceNumber == invoiceNumber,
                invoice => invoice.InvoiceLines,
                invoice => invoice.Payments);

            var invoice = result?.Data?.FirstOrDefault();
            if (invoice != null)
                return invoice;

            var stockDocumentService = _serviceProvider.GetService<IStockDocumentService>();
            var stockDocument = stockDocumentService == null
                ? null
                : (await stockDocumentService.GetDocumentWithItemsAsync(invoiceNumber)).FirstOrDefault();

            return stockDocument == null
                ? null
                : ConvertStockDocumentToReturnSource(stockDocument, invoiceNumber);
        }

        private async Task<bool> ConfigureReturnPaymentAllocationsAsync(PaymentType selectedPaymentType)
        {
            if (_currentInvoice.InvoiceType is not (InvoiceType.Return or InvoiceType.PurchaseReturn))
                return true;

            var returnTotal = Math.Round(Math.Abs(_currentInvoice.TotalAmount), 3);
            if (returnTotal <= 0m)
            {
                ShowPaymentValidationMessage(
                    UiText.T("يرجى إدخال كمية مرتجعة أكبر من صفر قبل اختيار طريقة الدفع.", "Enter a returned quantity greater than zero before selecting a payment method."),
                    UiText.T("لا يوجد مبلغ للإرجاع", "No refund amount"));
                return false;
            }

            if (selectedPaymentType == PaymentType.Credit)
            {
                ShowPaymentValidationMessage(
                    UiText.T("Credit payment is not allowed for returns.", "Credit payment is not allowed for returns."),
                    UiText.T("Invalid refund payment method", "Invalid refund payment method"));
                return false;
            }

            var selectedPayments = _currentInvoice.Payments?
                .Where(payment => payment.Amount > 0m)
                .ToList() ?? new List<InvoicePaymentWriteDto>();

            if (selectedPayments.Count > 1)
            {
                if (selectedPayments.Any(payment => payment.PaymentType == PaymentType.Credit) ||
                    Math.Round(selectedPayments.Sum(payment => payment.Amount), 3) != returnTotal)
                {
                    ShowPaymentValidationMessage(
                        UiText.T("Credit cannot be used in a refund split.", "Credit cannot be used in a refund split."),
                        UiText.T("Invalid refund payment method", "Invalid refund payment method"));
                    return false;
                }

                _currentInvoice.PaymentType = selectedPayments[0].PaymentType;
                return true;
            }

            // A return may use any non-credit payment method. Keep this
            // legacy dictionary only as a broad allow-list for the existing
            // payment window path; it no longer mirrors the original invoice.
            // A return may use any non-credit payment method. The original
            // method balance is intentionally not a cap; InvoiceService
            // still enforces the overall refundable invoice balance.
            var limits = Enum.GetValues<PaymentType>()
                .Where(type => type != PaymentType.Credit)
                .ToDictionary(type => type, _ => returnTotal);

            // Keep the selected payment method automatically when the return
            // is not split. A method may go negative by its own balance.
            if (limits.ContainsKey(selectedPaymentType))
            {
                _currentInvoice.PaymentType = selectedPaymentType;
                _currentInvoice.Payments = new List<InvoicePaymentWriteDto>
                {
                    new() { PaymentType = selectedPaymentType, Amount = returnTotal }
                };
                return true;
            }

            var paymentWindow = new ChangeInvoicePaymentWindow(
                _currentInvoice.PaymentType,
                _allCustomers ?? Enumerable.Empty<UserReadDto>(),
                _currentInvoice.CustomerId,
                returnTotal,
                null,
                limits)
            {
                Owner = this
            };

            if (paymentWindow.ShowDialog() != true || paymentWindow.SelectedPayments.Count == 0)
                return false;

            _currentInvoice.Payments = paymentWindow.SelectedPayments
                .Select(payment => new InvoicePaymentWriteDto
                {
                    PaymentType = payment.PaymentType,
                    Amount = payment.Amount
                })
                .ToList();
            _currentInvoice.PaymentType = paymentWindow.SelectedPayments[0].PaymentType;
            return true;
        }

        private static List<InvoicePaymentWriteDto> GetPositivePaymentAllocations(InvoiceWriteDto invoice)
        {
            var payments = invoice.Payments?.Where(payment => payment.Amount > 0m).ToList()
                ?? new List<InvoicePaymentWriteDto>();

            if (payments.Count == 0 && invoice.PaymentType.HasValue)
            {
                payments.Add(new InvoicePaymentWriteDto
                {
                    PaymentType = invoice.PaymentType.Value,
                    Amount = Math.Abs(invoice.TotalAmount)
                });
            }

            return payments;
        }

        private void AddReturnPaymentMethodAuditNote()
        {
            if (_currentInvoice.InvoiceType is not (InvoiceType.Return or InvoiceType.PurchaseReturn) ||
                _returnOriginalInvoice == null)
                return;

            var originalPayments = GetPositivePaymentAllocations(_returnOriginalInvoice);
            var refundPayments = GetPositivePaymentAllocations(_currentInvoice);
            var originalByMethod = originalPayments
                .GroupBy(payment => payment.PaymentType)
                .ToDictionary(group => group.Key, group => Math.Round(group.Sum(payment => payment.Amount), 3));
            var refundByMethod = refundPayments
                .GroupBy(payment => payment.PaymentType)
                .ToDictionary(group => group.Key, group => Math.Round(group.Sum(payment => payment.Amount), 3));
            var previousByMethod = _returnPreviousPaymentAmounts ?? new Dictionary<PaymentType, decimal>();
            var methodShortages = new List<(PaymentType Method, decimal Amount)>();
            foreach (var method in originalByMethod.Keys.Union(previousByMethod.Keys).Union(refundByMethod.Keys))
            {
                var remainingMethodAmount = originalByMethod.GetValueOrDefault(method) -
                                             previousByMethod.GetValueOrDefault(method);
                var shortage = Math.Round(refundByMethod.GetValueOrDefault(method) - remainingMethodAmount, 3);
                if (shortage > 0.0005m)
                    methodShortages.Add((method, shortage));
            }

            var decreases = new List<(PaymentType Method, decimal Amount)>();
            var increases = new List<(PaymentType Method, decimal Amount)>();
            foreach (var method in originalByMethod.Keys.Union(refundByMethod.Keys))
            {
                var originalAmount = originalByMethod.GetValueOrDefault(method);
                var refundAmount = refundByMethod.GetValueOrDefault(method);
                var difference = Math.Round(refundAmount - originalAmount, 3);

                if (difference < -0.0005m)
                    decreases.Add((method, Math.Abs(difference)));
                else if (difference > 0.0005m)
                    increases.Add((method, difference));
            }

            if (decreases.Count == 0 && increases.Count == 0 && methodShortages.Count == 0)
                return;

            const string marker = "Return refund payment allocation differs from original invoice.";
            if (_currentInvoice.Notes?.Contains(marker, StringComparison.OrdinalIgnoreCase) == true ||
                _currentInvoice.Notes?.Contains("Return refund payment method differs from original invoice.", StringComparison.OrdinalIgnoreCase) == true)
                return;

            var originalSummary = string.Join(", ", originalPayments.Select(payment =>
                $"{GetPaymentTypeDisplayName(payment.PaymentType)} {payment.Amount:0.000}"));
            var refundSummary = string.Join(", ", refundPayments.Select(payment =>
                $"{GetPaymentTypeDisplayName(payment.PaymentType)} {payment.Amount:0.000}"));
            var transfers = new List<string>();
            for (var decreaseIndex = 0; decreaseIndex < decreases.Count; decreaseIndex++)
            {
                for (var increaseIndex = 0; increaseIndex < increases.Count; increaseIndex++)
                {
                    if (decreases[decreaseIndex].Amount <= 0m || increases[increaseIndex].Amount <= 0m)
                        continue;

                    var movedAmount = Math.Min(decreases[decreaseIndex].Amount, increases[increaseIndex].Amount);
                    transfers.Add(
                        $"{movedAmount:0.000} moved from {GetPaymentTypeDisplayName(decreases[decreaseIndex].Method)} " +
                        $"to {GetPaymentTypeDisplayName(increases[increaseIndex].Method)}");
                    decreases[decreaseIndex] = (
                        decreases[decreaseIndex].Method,
                        decreases[decreaseIndex].Amount - movedAmount);
                    increases[increaseIndex] = (
                        increases[increaseIndex].Method,
                        increases[increaseIndex].Amount - movedAmount);
                }
            }

            var transferSummary = transfers.Count == 0
                ? "Payment allocations changed"
                : string.Join("; ", transfers);
            var shortageSummary = methodShortages.Count == 0
                ? string.Empty
                : " " + string.Join("; ", methodShortages.Select(shortage =>
                    $"{GetPaymentTypeDisplayName(shortage.Method)} exceeded its remaining refundable balance by {shortage.Amount:0.000}"));
            var note = UiText.T(
                $"{marker} {transferSummary} بسبب فاتورة إرجاع. Original payment(s): {originalSummary}; refund payment(s): {refundSummary}.",
                $"{marker} {transferSummary} because of a return invoice.{shortageSummary} Original payment(s): {originalSummary}; refund payment(s): {refundSummary}.");
            _currentInvoice.Notes = string.IsNullOrWhiteSpace(_currentInvoice.Notes)
                ? note
                : $"{_currentInvoice.Notes.Trim()} | {note}";
        }

        private bool IsNegativeLineAllowedByOriginalInvoice(
            InvoiceLineWriteDto line,
            InvoiceWriteDto originalInvoice,
            IEnumerable<InvoiceLineWriteDto> negativeLines,
            out string message)
        {
            message = string.Empty;

            var matchingOriginalLines = originalInvoice.InvoiceLines?
                .Where(originalLine =>
                    originalLine.ProductId == line.ProductId &&
                    originalLine.ProductUnitId == line.ProductUnitId)
                .ToList() ?? new List<InvoiceLineWriteDto>();

            if (!matchingOriginalLines.Any())
            {
                message = UiText.T(
                    $"لا يمكن إرجاع أو استبدال الصنف {line.ProductName} لأنه غير موجود في الفاتورة الأصلية.",
                    $"Item {line.ProductName} cannot be returned or exchanged because it does not exist in the original invoice.");
                return false;
            }

            var originalQuantity = matchingOriginalLines.Sum(originalLine => Math.Abs(originalLine.Quantity));
            var requestedQuantity = negativeLines
                .Where(invoiceLine =>
                    invoiceLine.ProductId == line.ProductId &&
                    invoiceLine.ProductUnitId == line.ProductUnitId)
                .Sum(invoiceLine => Math.Abs(invoiceLine.Quantity));

            if (requestedQuantity > originalQuantity)
            {
                message = UiText.T(
                    $"كمية الصنف {line.ProductName} أكبر من الكمية الموجودة في الفاتورة الأصلية. الكمية الأصلية: {originalQuantity:0.000}، الكمية المطلوبة: {requestedQuantity:0.000}.",
                    $"Item {line.ProductName} quantity exceeds the original invoice quantity. Original: {originalQuantity:0.000}, requested: {requestedQuantity:0.000}.");
                return false;
            }

            return true;
        }

        private async Task<bool> ValidateReturnOrExchangeAgainstOriginalInvoiceAsync()
        {
            if (_currentInvoice.InvoiceType is not (InvoiceType.Return or InvoiceType.PurchaseReturn or InvoiceType.Exchange))
                return true;

            var configuredReturnLines = _invoiceLines.OfType<ReturnInvoiceLine>().ToList();
            foreach (var configuredLine in configuredReturnLines)
            {
                if (!TrySetReturnedQuantity(configuredLine, configuredLine.ReturnedQuantity, out _))
                {
                    ShowPaymentValidationMessage(
                        UiText.T($"الكمية المرتجعة للصنف {configuredLine.ProductName} أكبر من الكمية المتاحة للإرجاع.", $"The returned quantity for {configuredLine.ProductName} exceeds the remaining returnable quantity."),
                        UiText.T("تنبيه", "Notice"));
                    return false;
                }
            }

            var negativeLines = _invoiceLines.Where(line => line.Quantity < 0).ToList();
            if (!negativeLines.Any())
            {
                ShowPaymentValidationMessage(UiText.T("لا يوجد صنف مرجع أو مستبدل في الفاتورة.", "There is no returned or exchanged item in the invoice."), UiText.T("تنبيه", "Notice"));
                return false;
            }

            var originalInvoice = await LoadOriginalInvoiceForReturnOrExchangeAsync(_currentInvoice.OriginalInvoiceId);
            if (originalInvoice?.InvoiceLines == null || !originalInvoice.InvoiceLines.Any())
            {
                ShowPaymentValidationMessage(UiText.T("الفاتورة الأصلية غير موجودة أو لا تحتوي على أصناف.", "The original invoice was not found or has no items."), UiText.T("تنبيه", "Notice"));
                return false;
            }

            if (originalInvoice.PaymentType == PaymentType.Credit && _currentInvoice.PaymentType == PaymentType.Credit)
            {
                if (_currentInvoice.PaymentType != PaymentType.Credit)
                {
                    ShowPaymentValidationMessage(
                        UiText.T(
                            "هذه الفاتورة الأصلية آجلة. يجب إنهاء المرتجع كفاتورة آجل ولا يمكن استخدام الدفع النقدي أو أي طريقة أخرى.",
                            "The original invoice is a credit invoice. This return must be completed as credit; cash or another payment method is not allowed."),
                        UiText.T("تنبيه", "Notice"));
                    return false;
                }

                _currentInvoice.CustomerId = originalInvoice.CustomerId;
                SelectInvoiceCustomer(originalInvoice.CustomerId);
            }

            foreach (var line in negativeLines)
            {
                if (!IsNegativeLineAllowedByOriginalInvoice(line, originalInvoice, negativeLines, out var message))
                {
                    ShowPaymentValidationMessage(message, UiText.T("تنبيه", "Notice"));
                    return false;
                }
            }

            return true;
        }

        // The only place a returned quantity is written, so the refund amount, the
        // price and the stock quantity of a return line always agree.
        private bool TrySetReturnedQuantity(ReturnInvoiceLine returnLine, decimal input, out string message)
        {
            message = string.Empty;
            var line = (InvoiceLineWriteDto)returnLine;
            var invalidMessage = UiText.T("كمية غير صالحة", "Invalid quantity");
            if (input < 0m)
            {
                message = invalidMessage;
                return false;
            }

            if (!returnLine.IsRetailLine)
            {
                if (input > returnLine.ReturnableQuantity)
                {
                    message = UiText.T(
                        $"الكمية المرتجعة يجب أن تكون بين صفر و{returnLine.ReturnableQuantity:0.000}.",
                        $"Returned quantity must be between zero and {returnLine.ReturnableQuantity:0.000}.");
                    return false;
                }

                returnLine.ReturnedQuantity = input;
                line.Quantity = -input;
                line.BaseQuantity = -input * (line.QuantityPerUnitSnapshot > 0 ? line.QuantityPerUnitSnapshot : 1m);
                RecalculateLineFromCurrentValues(line);
                return true;
            }

            // Same shortcut as a sale: the decimal digits count pieces (0.4 = four pieces).
            var wholeUnits = input;
            var pieces = 0m;
            if (input != decimal.Truncate(input) &&
                (HasMoreThanThreeDecimalPlaces(input) ||
                 !ProductUnitService.TrySplitPartialQuantity(
                     input, returnLine.RetailPartsPerUnit, out wholeUnits, out pieces)))
            {
                message = invalidMessage;
                return false;
            }

            var parts = returnLine.RetailPartsPerUnit;
            var requestedPieces = wholeUnits * parts + pieces;
            var returnablePieces = returnLine.ReturnablePackPieces + returnLine.ReturnableLoosePieces;
            if (requestedPieces > returnablePieces)
            {
                var returnableUnits = decimal.Truncate(returnablePieces / parts);
                var returnableRemainder = returnablePieces - returnableUnits * parts;
                var unitName = line.UnitNameSnapshot ?? UiText.T("وحدة", "unit");
                var partName = string.IsNullOrWhiteSpace(line.ProductUnit?.FractionalPartName)
                    ? UiText.T("جزء", "part")
                    : line.ProductUnit!.FractionalPartName;
                message = UiText.T(
                    $"المتاح للإرجاع من الصنف {line.ProductName}: {returnableUnits:0} {unitName} و{returnableRemainder:0} {partName}.",
                    $"Returnable for {line.ProductName}: {returnableUnits:0} {unitName} and {returnableRemainder:0} {partName}.");
                return false;
            }

            var normalizedQuantity = ProductUnitService.ComposeNormalizedRetailQuantity(wholeUnits, pieces);
            line.Quantity = -normalizedQuantity;

            // Pieces sold as pieces go back first; the rest comes out of the sold units.
            var loosePieces = Math.Min(pieces, returnLine.ReturnableLoosePieces);
            var packPieces = requestedPieces - loosePieces;
            if (packPieces > returnLine.ReturnablePackPieces)
            {
                loosePieces += packPieces - returnLine.ReturnablePackPieces;
                packPieces = returnLine.ReturnablePackPieces;
            }

            // The complete units asked for are taken from the sold units before the pieces are.
            var wholeFromPacks = Math.Min(wholeUnits * parts, packPieces);
            var wholeFromLoose = wholeUnits * parts - wholeFromPacks;
            var amount = packPieces * returnLine.RetailWholeUnitPrice / parts + loosePieces * returnLine.RetailPiecePrice;
            var cost = packPieces * returnLine.RetailWholeUnitCost / parts + loosePieces * returnLine.RetailPieceCost;
            var wholeAmount = wholeFromPacks * returnLine.RetailWholeUnitPrice / parts + wholeFromLoose * returnLine.RetailPiecePrice;
            var wholeCost = wholeFromPacks * returnLine.RetailWholeUnitCost / parts + wholeFromLoose * returnLine.RetailPieceCost;
            if (normalizedQuantity > 0m)
            {
                // Invoice and stock layers calculate Quantity * UnitPrice, so store the
                // equivalent price of the refunded amount.
                line.UnitPrice = amount / normalizedQuantity;
                line.UnitCost = cost / normalizedQuantity;
            }

            // The saved return line states its own piece settings: the price actually refunded per piece.
            var returnsPieces = pieces > 0m;
            line.RetailPartsPerUnitSnapshot = returnsPieces ? parts : null;
            line.RetailPiecePriceSnapshot = returnsPieces ? (amount - wholeAmount) / pieces : null;
            line.RetailPieceCostSnapshot = returnsPieces ? (cost - wholeCost) / pieces : null;
            returnLine.ReturnedQuantity = normalizedQuantity;
            RecalculateLineFromCurrentValues(line);
            return true;
        }

        // A return refunds what the customer really paid: the sale price less the line's discount.
        // An insurance return sets its own price right after this.
        private static void ApplyDiscountedReturnPrice(
            InvoiceWriteDto? originalInvoice, InvoiceLineWriteDto originalLine, InvoiceLineWriteDto snapshot)
        {
            var quantity = Math.Abs(originalLine.Quantity);
            if (quantity <= 0m || originalLine.UnitPrice <= 0m)
                return;

            var grossAmount = quantity * originalLine.UnitPrice;
            var netAmount = Math.Max(0m, grossAmount - Math.Abs(originalLine.LineDiscountAmount));

            // An older sale may keep its discount on the invoice only; each line then carries its share.
            var saleLines = originalInvoice?.InvoiceLines;
            var invoiceDiscount = Math.Abs(originalInvoice?.DiscountAmount ?? 0m);
            if (invoiceDiscount > 0m && saleLines != null && saleLines.All(line => line.Quantity > 0m))
            {
                var linesNetAmount = saleLines.Sum(line =>
                    Math.Max(0m, line.Quantity * line.UnitPrice - Math.Abs(line.LineDiscountAmount)));
                if (linesNetAmount > 0m && originalInvoice!.TotalAmount > 0m &&
                    originalInvoice.TotalAmount < linesNetAmount - 0.0005m)
                    netAmount = netAmount * originalInvoice.TotalAmount / linesNetAmount;
            }

            if (netAmount < grossAmount)
                snapshot.UnitPrice = Math.Round(netAmount / quantity, 6, MidpointRounding.AwayFromZero);
        }

        private static bool IsRetailPieceUnit(ProductUnitReadDto? unit)
            => unit != null && unit.AllowFractionalSale &&
               unit.FractionalPartsPerUnit >= 2m &&
               unit.FractionalPartsPerUnit == decimal.Truncate(unit.FractionalPartsPerUnit);

        // Reads a stored quantity (1, 2.001, 0.010000) as complete units plus pieces.
        private static bool TrySplitStoredRetailQuantity(
            decimal quantity, decimal partsPerUnit, out decimal wholeUnits, out decimal pieces)
        {
            pieces = 0m;
            wholeUnits = quantity;
            return quantity == decimal.Truncate(quantity) ||
                   ProductUnitService.TrySplitNormalizedRetailQuantity(quantity, partsPerUnit, out wholeUnits, out pieces);
        }

        private static void ConfigureRetailReturnLine(
            ReturnInvoiceLine returnLine,
            decimal partsPerUnit,
            decimal? piecePrice,
            decimal? pieceCost,
            decimal originalWholeUnits,
            decimal originalPieces,
            decimal returnablePackPieces,
            decimal returnableLoosePieces)
        {
            var line = (InvoiceLineWriteDto)returnLine;
            var originalQuantity = ProductUnitService.ComposeNormalizedRetailQuantity(originalWholeUnits, originalPieces);
            ProductUnitService.SplitRetailLineAmount(
                originalQuantity * line.UnitPrice, originalWholeUnits, originalPieces,
                partsPerUnit, piecePrice,
                out var wholeUnitPrice, out var returnPiecePrice);
            ProductUnitService.SplitRetailLineAmount(
                originalQuantity * line.UnitCost, originalWholeUnits, originalPieces,
                partsPerUnit, pieceCost,
                out var wholeUnitCost, out var returnPieceCost);

            returnLine.RetailPartsPerUnit = partsPerUnit;
            returnLine.RetailWholeUnitPrice = wholeUnitPrice;
            returnLine.RetailPiecePrice = returnPiecePrice;
            returnLine.RetailWholeUnitCost = wholeUnitCost;
            returnLine.RetailPieceCost = returnPieceCost;
            returnLine.ReturnablePackPieces = returnablePackPieces;
            returnLine.ReturnableLoosePieces = returnableLoosePieces;
        }

        private async Task<bool> AddProductToReturnInvoiceCoreAsync(
            ProductReadDto product,
            int? preferredUnitId,
            decimal quantity)
        {
            var resolvedProduct = await ResolveProductWithUnitsAsync(product);
            var productUnits = resolvedProduct.ProductUnits?.ToList() ?? new List<ProductUnitReadDto>();
            var selectedUnit = (preferredUnitId.HasValue
                    ? productUnits.FirstOrDefault(unit => unit.Id == preferredUnitId.Value)
                    : null)
                ?? ProductUnitSelector.GetDefaultSaleUnit(productUnits)
                ?? productUnits.FirstOrDefault();

            if (selectedUnit == null)
            {
                MessageBox.Show(
                    UiText.T(
                        "الصنف موجود في النظام لكن لا توجد له وحدات معرفة.",
                        "The item exists in the system, but no units are defined for it."),
                    UiText.T("تنبيه", "Notice"));
                return false;
            }

            var originalInvoice = await LoadOriginalInvoiceForReturnOrExchangeAsync(_currentInvoice.OriginalInvoiceId);
            var matchingOriginalLines = originalInvoice?.InvoiceLines?
                .Where(line => line.ProductId == resolvedProduct.Id && line.ProductUnitId == selectedUnit.Id)
                .ToList() ?? new List<InvoiceLineWriteDto>();

            if (matchingOriginalLines.Count == 0)
            {
                if (_currentInvoice.InvoiceType == InvoiceType.PurchaseReturn)
                {
                    MessageBox.Show(
                        UiText.T(
                            $"لا يمكن إرجاع الصنف {resolvedProduct.Name} لأنه غير موجود في الفاتورة الأصلية.",
                            $"Item {resolvedProduct.Name} cannot be returned because it is not in the original invoice."),
                        UiText.T("تنبيه", "Notice"));
                    return false;
                }

                // A product that is not in the original invoice becomes a new sale line, so the sale
                // rule applies: no pack parts when the activity does not offer partial sale.
                if (RefusePartialQuantityWhenNotOffered(quantity))
                    return false;

                var newSaleLine = _invoiceLines.FirstOrDefault(line =>
                    line is not ReturnInvoiceLine &&
                    line.ProductId == resolvedProduct.Id &&
                    line.ProductUnitId == selectedUnit.Id);

                if (newSaleLine == null)
                {
                    newSaleLine = new InvoiceLineWriteDto
                    {
                        ProductId = resolvedProduct.Id,
                        ProductName = resolvedProduct.Name,
                        ProductUnitId = selectedUnit.Id,
                        Quantity = quantity,
                        SelectedProduct = resolvedProduct
                    };

                    if (!await ApplyLinePricingFromProductAsync(newSaleLine, resolvedProduct, selectedUnit.Id))
                    {
                        MessageBox.Show(
                            UiText.T("لا توجد وحدات معرفة لهذا الصنف.", "There are no units defined for this item."),
                            UiText.T("تنبيه", "Notice"));
                        return false;
                    }

                    _invoiceLines.Add(newSaleLine);
                }
                else
                {
                    newSaleLine.Quantity += quantity;
                }

                var availableAfterAllocation = await SplitDraftLinesByFefoAsync(
                    resolvedProduct.Id,
                    selectedUnit.Id);

                foreach (var saleLine in _invoiceLines.Where(line =>
                             line is not ReturnInvoiceLine &&
                             line.ProductId == resolvedProduct.Id &&
                             line.ProductUnitId == selectedUnit.Id))
                {
                    saleLine.AvailableQuantitySnapshot = availableAfterAllocation
                        ?? await GetAvailableQuantityForProductUnitAsync(resolvedProduct.Id, selectedUnit.Id);
                    saleLine.UnitNameSnapshot = selectedUnit.Unit?.Name
                        ?? saleLine.UnitNameSnapshot
                        ?? saleLine.ProductUnit?.Unit?.Name;
                }

                RecalculateTotals();
                RefreshInvoiceGridAfterEdit();
                FocusBarcodeGridCellDeferred();
                return true;
            }

            var existingLine = _invoiceLines.OfType<ReturnInvoiceLine>()
                .FirstOrDefault(line => line.ProductId == resolvedProduct.Id && line.ProductUnitId == selectedUnit.Id);

            var originalQuantity = matchingOriginalLines.Sum(line => Math.Abs(line.Quantity));
            var previouslyReturned = existingLine == null
                ? (await LoadPreviouslyReturnedQuantitiesAsync(_currentInvoice.OriginalInvoiceId))
                    .GetValueOrDefault((resolvedProduct.Id, selectedUnit.Id))?.Sum() ?? 0m
                : 0m;
            var returnableQuantity = existingLine?.ReturnableQuantity
                ?? Math.Max(0m, originalQuantity - previouslyReturned);
            var currentRequestedQuantity = existingLine?.ReturnedQuantity ?? 0m;

            if (currentRequestedQuantity + quantity > returnableQuantity)
            {
                MessageBox.Show(
                    UiText.T(
                        $"الكمية المرتجعة للصنف {resolvedProduct.Name} أكبر من الكمية المتاحة للإرجاع.",
                        $"The requested return quantity for {resolvedProduct.Name} exceeds the remaining returnable quantity."),
                    UiText.T("تنبيه", "Notice"));
                return false;
            }

            if (existingLine != null)
            {
                if (!TrySetReturnedQuantity(existingLine, existingLine.ReturnedQuantity + quantity, out var returnMessage))
                {
                    MessageBox.Show(returnMessage, UiText.T("تنبيه", "Notice"));
                    return false;
                }
            }
            else
            {
                var sourceLine = matchingOriginalLines.First();
                var snapshot = CloneLineSnapshot(sourceLine, 0m, _currentInvoice.OriginalInvoiceId);
                ApplyDiscountedReturnPrice(originalInvoice, sourceLine, snapshot);
                ApplyInsuranceReturnPrice(originalInvoice, snapshot);
                snapshot.ProductName = resolvedProduct.Name;
                snapshot.SelectedProduct = resolvedProduct;
                snapshot.ProductUnitId = selectedUnit.Id;
                snapshot.ProductUnit = MapProductUnit(selectedUnit);
                snapshot.UnitName = selectedUnit.Unit?.Name;
                snapshot.UnitNameSnapshot = selectedUnit.Unit?.Name;

                var newReturnLine = ReturnInvoiceLine.FromSnapshot(
                    snapshot,
                    originalQuantity,
                    returnableQuantity);
                newReturnLine.ReturnedQuantity = quantity;
                _invoiceLines.Add(newReturnLine);
            }

            RecalculateTotals();
            RefreshInvoiceGridAfterEdit();
            FocusFirstReturnQuantityCell();
            return true;
        }

        #endregion

        private void ApplyOriginalCreditTerms(InvoiceWriteDto originalInvoice)
        {
            if (originalInvoice.PaymentType != PaymentType.Credit)
                return;

            _currentInvoice.PaymentType = PaymentType.Credit;
            _currentInvoice.CustomerId = originalInvoice.CustomerId;
            SelectInvoiceCustomer(originalInvoice.CustomerId);
        }

        #region Customer selection and filtering
        private void SelectInvoiceCustomer(int? customerId)
        {
            if (!customerId.HasValue || _allCustomers == null)
                return;

            var customer = _allCustomers.FirstOrDefault(x => x.Id == customerId.Value);
            if (customer != null)
                CustomerComboBox.SelectedItem = customer;
        }

        private void PrepareInvoiceForSave()
        {
            if (TryGetActiveCashierSession(out var session))
            {
                _currentInvoice.CasherId = session.CashierId;
                _currentInvoice.CashierSessionId = session.Id;
            }

            var customer = CustomerComboBox.SelectedItem as UserReadDto;
            if (customer != null)
                _currentInvoice.CustomerId = customer.Id;
            else if (string.IsNullOrWhiteSpace(CustomerComboBox.Text))
                _currentInvoice.CustomerId = null;
            _currentInvoice.IsPOS = true;
            _currentInvoice.FalconInvoiceNumber = string.IsNullOrWhiteSpace(FalconInvoiceNumberTextBox.Text)
                ? null
                : FalconInvoiceNumberTextBox.Text.Trim();
            _currentInvoice.Status = InvoiceStatus.Completed;
            _currentInvoice.ClosedAt = DateTime.Now;
            RecalculateTotals();
        }
        private void ResetPOS()
        {
            Interlocked.Increment(ref _posResetVersion);
            _pendingFefoEditedLine = null;
            _hasPendingFefoSplit = false;
            _isProcessingPendingFefoSplit = false;
            _returnPaymentLimits = null;
            _returnPreviousPaymentAmounts = null;

            ResetDistributedInvoiceDiscount();
            _invoiceLines.Clear();
            InvoiceGrid.SelectedItem = null;
            InvoiceGrid.SelectedCells.Clear();
            InvoiceGrid.CurrentCell = new DataGridCellInfo();
            InvoiceGrid.Items.Refresh();

            TotalTextBlock.Text = "0.000";
            _invoiceDiscountIsPercentage = false;
            _invoiceDiscountPercent = 0m;
            _isUpdatingInvoiceDiscountText = true;
            DiscountTextBox.Text = "0";
            _isUpdatingInvoiceDiscountText = false;
            DiscountSummaryText.Text = "0.000";
            NetTotalText.Text = "0.000";

            BarcodeTextBox.Clear();
            CustomerComboBox.SelectedIndex = -1;
            CustomerComboBox.SelectedItem = null;
            CustomerComboBox.Text = string.Empty;
            FalconInvoiceNumberTextBox.Clear();
            _lastSavedInvoice = null;

            // Drop all state from the held/previous invoice before creating the next one.
            // This is especially important after updating an existing held invoice: its Id
            // must not remain attached to the next invoice and cause another update.
            _currentInvoice = new InvoiceWriteDto
            {
                Id = 0,
                InvoiceNumber = GenerateInvoiceNumber(),
                FalconInvoiceNumber = string.Empty,
                InvoiceType = InvoiceType.Sale,
                Status = InvoiceStatus.Draft,
                IsPOS = true,
                InvoiceLines = _invoiceLines,
                Payments = new List<InvoicePaymentWriteDto>()
            };

            CreateNewInvoice();

            InvoiceGrid.Items.Refresh();
            FocusBarcodeGridCellDeferred();
        }

        #region Customer, return, and exchange workflows
        // ===================== CUSTOMER AND INVOICE ACTIONS =====================
        private async void SearchProductBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isOpeningProductSearch)
                return;

            _isOpeningProductSearch = true;
            try
            {
                // POS startup owns the shared catalog and lookup warm-up. Do not
                // open a partially initialized search window while that work is
                // still running; ProductSearchWindow will then reuse completed
                // caches and open without a second loading delay.
                if (!_posStartupReady.Task.IsCompletedSuccessfully)
                    await _posStartupReady.Task;

                var disabledKeys = _invoiceLines
                    .Select(l => $"{l.ProductId}:{l.ProductUnitId}")
                    .ToList();

                var searchWindow = new ProductSearchWindow(
                    _productService,
                    _stockService,
                    _userService,
                    async row =>
                    {
                        if (row == null || row.Quantity <= 0)
                            return false;

                        var selectedUnitId = row.SelectedUnit?.Id
                            ?? ProductUnitSelector.GetDefaultSaleUnit(row.Product.ProductUnits)?.Id
                            ?? 0;
                        var availableForSelectedUnit = selectedUnitId > 0 &&
                                                       row.StockQuantitiesByUnitId.TryGetValue(selectedUnitId, out var cachedQuantity)
                            ? cachedQuantity
                            : 0m;
                        // The whole stock of the product (all lots) against the request, both in real units.
                        var requestedUnit = row.SelectedUnit
                            ?? ProductUnitSelector.GetDefaultSaleUnit(row.Product.ProductUnits);
                        // No piece arithmetic and no "X علبة وY شريط" text when the activity does not offer partial sale.
                        var requestedAllowsPieces = RaccoonWarehouse.Domain.Settings.BusinessProfile.OffersPartialSale
                            && requestedUnit?.AllowFractionalSale == true;
                        var requestedParts = requestedUnit?.FractionalPartsPerUnit ?? 0m;
                        if (availableForSelectedUnit + StockQuantityTolerance <
                            ToRealUnitQuantity(row.Quantity, requestedAllowsPieces, requestedParts))
                        {
                            var availableText = ProductUnitService.FormatStockQuantity(
                                availableForSelectedUnit,
                                requestedAllowsPieces ? requestedParts : 0m,
                                requestedUnit?.Unit?.Name,
                                requestedUnit?.FractionalPartName);
                            MessageBox.Show(
                                availableForSelectedUnit <= 0m
                                    ? UiText.T("هذا الصنف غير متوفر حالياً في المخزون.", "This product is currently out of stock.")
                                    : UiText.T(
                                        $"الكمية المطلوبة غير متوفرة. المتوفر من الصنف {row.Product.Name}: {availableText}.",
                                        $"The requested quantity is not available. Available for {row.Product.Name}: {availableText}."),
                                UiText.T("الصنف غير متوفر", "Product unavailable"),
                                MessageBoxButton.OK,
                                MessageBoxImage.Information);
                            return false;
                        }

                        var knownUnitPurchasePrice = row.PurchasePricesByUnitId.TryGetValue(
                            selectedUnitId,
                            out var cachedPurchasePrice)
                            ? cachedPurchasePrice
                            : row.SelectedUnit?.PurchasePrice;
                        var added = await AddProductToInvoiceAsync(
                            row.Product,
                            true,
                            row.SelectedUnit?.Id,
                            row.Quantity,
                            unitPriceOverride: row.SalePrice,
                            knownUnitPurchasePrice: knownUnitPurchasePrice,
                            cachedAvailableQuantity: availableForSelectedUnit,
                            deferStockAllocation: true);
                        return added;
                    },
                    disabledKeys,
                    _rowColorRuleService,
                    ruleScope: "ProductSearch",
                    preloadedSupplierLookupItems: _allSuppliers,
                    preloadedColorRules: _startupColorRules,
                    loadingService: _loading)
                {
                    Owner = this
                };

                searchWindow.ShowDialog();
                FocusBarcodeGridCellDeferred();
            }
            catch (OperationCanceledException)
            {
                // POS startup failed or was interrupted; its startup handler
                // already reported the original error to the user.
            }
            catch (Exception ex)
            {
                MessageBox.Show($"تعذر فتح نافذة البحث: {ex.Message}", "خطأ");
                FocusBarcodeInput();
            }
            finally
            {
                _isOpeningProductSearch = false;
            }
        }

        private void CustomerComboBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (sender is not ComboBox combo)
                return;

            switch (e.Key)
            {
                case Key.Enter:
                    e.Handled = true;
                    var selectedCustomer = combo.SelectedItem as UserReadDto
                        ?? combo.Items.OfType<UserReadDto>().FirstOrDefault()
                        ?? _allCustomers?.FirstOrDefault(customer =>
                            string.Equals(customer.Name, combo.Text?.Trim(), StringComparison.CurrentCultureIgnoreCase));
                    if (selectedCustomer != null)
                    {
                        combo.SelectedItem = selectedCustomer;
                        _currentInvoice.CustomerId = selectedCustomer.Id;
                    }
                    FocusBarcodeInput();
                    break;

                case Key.Escape:
                    e.Handled = true;
                    combo.IsDropDownOpen = false;
                    FocusBarcodeInput();
                    break;

                case Key.Down:
                case Key.Up:
                    if (!combo.IsDropDownOpen)
                        combo.IsDropDownOpen = true;

                    var typedCustomerText = combo.Text ?? string.Empty;
                    var nextIndex = combo.SelectedIndex;
                    nextIndex = e.Key == Key.Down
                        ? Math.Min(nextIndex + 1, combo.Items.Count - 1)
                        : Math.Max(nextIndex - 1, 0);

                    if (combo.Items.Count > 0)
                    {
                        _isNavigatingCustomerChoices = true;
                        try { combo.SelectedIndex = nextIndex; }
                        finally { _isNavigatingCustomerChoices = false; }

                        combo.Text = typedCustomerText;
                        if (combo.Template.FindName("PART_EditableTextBox", combo) is TextBox editableTextBox)
                            editableTextBox.CaretIndex = editableTextBox.Text.Length;
                    }

                    e.Handled = true;
                    break;
            }
        }

        private void CustomerComboBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            // Do not show the complete customer list just because the field
            // received focus. The list is opened only after a search is typed.
            if (sender is ComboBox combo)
                combo.IsDropDownOpen = false;
        }

        private void CustomerComboBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            CustomerComboBox.SelectedItem = null;
            ScheduleCustomerSearch();
        }

        private void CustomerComboBox_KeyUp(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Up && e.Key != Key.Down && e.Key != Key.Enter &&
                e.Key != Key.Escape && e.Key != Key.Tab)
            {
                CustomerComboBox.SelectedItem = null;
                ScheduleCustomerSearch();
            }
        }

        private void ScheduleCustomerSearch()
        {
            _customerSearchText = CustomerComboBox.Text?.Trim() ?? string.Empty;
            _customerSearchDebounceTimer.Stop();
            _customerSearchDebounceTimer.Start();
        }

        private void CustomerSearchDebounceTimer_Tick(object? sender, EventArgs e)
        {
            _customerSearchDebounceTimer.Stop();
            FilterCustomerList(_customerSearchText);
        }

        private void FilterCustomerList(string? text)
        {
            var searchText = text ?? string.Empty;
            var filtered = string.IsNullOrWhiteSpace(searchText)
                ? new List<UserReadDto>()
                : _allCustomers?
                    .Where(customer => (customer.Name ?? string.Empty)
                        .Contains(searchText, StringComparison.CurrentCultureIgnoreCase))
                    .ToList() ?? new List<UserReadDto>();

            _isFilteringCustomers = true;
            try
            {
                CustomerComboBox.ItemsSource = filtered;
                CustomerComboBox.SelectedItem = null;
                CustomerComboBox.SelectedValue = null;
                CustomerComboBox.SelectedIndex = -1;
                CustomerComboBox.Text = searchText;
                CustomerComboBox.IsDropDownOpen = filtered.Count > 0;
                if (CustomerComboBox.Template.FindName("PART_EditableTextBox", CustomerComboBox) is TextBox textBox)
                {
                    textBox.SelectionLength = 0;
                    textBox.CaretIndex = textBox.Text.Length;
                }
            }
            finally
            {
                _isFilteringCustomers = false;
            }
        }

        private void CustomerComboBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isFilteringCustomers || _isNavigatingCustomerChoices)
                return;

            var textBox = e.OriginalSource as TextBox ?? Keyboard.FocusedElement as TextBox;
            if (textBox == null || !textBox.IsKeyboardFocusWithin)
                return;

            FilterCustomerList(textBox.Text);
        }

        private async void AddCustomerBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                int? createdCustomerId = null;
                var initialName = CustomerComboBox.Text?.Trim();

                WindowManager.ShowDialog<CreateUser>(WindowSizeType.MediumRectangle, window =>
                {
                    window.InitializeForCustomerQuickCreate(initialName, null);
                    window.Closed += (_, __) => createdCustomerId = window.CreatedUserId;
                });

                if (createdCustomerId.HasValue)
                {
                    await LoadCustomersAsync(createdCustomerId);
                    CustomerComboBox.IsDropDownOpen = false;
                }

                FocusBarcodeInputDeferred();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"{UiText.T("تعذر إضافة العميل", "Could not add the customer")}: {ex.Message}",
                    UiText.T("خطأ", "Error"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                FocusBarcodeInputDeferred();
            }
        }

        #endregion

        private async void ChangePaymentMethodBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsurePosPermission("Sales.PointOfSale.PaymentMethods")) return;
            var loadingShown = false;
            void HideLoadingForDialog()
            {
                if (loadingShown)
                {
                    _loading.Hide();
                    loadingShown = false;
                }
            }
            try
            {
                if (!TryGetActiveCashierSession(out var session))
                    return;

                var searchWindow = new SearchSalesInvoiceWindow(
                    _invoiceService,
                    _allCustomers ?? Enumerable.Empty<UserReadDto>(),
                    null,
                    true,
                    _productService,
                    _stockService,
                    _userService)
                {
                    Owner = this
                };

                if (searchWindow.ShowDialog() != true || searchWindow.Result == null)
                    return;

                var invoice = searchWindow.Result;
                if (invoice.Status is InvoiceStatus.Draft
                    or InvoiceStatus.OnHold
                    or InvoiceStatus.Cancelled
                    or InvoiceStatus.Unknown
                    or InvoiceStatus.InProcess)
                {
                    MessageBox.Show(UiText.T("لا يمكن تغيير طريقة دفع فاتورة غير مرحّلة.", "Only posted invoices can change payment method."), UiText.T("تنبيه", "Notice"));
                    return;
                }

                var paymentWindow = new ChangeInvoicePaymentWindow(
                    invoice.PaymentType,
                    _allCustomers ?? Enumerable.Empty<UserReadDto>(),
                    invoice.CustomerId,
                    Math.Abs(invoice.TotalAmount),
                    invoice.Payments)
                { Owner = this };
                if (paymentWindow.ShowDialog() != true || paymentWindow.SelectedPayments.Count == 0)
                    return;

                var oldPaymentType = invoice.PaymentType ?? PaymentType.Cash;
                var oldPayments = invoice.Payments?.Where(payment => payment.Amount > 0m).ToList()
                    ?? new List<InvoicePaymentReadDto>();
                if (oldPayments.Count == 0)
                    oldPayments.Add(new InvoicePaymentReadDto { PaymentType = oldPaymentType, Amount = Math.Abs(invoice.TotalAmount) });
                var newPayments = paymentWindow.SelectedPayments.ToList();
                var newPaymentType = newPayments[0].PaymentType;
                var oldInvoice = BuildPaymentChangeInvoice(invoice);
                var updatedInvoice = BuildPaymentChangeInvoice(invoice);
                updatedInvoice.PaymentType = newPaymentType;
                updatedInvoice.Payments = newPayments.Select(payment => new InvoicePaymentWriteDto
                {
                    PaymentType = payment.PaymentType,
                    Amount = payment.Amount
                }).ToList();

                if (newPayments.Any(payment => payment.PaymentType == PaymentType.Credit))
                {
                    updatedInvoice.CustomerId = paymentWindow.SelectedCustomerId;
                }

                var checkPayment = newPayments.FirstOrDefault(payment => payment.PaymentType == PaymentType.Check);
                if (checkPayment != null)
                {
                    var checkWindow = new CheckDetailsWindow(checkPayment.Amount) { Owner = this };
                    if (checkWindow.ShowDialog() != true)
                        return;
                    updatedInvoice.Checks = checkWindow.ResultChecks.ToList();
                }
                else
                {
                    updatedInvoice.Checks = new List<CheckWriteDto>();
                }

                if (MessageBox.Show(
                        UiText.T($"هل تريد تغيير طريقة دفع الفاتورة {invoice.InvoiceNumber}؟", $"Change payment method for invoice {invoice.InvoiceNumber}?"),
                        UiText.T("تأكيد", "Confirm"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return;

                _loading.Show();
                loadingShown = true;
                var updateResult = await _invoiceService.UpdateAsync(updatedInvoice);
                if (!updateResult.Success)
                {
                    HideLoadingForDialog();
                    MessageBox.Show(updateResult.Message ?? UiText.T("فشل تحديث الفاتورة.", "Invoice update failed."), UiText.T("خطأ", "Error"));
                    return;
                }

                // UpdateAsync normally reposts the invoice journal. Calling the
                // idempotent accounting method here closes the gap where the
                // invoice data was updated but the new payment-method journal
                // was not created. It returns the existing journal when one is
                // already present, so this does not duplicate postings.
                var repostResult = await _accountingService.PostInvoiceEntryAsync(updatedInvoice);
                if (!repostResult.Success)
                {
                    await _invoiceService.UpdateAsync(oldInvoice);
                    HideLoadingForDialog();
                    MessageBox.Show(
                        repostResult.Message ?? UiText.T("فشل إنشاء قيد طريقة الدفع الجديدة.", "Could not create the new payment-method journal."),
                        UiText.T("خطأ", "Error"));
                    return;
                }

                var sourceType = GetPaymentChangeSourceType(invoice.InvoiceType);
                if (oldPayments.Any(payment => payment.PaymentType != PaymentType.Credit))
                {
                    var voidResult = await _financialService.VoidBySourceAsync(sourceType, invoice.Id, $"Payment method changed from {oldPaymentType} to {newPaymentType}");
                    if (!voidResult.Success)
                    {
                        await _invoiceService.UpdateAsync(oldInvoice);
                        HideLoadingForDialog();
                        MessageBox.Show(voidResult.Message ?? UiText.T("فشل إلغاء الحركة المالية القديمة.", "Could not void the old financial transaction."), UiText.T("خطأ", "Error"));
                        return;
                    }
                }

                if (newPayments.Any(payment => payment.PaymentType != PaymentType.Credit))
                {
                    foreach (var payment in newPayments.Where(payment => payment.PaymentType != PaymentType.Credit))
                    {
                        var postResult = await _financialService.PostAsync(BuildPaymentChangeFinancialPost(invoice, payment.PaymentType, payment.Amount, sourceType, session, "POS payment method changed"));
                        if (!postResult.Success)
                        {
                            // Remove any new payment entries that may already have
                            // been posted before restoring the invoice and its
                            // original payment entries.
                            await _financialService.VoidBySourceAsync(
                                sourceType,
                                invoice.Id,
                                "Rollback after payment-method change failure");

                            await _invoiceService.UpdateAsync(oldInvoice);
                            if (oldPayments.Any(payment => payment.PaymentType != PaymentType.Credit))
                            {
                                foreach (var oldPayment in oldPayments.Where(payment => payment.PaymentType != PaymentType.Credit))
                                {
                                    await _financialService.PostAsync(BuildPaymentChangeFinancialPost(
                                        invoice,
                                        oldPayment.PaymentType,
                                        oldPayment.Amount,
                                        sourceType,
                                        session,
                                        "Restored original POS payment method"));
                                }
                            }

                            HideLoadingForDialog();
                            MessageBox.Show(postResult.Message ?? UiText.T("فشل تسجيل طريقة الدفع الجديدة.", "Could not post the new payment transaction."), UiText.T("خطأ", "Error"));
                            return;
                        }
                    }
                }

                HideLoadingForDialog();
                MessageBox.Show(UiText.T("تم تغيير طريقة الدفع وتحديث الحسابات المرتبطة بنجاح.", "Payment method and related accounts were updated successfully."), UiText.T("تم", "Done"));
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("تعذر تغيير طريقة الدفع", "Could not change payment method")}: {ex.Message}", UiText.T("خطأ", "Error"));
            }
            finally
            {
                HideLoadingForDialog();
                FocusBarcodeInput();
            }
        }

        private static InvoiceWriteDto BuildPaymentChangeInvoice(InvoiceReadDto invoice)
        {
            return new InvoiceWriteDto
            {
                Id = invoice.Id,
                InvoiceNumber = invoice.InvoiceNumber,
                FalconInvoiceNumber = invoice.FalconInvoiceNumber,
                OriginalInvoiceId = invoice.OriginalInvoiceId,
                InvoiceType = invoice.InvoiceType,
                PaymentType = invoice.PaymentType,
                CasherId = invoice.CasherId,
                CashierSessionId = invoice.CashierSessionId,
                SupplierId = invoice.SupplierId,
                CustomerId = invoice.CustomerId,
                DelegateId = invoice.DelegateId,
                DelegateName = invoice.DelegateName,
                VoucherId = invoice.VoucherId,
                TotalAmount = invoice.TotalAmount,
                Notes = invoice.Notes,
                Status = invoice.Status,
                IsPOS = invoice.IsPOS,
                OpenedAt = invoice.OpenedAt,
                ClosedAt = invoice.ClosedAt,
                HeldColor = invoice.HeldColor,
                DiscountAmount = invoice.DiscountAmount,
                SubTotal = invoice.SubTotal,
                TotalTax = invoice.TotalTax,
                TotalCOGS = invoice.TotalCOGS,
                GrossProfit = invoice.GrossProfit,
                NetSales = invoice.NetSales,
                CreatedDate = invoice.CreatedDate,
                UpdatedDate = DateTime.Now,
                InvoiceLines = (invoice.InvoiceLines ?? Array.Empty<InvoiceLineReadDto>()).Select(line => new InvoiceLineWriteDto
                {
                    Id = 0,
                    ProductId = line.ProductId,
                    ProductName = line.ProductName,
                    ProductUnitId = line.ProductUnitId,
                    Quantity = line.Quantity,
                    QuantityPerUnitSnapshot = line.QuantityPerUnitSnapshot,
                    BaseQuantity = line.BaseQuantity,
                    UnitPrice = line.UnitPrice,
                    LineDiscountAmount = line.LineDiscountAmount,
                    UnitCost = line.UnitCost,
                    TaxExempt = line.TaxExempt,
                    TaxRate = line.TaxRate,
                    TaxAmount = line.TaxAmount,
                    LineSubTotal = line.LineSubTotal,
                    ProfitBeforeTax = line.ProfitBeforeTax,
                    Profit = line.Profit,
                    ExpiryDate = line.ExpiryDate,
                    OriginalInvoiceId = line.OriginalInvoiceId,
                    CreatedDate = line.CreatedDate,
                    UpdatedDate = DateTime.Now
                }).ToList(),
                Payments = (invoice.Payments ?? Array.Empty<InvoicePaymentReadDto>()).Select(payment => new InvoicePaymentWriteDto
                {
                    Id = payment.Id,
                    PaymentType = payment.PaymentType,
                    Amount = payment.Amount,
                    CreatedDate = payment.CreatedDate,
                    UpdatedDate = DateTime.Now
                }).ToList(),
                Checks = (invoice.Checks ?? Array.Empty<CheckReadDto>()).Select(check => new CheckWriteDto
                {
                    Id = check.Id,
                    CheckNumber = check.CheckNumber,
                    BankName = check.BankName,
                    DueDate = check.DueDate,
                    Amount = check.Amount,
                    Status = check.Status,
                    Notes = check.Notes,
                    CreatedDate = check.CreatedDate,
                    UpdatedDate = DateTime.Now
                }).ToList()
            };
        }

        private static FinancialSourceType GetPaymentChangeSourceType(InvoiceType invoiceType) => invoiceType switch
        {
            InvoiceType.Return => FinancialSourceType.SaleReturn,
            InvoiceType.PurchaseReturn => FinancialSourceType.PurchaseReturn,
            _ => FinancialSourceType.PosSaleInvoice
        };

        private static TransactionDirection GetPaymentChangeDirection(InvoiceType invoiceType) =>
            invoiceType == InvoiceType.Return ? TransactionDirection.Out : TransactionDirection.In;

        private static PaymentMethod GetPaymentChangeMethod(PaymentType paymentType) => paymentType switch
        {
            PaymentType.Visa => PaymentMethod.Visa,
            PaymentType.Master => PaymentMethod.Master,
            PaymentType.Debit => PaymentMethod.BankTransfer,
            PaymentType.Check => PaymentMethod.Check,
            PaymentType.MobilePayment => PaymentMethod.MobilePayment,
            PaymentType.Credit => PaymentMethod.Credit,
            _ => PaymentMethod.Cash
        };

        private static FinancialPostDto BuildPaymentChangeFinancialPost(
            InvoiceReadDto invoice,
            PaymentType paymentType,
            decimal amount,
            FinancialSourceType sourceType,
            CashierSessionReadDto session,
            string notes)
        {
            return new FinancialPostDto
            {
                Direction = GetPaymentChangeDirection(invoice.InvoiceType),
                Method = GetPaymentChangeMethod(paymentType),
                Amount = Math.Abs(amount),
                TransactionDate = DateTime.Now,
                SourceType = sourceType,
                SourceId = invoice.Id,
                CashierSessionId = session.Id,
                CashierId = session.CashierId,
                Notes = notes
            };
        }

        private void DailyReportBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (!TryGetActiveCashierSession(out var session))
                    return;

                var reportWindow = new DailySalesReport(_serviceProvider, session.Id, session.CashierId);
                reportWindow.Owner = this;
                reportWindow.ShowDialog();
                FocusBarcodeInput();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("تعذر فتح تقرير المبيعات", "Could not open the sales report")}: {ex.Message}", UiText.T("خطأ", "Error"));
                FocusBarcodeInput();
            }
        }


        #region Held invoices
        private async void HoldSaleBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsurePosPermission("Sales.PointOfSale.HoldResume")) return;
            if (_posInsuranceDetails != null)
            { MessageBox.Show(this, UiText.T("أكمل فاتورة التأمين أو أزل التأمين قبل التعليق.", "Complete the insurance invoice or remove insurance before holding it.")); return; }
            if (_isHoldingInvoice || _isProcessingPayment || _isLoadingHeldInvoice)
                return;

            if (DiscountTextBox.IsKeyboardFocusWithin && !ApplyInvoiceDiscountInput())
                return;
            RecalculateTotals();
            if (!ValidateDistributedInvoiceDiscount())
                return;

            var linesToHold = _invoiceLines
                .Where(line => line.ProductId > 0 && line.ProductUnitId > 0 && line.Quantity > 0)
                .ToList();

            if (linesToHold.Count == 0)
            {
                MessageBox.Show(UiText.T("لا توجد مواد لحفظها", "There are no items to hold."), UiText.T("تنبيه", "Notice"));
                return;
            }

            _isHoldingInvoice = true;
            await _posDataOperationSemaphore.WaitAsync();
            try
            {
                var heldInvoicesResult = await _invoiceService.GetHeldPOSInvoicesAsync();
                if (!heldInvoicesResult.Success)
                {
                    MessageBox.Show(
                        heldInvoicesResult.Message ?? UiText.T("تعذر تحميل ألوان الفواتير المعلقة.", "Could not load held-invoice colors."),
                        UiText.T("خطأ", "Error"));
                    return;
                }

                var heldColor = ResumeHeldInvoiceWindow.ChooseAvailableColor(
                    this,
                    heldInvoicesResult.Data ?? new List<InvoiceReadDto>(),
                    _currentInvoice.Id);
                if (string.IsNullOrWhiteSpace(heldColor))
                    return;

                _currentInvoice.InvoiceLines = linesToHold;
                _currentInvoice.Status = InvoiceStatus.OnHold;
                _currentInvoice.IsPOS = true;
            _currentInvoice.FalconInvoiceNumber = string.IsNullOrWhiteSpace(FalconInvoiceNumberTextBox.Text)
                ? null
                : FalconInvoiceNumberTextBox.Text.Trim();
                _currentInvoice.ClosedAt = null;
                _currentInvoice.HeldColor = heldColor;
                _currentInvoice.DeferAccountingPosting = true;
                RecalculateTotals();
                
                var result = _currentInvoice.Id > 0
                    ? await _invoiceService.UpdateAsync(_currentInvoice)
                    : await _invoiceService.CreateAsync(_currentInvoice);

                if (!result.Success)
                {
                    MessageBox.Show(result.Message ?? UiText.T("فشل حفظ الفاتورة في وضع الانتظار.", "Failed to save the invoice on hold."), UiText.T("خطأ", "Error"));
                    return;
                }

                MessageBox.Show(UiText.T("تم حفظ الفاتورة في وضع الانتظار", "The invoice was saved on hold."), UiText.T("تم", "Done"));

                ResetPOS(); //clear
                FocusBarcodeInput();
            }
            catch (Exception ex)
            {
                var details = ex.Message;
                var inner = ex.InnerException;
                while (inner != null)
                {
                    details += Environment.NewLine + inner.Message;
                    inner = inner.InnerException;
                }

                MessageBox.Show(details, UiText.T("خطأ", "Error"));
            }
            finally
            {
                _posDataOperationSemaphore.Release();
                _isHoldingInvoice = false;
                FocusBarcodeInput();
            }
        }
        //resume held invoice
        private async void ResumeHoldBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsurePosPermission("Sales.PointOfSale.HoldResume")) return;
            try
            {
                var win = new ResumeHeldInvoiceWindow(_invoiceService)
                {
                    Owner = this
                };

                if (win.ShowDialog() != true)
                    return;

                if (win.SelectedInvoice == null)
                {
                    MessageBox.Show(UiText.T("لم يتم اختيار فاتورة معلقة.", "No held invoice was selected."), UiText.T("تنبيه", "Notice"));
                    return;
                }

                await _posDataOperationSemaphore.WaitAsync();
                try
                {
                    _isLoadingHeldInvoice = true;
                    _loading.Show();
                    try
                    {
                        var latestHeldInvoice = await _invoiceService.GetFullInvoiceByIdAsync(win.SelectedInvoice.Id);
                        if (latestHeldInvoice == null || latestHeldInvoice.Status != InvoiceStatus.OnHold)
                        {
                            MessageBox.Show(
                                UiText.T("الفاتورة المعلقة غير موجودة أو تم استئنافها مسبقاً.", "The held invoice no longer exists or has already been resumed."),
                                UiText.T("تنبيه", "Notice"),
                                MessageBoxButton.OK,
                                MessageBoxImage.Warning);
                            return;
                        }

                        await LoadInvoiceIntoPOSAsync(latestHeldInvoice);
                        FocusBarcodeInput();
                    }
                    finally
                    {
                        _loading.Hide();
                        _isLoadingHeldInvoice = false;
                    }
                }
                finally
                {
                    _posDataOperationSemaphore.Release();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("تعذر استئناف الفاتورة المعلقة", "Could not resume the held invoice")}: {ex.Message}", UiText.T("خطأ", "Error"));
                FocusBarcodeInput();
            }
        }
        private async Task LoadInvoiceIntoPOSAsync(InvoiceReadDto invoice)
        {
            ResetDistributedInvoiceDiscount();
            _invoiceLines.Clear();

            var heldLines = (invoice.InvoiceLines ?? Enumerable.Empty<InvoiceLineReadDto>()).ToList();
            var availabilityResult = await _stockService.GetAvailableQuantitiesInUnitsAsync(
                heldLines
                    .Where(line => line.ProductId > 0 && line.ProductUnitId > 0)
                    .Select(line => new StockAllocationRequestDto
                    {
                        ProductId = line.ProductId,
                        ProductUnitId = line.ProductUnitId,
                        Quantity = line.Quantity
                    }));
            var availabilityByKey = (availabilityResult.Data ?? new List<StockAvailabilityDto>())
                .ToDictionary(item => (item.ProductId, item.ProductUnitId), item => item.AvailableQuantity);

            foreach (var line in heldLines)
            {
                var restoredProduct = await ResolveProductForUnitsAsync(line.ProductId);
                var restoredUnit = restoredProduct?.ProductUnits?
                    .FirstOrDefault(unit => unit.Id == line.ProductUnitId);
                var availableQuantity = availabilityByKey.TryGetValue(
                    (line.ProductId, line.ProductUnitId),
                    out var available)
                    ? available
                    : 0m;
                var restoredLine = new InvoiceLineWriteDto
                {
                    ProductId = line.ProductId,
                    ProductName = string.IsNullOrWhiteSpace(line.ProductName)
                        ? restoredProduct?.Name ?? $"#{line.ProductId}"
                        : line.ProductName,
                    SelectedProduct = restoredProduct,
                    Quantity = line.Quantity,
                    UnitPrice = line.UnitPrice,
                    ProductUnitId = line.ProductUnitId,
                    ProductUnit = restoredUnit == null ? null : MapProductUnit(restoredUnit),
                    QuantityPerUnitSnapshot = line.QuantityPerUnitSnapshot,
                    BaseQuantity = line.BaseQuantity,
                    PartialSaleResolved = invoice.InvoiceType == InvoiceType.Sale && line.Quantity > 0m &&
                        line.Quantity != decimal.Truncate(line.Quantity) && restoredUnit?.AllowFractionalSale == true &&
                        ProductUnitService.TrySplitNormalizedRetailQuantity(
                            line.Quantity, restoredUnit.FractionalPartsPerUnit, out _, out _),
                    LineDiscountAmount = line.LineDiscountAmount,
                    UnitCost = line.UnitCost,
                    TaxExempt = line.TaxExempt,
                    TaxRate = line.TaxRate,
                    TaxAmount = line.TaxAmount,
                    LineSubTotal = line.LineSubTotal,
                    ProfitBeforeTax = line.ProfitBeforeTax,
                    Profit = line.Profit,
                    AvailableQuantitySnapshot = availableQuantity,
                    UnitNameSnapshot = line.ProductUnit?.Unit?.Name ?? restoredUnit?.Unit?.Name,
                    OriginalInvoiceId = line.OriginalInvoiceId
                };

                // Rebuild calculated values from the restored quantity/price/tax data.
                // Held invoices created by older versions may contain stale or zero totals.
                RecalculateLineFromCurrentValues(restoredLine);
                _invoiceLines.Add(restoredLine);
                restoredLine.RefreshCalculatedProperties();
            }

            _currentInvoice = new InvoiceWriteDto
            {
                Id = invoice.Id,              // 👈 VERY IMPORTANT
                InvoiceNumber = invoice.InvoiceNumber,
                FalconInvoiceNumber = invoice.FalconInvoiceNumber,
                Status = InvoiceStatus.Draft,
                IsPOS = true,
                OpenedAt = invoice.OpenedAt,
                CustomerId = invoice.CustomerId,
                SupplierId = invoice.SupplierId,
                PaymentType = invoice.PaymentType,
                Payments = invoice.Payments?.Select(payment => new InvoicePaymentWriteDto
                {
                    PaymentType = payment.PaymentType,
                    Amount = payment.Amount
                }).ToList() ?? new List<InvoicePaymentWriteDto>(),
                DiscountAmount = invoice.DiscountAmount ?? 0m,
                InvoiceType = invoice.InvoiceType,
                HeldColor = invoice.HeldColor
            };
            FalconInvoiceNumberTextBox.Text = invoice.FalconInvoiceNumber ?? string.Empty;
            _currentInvoice.InvoiceLines = _invoiceLines;

            InvoiceGrid.Items.Refresh();
            InvoiceGrid.UpdateLayout();
            RecalculateTotals();
        }

        #endregion
        //delete invoice line
        private void DeleteItemBtn_Click(object sender, RoutedEventArgs e)
        {
            var selectedRow = GetSelectedInvoiceLine();

            if (selectedRow == null)
            {
                MessageBox.Show(UiText.T("يرجى تحديد مادة أولاً", "Please select an item first."), UiText.T("تنبيه", "Notice"));
                return;
            }

            var confirm = MessageBox.Show(
                UiText.T(
                    $"هل تريد حذف المادة:\n{selectedRow.ProductName} ؟",
                    $"Do you want to remove the item:\n{selectedRow.ProductName}?"),
                UiText.T("تأكيد الحذف", "Confirm deletion"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (confirm != MessageBoxResult.Yes)
                return;

            _invoiceLines.Remove(selectedRow);

            RecalculateTotals();

            FocusBarcodeInput();
        }


        private void InvoiceGrid_CellGotFocus(object sender, RoutedEventArgs e)
        {
            if (e.OriginalSource is DataGridCell cell && cell.DataContext is InvoiceLineWriteDto row)
            {
                // Force row selection
                InvoiceGrid.SelectedItem = row;

                // Set current cell explicitly
                InvoiceGrid.CurrentCell = new DataGridCellInfo(row, cell.Column);
            }
        }

        private void InvoiceGrid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is not DataGrid grid || e.OriginalSource is not DependencyObject source)
                return;

            var cell = FindVisualParent<DataGridCell>(source);
            if (cell?.DataContext is not InvoiceLineWriteDto row || cell.Column == null || cell.Column.IsReadOnly)
                return;

            grid.Dispatcher.BeginInvoke(() =>
            {
                if (!grid.Items.Contains(row))
                    return;

                MoveGridFocusToCell(grid, row, cell.Column);
            }, DispatcherPriority.Input);
        }

        private static T? FindVisualParent<T>(DependencyObject? element)
            where T : DependencyObject
        {
            while (element != null)
            {
                if (element is T match)
                    return match;

                element = VisualTreeHelper.GetParent(element);
            }

            return null;
        }

        //replace Item 
        private async void ExchangeItemBtn_Click(object sender, RoutedEventArgs e)
        {
            // Switched off together with the button; see where its visibility is set.
            if (ExchangeItemBtn.Visibility != Visibility.Visible) return;
            if (!EnsurePosPermission("Sales.PointOfSale.Exchanges")) return;
            var loadingShown = false;
            try
            {
                var selectedRow = GetSelectedInvoiceLine();

                if (selectedRow == null)
                {
                    MessageBox.Show(UiText.T("يرجى تحديد مادة للاستبدال", "Please select an item to exchange."), UiText.T("تنبيه", "Notice"));
                    return;
                }

                var win = new ExchangeInvoiceWindow(_invoiceService);
                if (win.ShowDialog() != true)
                    return;

                _loading.Show();
                loadingShown = true;

                var originalInvoice = await LoadOriginalInvoiceForReturnOrExchangeAsync(win.OriginalInvoiceId);
                if (originalInvoice?.InvoiceLines == null || !originalInvoice.InvoiceLines.Any())
                {
                    _loading.Hide();
                    loadingShown = false;
                    MessageBox.Show(UiText.T("الفاتورة الأصلية غير موجودة أو لا تحتوي على أصناف.", "The original invoice was not found or has no items."), UiText.T("تنبيه", "Notice"));
                    return;
                }

                if (originalInvoice.IsInsuranceSale)
                {
                    _loading.Hide();
                    loadingShown = false;
                    ShowInsuranceExchangeNotAllowed();
                    return;
                }

                var exchangeLine = CloneLineSnapshot(
                    selectedRow,
                    -Math.Abs(selectedRow.Quantity),
                    win.OriginalInvoiceId);

                if (!IsNegativeLineAllowedByOriginalInvoice(exchangeLine, originalInvoice, new[] { exchangeLine }, out var validationMessage))
                {
                    _loading.Hide();
                    loadingShown = false;
                    MessageBox.Show(validationMessage, UiText.T("تنبيه", "Notice"));
                    return;
                }

                _loading.Hide();
                loadingShown = false;

                CreateNewInvoice(
                    InvoiceType.Exchange,
                    win.OriginalInvoiceId
                );

                ApplyOriginalCreditTerms(originalInvoice);

                _invoiceLines.Add(exchangeLine);

                MessageBox.Show(UiText.T("امسح المادة الجديدة بالباركود", "Scan the new item barcode."), UiText.T("تنبيه", "Notice"));
                RecalculateTotals();
                InvoiceGrid.Items.Refresh();
                FocusBarcodeInput();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("تعذر تنفيذ الاستبدال", "Could not complete the exchange")}: {ex.Message}", UiText.T("خطأ", "Error"));
                FocusBarcodeInput();
            }
            finally
            {
                if (loadingShown)
                    _loading.Hide();
            }
        }

        private static InvoiceWriteDto ConvertStockDocumentToReturnSource(StockDocumentReadDto document, string documentNumber)
        {
            return new InvoiceWriteDto
            {
                InvoiceNumber = documentNumber,
                InvoiceType = InvoiceType.Purchase,
                SupplierId = document.SupplierId,
                PaymentType = document.PaymentType,
                InvoiceLines = (document.Items ?? new List<StockItemReadDto>())
                    .Select(item => new InvoiceLineWriteDto
                    {
                        ProductId = item.ProductId,
                        ProductName = item.Product?.Name,
                        ProductUnitId = item.ProductUnitId,
                        Quantity = item.Quantity,
                        QuantityPerUnitSnapshot = item.QuantityPerUnitSnapshot,
                        BaseQuantity = item.BaseQuantity,
                        UnitPrice = item.PurchasePrice,
                        UnitCost = item.PurchasePrice,
                        ExpiryDate = item.ExpiryDate ?? DateTime.Today,
                        UnitNameSnapshot = item.ProductUnit?.Unit?.Name
                    })
                    .ToList()
            };
        }

        // One entry per earlier return line: a unit sold in pieces must add up its
        // complete units and its pieces separately, never as plain decimals.
        private async Task<Dictionary<(int ProductId, int ProductUnitId), List<decimal>>> LoadPreviouslyReturnedQuantitiesAsync(string originalDocumentNumber)
        {
            var result = await _invoiceService.GetAllWriteDtoWithFilteringAndIncludeAsync(
                invoice => invoice.OriginalInvoiceId == originalDocumentNumber,
                invoice => invoice.InvoiceLines);

            return (result?.Data ?? new List<InvoiceWriteDto>())
                .SelectMany(invoice => invoice.InvoiceLines ?? Array.Empty<InvoiceLineWriteDto>())
                .Where(line => line.ProductId > 0 && line.ProductUnitId > 0 && line.Quantity < 0)
                .GroupBy(line => (line.ProductId, line.ProductUnitId))
                .ToDictionary(group => group.Key, group => group.Select(line => Math.Abs(line.Quantity)).ToList());
        }

        private async Task<Dictionary<PaymentType, decimal>> LoadPreviouslyReturnedPaymentAmountsAsync(string originalDocumentNumber)
        {
            var result = await _invoiceService.GetAllWriteDtoWithFilteringAndIncludeAsync(
                invoice => invoice.OriginalInvoiceId == originalDocumentNumber &&
                           (invoice.InvoiceType == InvoiceType.Return ||
                            invoice.InvoiceType == InvoiceType.PurchaseReturn),
                invoice => invoice.Payments);

            var amounts = new Dictionary<PaymentType, decimal>();
            foreach (var invoice in result?.Data ?? new List<InvoiceWriteDto>())
            {
                var payments = invoice.Payments?
                    .Where(payment => payment.Amount > 0m)
                    .ToList() ?? new List<InvoicePaymentWriteDto>();

                if (payments.Count == 0 && invoice.PaymentType.HasValue)
                {
                    payments.Add(new InvoicePaymentWriteDto
                    {
                        PaymentType = invoice.PaymentType.Value,
                        Amount = Math.Abs(invoice.TotalAmount)
                    });
                }

                foreach (var payment in payments)
                    amounts[payment.PaymentType] = amounts.GetValueOrDefault(payment.PaymentType) + payment.Amount;
            }

            return amounts.ToDictionary(pair => pair.Key, pair => Math.Round(pair.Value, 3));
        }

        //returns 
        private async void ReturnItemBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsurePosPermission("Sales.PointOfSale.Returns")) return;
            if (_isLoadingReturnInvoice)
                return;

            _isLoadingReturnInvoice = true;
            var loadingShown = false;
            try
            {
                PrepareGridForReturnLoad();

                var win = new ReturnInvoiceWindow(
                    _invoiceService,
                    _userSession,
                    _serviceProvider.GetRequiredService<RaccoonWarehouse.Application.Service.AuthService.IAuthService>(),
                    _productService,
                    _configuredPurchaseReturnInvoiceNumber);
                _configuredPurchaseReturnInvoiceNumber = null;
                if (win.ShowDialog() != true)
                    return;

                _loading.Show();
                loadingShown = true;

                // جلب الفاتورة الأصلية
                var result = await _invoiceService
                    .GetAllWriteDtoWithFilteringAndIncludeAsync(
                        i => i.InvoiceNumber == win.OriginalInvoiceId,
                        i => i.InvoiceLines,
                        i => i.Payments
                    );

                var originalInvoice = result?.Data?.FirstOrDefault();
                if (originalInvoice == null)
                {
                    var stockDocumentService = _serviceProvider.GetService<IStockDocumentService>();
                    var stockDocument = stockDocumentService == null
                        ? null
                        : (await stockDocumentService.GetDocumentWithItemsAsync(win.OriginalInvoiceId)).FirstOrDefault();
                    if (stockDocument != null)
                        originalInvoice = ConvertStockDocumentToReturnSource(stockDocument, win.OriginalInvoiceId);

                    if (originalInvoice != null)
                        goto ReturnSourceLoaded;

                    _loading.Hide();
                    loadingShown = false;
                    MessageBox.Show(UiText.T("الفاتورة غير موجودة", "The invoice was not found."), UiText.T("تنبيه", "Notice"));
                    return;
                }

            ReturnSourceLoaded:
                if (originalInvoice.InvoiceType == InvoiceType.Purchase && originalInvoice.InvoiceLines?.Any(x => x.PurchaseAcquisitionCost.HasValue) == true)
                {
                    _loading.Hide();
                    loadingShown = false;
                    if (!TryGetActiveCashierSession(out var returnSession) || !await ConfirmReturnPasswordAtCompletionAsync()) return;
                    var bonusReturn = new PurchaseBonusReturnWindow(
                        _serviceProvider.GetRequiredService<RaccoonWarehouse.Application.Service.Purchases.PurchaseBonusReturnService>(),
                        originalInvoice.Id, returnSession, originalInvoice.PaymentType == PaymentType.Credit) { Owner = this };
                    bonusReturn.ShowDialog();
                    return;
                }
                if (originalInvoice.InvoiceLines == null)
                {
                    _loading.Hide();
                    loadingShown = false;
                    MessageBox.Show(UiText.T("بيانات الفاتورة الأصلية غير مكتملة.", "The original invoice data is incomplete."), UiText.T("تنبيه", "Notice"));
                    return;
                }

                var originalLines = originalInvoice.InvoiceLines
                    .Where(line => line.Quantity != 0 && line.ProductId > 0 && line.ProductUnitId > 0)
                    .ToList();

                if (originalLines.Count == 0)
                {
                    _loading.Hide();
                    loadingShown = false;
                    MessageBox.Show(UiText.T("الفاتورة الأصلية لا تحتوي على أصناف قابلة للإرجاع.", "The original invoice has no returnable items."), UiText.T("تنبيه", "Notice"));
                    return;
                }

                var previouslyReturned = await LoadPreviouslyReturnedQuantitiesAsync(win.OriginalInvoiceId);
                var previouslyReturnedPayments = await LoadPreviouslyReturnedPaymentAmountsAsync(win.OriginalInvoiceId);
                _loading.Hide();
                loadingShown = false;

                var returnType = originalInvoice.InvoiceType == InvoiceType.Purchase
                    ? InvoiceType.PurchaseReturn
                    : InvoiceType.Return;

                // Create a new linked return invoice; the original invoice remains unchanged.
                PrepareGridForReturnLoad();
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.DataBind);
                CreateNewInvoice(returnType, win.OriginalInvoiceId);
                _returnOriginalInvoice = originalInvoice;
                _returnPreviousPaymentAmounts = previouslyReturnedPayments;
                _returnPaymentLimits = Enum.GetValues<PaymentType>()
                    .Where(type => type != PaymentType.Credit)
                    .ToDictionary(type => type, _ => Math.Abs(originalInvoice.TotalAmount));
                ResetDistributedInvoiceDiscount();
                _invoiceLines.Clear();

                if (returnType == InvoiceType.PurchaseReturn)
                {
                    _currentInvoice.SupplierId = originalInvoice.SupplierId;
                    _currentInvoice.PaymentType = originalInvoice.PaymentType;
                    SelectInvoiceCustomer(originalInvoice.SupplierId);
                }
                else
                {
                    ApplyOriginalCreditTerms(originalInvoice);
                }


                // Load original lines as read-only snapshots with zero returned quantity.
                var retailReturnedBefore = new Dictionary<(int ProductId, int ProductUnitId), (decimal WholeUnits, decimal Pieces)>();
                foreach (var originalLine in originalLines)
                {
                    var snapshot = CloneLineSnapshot(originalLine, 0m, win.OriginalInvoiceId);
                    ApplyDiscountedReturnPrice(originalInvoice, originalLine, snapshot);
                    ApplyInsuranceReturnPrice(originalInvoice, snapshot);
                    var hydratedProduct = await ResolveProductForUnitsAsync(originalLine.ProductId);
                    var hydratedUnit = hydratedProduct?.ProductUnits?
                        .FirstOrDefault(unit => unit.Id == originalLine.ProductUnitId);

                    if (hydratedProduct != null)
                    {
                        snapshot.ProductName = string.IsNullOrWhiteSpace(snapshot.ProductName)
                            ? hydratedProduct.Name
                            : snapshot.ProductName;
                        snapshot.SelectedProduct = hydratedProduct;
                        snapshot.AvailableQuantitySnapshot =
                            await GetAvailableQuantityForProductUnitAsync(
                                originalLine.ProductId,
                                originalLine.ProductUnitId);
                    }

                    if (hydratedUnit != null)
                    {
                        snapshot.ProductUnit = MapProductUnit(hydratedUnit);
                        snapshot.QuantityPerUnitSnapshot = hydratedUnit.QuantityPerUnit > 0
                            ? hydratedUnit.QuantityPerUnit
                            : snapshot.QuantityPerUnitSnapshot;
                        snapshot.UnitNameSnapshot = hydratedUnit.Unit?.Name;
                        snapshot.UnitName = hydratedUnit.Unit?.Name;
                    }

                    var originalQuantity = Math.Abs(originalLine.Quantity);
                    var returnKey = (originalLine.ProductId, originalLine.ProductUnitId);
                    previouslyReturned.TryGetValue(returnKey, out var priorQuantities);

                    // A unit sold in pieces: the limit is the total in pieces. Earlier returns are
                    // taken off this item's lines in order, by the same rule that priced them.
                    // Sale-time settings first; the unit's current settings only for lines saved before the snapshot.
                    var retailParts = originalLine.RetailPartsPerUnitSnapshot
                        ?? (IsRetailPieceUnit(hydratedUnit) ? hydratedUnit!.FractionalPartsPerUnit : (decimal?)null);
                    if (returnType == InvoiceType.Return && retailParts is >= 2m &&
                        TrySplitStoredRetailQuantity(originalQuantity, retailParts.Value,
                            out var originalWholeUnits, out var originalPieces))
                    {
                        if (!retailReturnedBefore.TryGetValue(returnKey, out var returnedParts))
                        {
                            foreach (var priorQuantity in priorQuantities ?? new List<decimal>())
                            {
                                if (!TrySplitStoredRetailQuantity(priorQuantity, retailParts.Value,
                                        out var priorWholeUnits, out var priorPieces))
                                {
                                    priorWholeUnits = decimal.Truncate(priorQuantity);
                                    priorPieces = 0m;
                                }
                                returnedParts = (returnedParts.WholeUnits + priorWholeUnits, returnedParts.Pieces + priorPieces);
                            }
                        }

                        // Returned pieces come off the pieces sold as pieces first, then off the
                        // units; returned complete units come off the units.
                        var packPiecesLeft = originalWholeUnits * retailParts.Value;
                        var loosePiecesLeft = originalPieces;
                        var usedLoosePieces = Math.Min(returnedParts.Pieces, loosePiecesLeft);
                        loosePiecesLeft -= usedLoosePieces;
                        var usedWholeUnits = Math.Min(returnedParts.WholeUnits,
                            decimal.Truncate(packPiecesLeft / retailParts.Value));
                        packPiecesLeft -= usedWholeUnits * retailParts.Value;
                        var usedPackPieces = Math.Min(returnedParts.Pieces - usedLoosePieces, packPiecesLeft);
                        packPiecesLeft -= usedPackPieces;
                        retailReturnedBefore[returnKey] = (
                            returnedParts.WholeUnits - usedWholeUnits,
                            returnedParts.Pieces - usedLoosePieces - usedPackPieces);

                        var piecesLeft = packPiecesLeft + loosePiecesLeft;
                        var unitsLeft = decimal.Truncate(piecesLeft / retailParts.Value);
                        var retailReturnLine = ReturnInvoiceLine.FromSnapshot(
                            snapshot,
                            originalQuantity,
                            ProductUnitService.ComposeNormalizedRetailQuantity(
                                unitsLeft, piecesLeft - unitsLeft * retailParts.Value));
                        // An insurance return may change the line price; the piece price follows the same ratio.
                        var priceRatio = originalLine.UnitPrice != 0m ? snapshot.UnitPrice / originalLine.UnitPrice : 1m;
                        ConfigureRetailReturnLine(
                            retailReturnLine,
                            retailParts.Value,
                            originalLine.RetailPiecePriceSnapshot.HasValue
                                ? originalLine.RetailPiecePriceSnapshot.Value * priceRatio
                                : hydratedUnit?.FractionalSalePrice,
                            originalLine.RetailPieceCostSnapshot ?? hydratedUnit?.FractionalSaleCost,
                            originalWholeUnits, originalPieces,
                            packPiecesLeft, loosePiecesLeft);
                        _invoiceLines.Add(retailReturnLine);
                        continue;
                    }

                    var returnedBefore = priorQuantities?.Sum() ?? 0m;
                    var returnableQuantity = Math.Max(0m, originalQuantity - returnedBefore);
                    _invoiceLines.Add(ReturnInvoiceLine.FromSnapshot(
                        snapshot,
                        originalQuantity,
                        returnableQuantity));
                }

                _currentInvoice.InvoiceType = returnType;

                RecalculateTotals();
                ConfigureReturnGrid(true);
                FocusFirstReturnQuantityCell();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("تعذر تنفيذ الإرجاع", "Could not complete the return")}: {ex.Message}", UiText.T("خطأ", "Error"));
            }
            finally
            {
                if (loadingShown)
                    _loading.Hide();
                _isLoadingReturnInvoice = false;
                if (_currentInvoice.InvoiceType is not (InvoiceType.Return or InvoiceType.PurchaseReturn))
                    FocusBarcodeInput();
            }
        }


        //==========================
        //payment method handler
        //==========================
        #endregion

        #region Payment workflow
        // ===================== PAYMENT WORKFLOW =====================
        private async void CashPaymentBtn_Click(object sender, RoutedEventArgs e)
        {
            await ProcessPaymentAsync(PaymentType.Cash);
        }

        private async void VisaPaymentBtn_Click(object sender, RoutedEventArgs e)
        {
            await ProcessPaymentAsync(PaymentType.Visa);
        }

        private async void MasterCardPaymentBtn_Click(object sender, RoutedEventArgs e)
        {
            await ProcessPaymentAsync(PaymentType.Master);

        }

        private async void DebitPaymentBtn_Click(object sender, RoutedEventArgs e)
        {
            await ProcessPaymentAsync(PaymentType.Debit);
        }

        private async void CheckPaymentBtn_Click(object sender, RoutedEventArgs e)
        {
            await ProcessPaymentAsync(PaymentType.Check);
        }

        private async void MobilePaymentBtn_Click(object sender, RoutedEventArgs e)
        {
            await ProcessPaymentAsync(PaymentType.MobilePayment);
        }

        private async void CreditPaymentBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsurePosPermission("Sales.PointOfSale.CreditSales")) return;
            await ProcessPaymentAsync(PaymentType.Credit);
        }

        private async Task OpenSalePaymentWindowAsync()
        {
            if (_posInsuranceDetails != null) { await OpenInsurancePaymentAsync(); return; }
            if (_invoiceLines == null || _invoiceLines.Count == 0)
                return;

            CommitActiveInvoiceEdits();
            if (DiscountTextBox.IsKeyboardFocusWithin && !ApplyInvoiceDiscountInput())
                return;
            if (!ValidateDistributedInvoiceDiscount())
                return;
            if (!await EnsureAllFractionalSalesConfiguredAsync())
                return;

            PrepareInvoiceForSave();
            RecalculateTotals();
            var total = Math.Round(Math.Abs(_currentInvoice.TotalAmount), 3);
            if (total <= 0m)
                return;

            var paymentWindow = new ChangeInvoicePaymentWindow(
                null,
                _allCustomers ?? Enumerable.Empty<UserReadDto>(),
                _currentInvoice.CustomerId,
                total,
                payments: null)
            {
                Owner = this
            };

            if (paymentWindow.ShowDialog() != true || paymentWindow.SelectedPayments.Count == 0)
                return;

            _currentInvoice.Payments = paymentWindow.SelectedPayments.Select(payment => new InvoicePaymentWriteDto
            {
                PaymentType = payment.PaymentType,
                Amount = payment.Amount
            }).ToList();
            _currentInvoice.PaymentType = paymentWindow.SelectedPayments[0].PaymentType;

            if (paymentWindow.SelectedCustomerId.HasValue)
            {
                _currentInvoice.CustomerId = paymentWindow.SelectedCustomerId;
                SelectInvoiceCustomer(paymentWindow.SelectedCustomerId);
            }

            await ProcessPaymentAsync(_currentInvoice.PaymentType.Value);
        }

        private async void SplitPaymentBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_posInsuranceDetails != null) { await OpenInsurancePaymentAsync(); return; }
            if (_invoiceLines == null || _invoiceLines.Count == 0)
                return;

            CommitActiveInvoiceEdits();
            if (DiscountTextBox.IsKeyboardFocusWithin && !ApplyInvoiceDiscountInput())
                return;
            if (!ValidateDistributedInvoiceDiscount())
                return;
            if (!await EnsureAllFractionalSalesConfiguredAsync())
                return;

            PrepareInvoiceForSave();
            RecalculateTotals();
            var total = Math.Round(Math.Abs(_currentInvoice.TotalAmount), 3);
            if (total <= 0m)
                return;
            var paymentWindow = new ChangeInvoicePaymentWindow(
                null,
                _allCustomers ?? Enumerable.Empty<UserReadDto>(),
                _currentInvoice.CustomerId,
                total)
            { Owner = this };

            if (paymentWindow.ShowDialog() != true || paymentWindow.SelectedPayments.Count == 0)
                return;

            _currentInvoice.Payments = paymentWindow.SelectedPayments.Select(payment => new InvoicePaymentWriteDto
            {
                PaymentType = payment.PaymentType,
                Amount = payment.Amount
            }).ToList();
            _currentInvoice.PaymentType = paymentWindow.SelectedPayments[0].PaymentType;
            if (paymentWindow.SelectedCustomerId.HasValue)
            {
                _currentInvoice.CustomerId = paymentWindow.SelectedCustomerId;
                SelectInvoiceCustomer(paymentWindow.SelectedCustomerId);
            }

            await ProcessPaymentAsync(_currentInvoice.PaymentType.Value);
        }

        // Starts a fresh draft after the current draft is confirmed for removal.
        private void NewInvoiceBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_invoiceLines.Count > 0)
            {
                var confirm = MessageBox.Show(
                    UiText.T("سيتم مسح الفاتورة الحالية.\nهل تريد المتابعة؟", "The current invoice will be cleared.\nDo you want to continue?"),
                    UiText.T("فاتورة جديدة", "New invoice"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (confirm != MessageBoxResult.Yes)
                    return;
            }

            ResetPOS();
            FocusBarcodeGridCellDeferred();
        }

        //Cancel Invoice
        private async void CancelInvoiceBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_invoiceLines.Count == 0)
                {
                    ResetPOS();
                    return;
                }

                // Never allow a stale loading overlay to cover the confirmation dialog.
                _loading.Hide();
                var confirm = MessageBox.Show(
                    UiText.T("هل تريد إلغاء الفاتورة الحالية؟", "Do you want to cancel the current invoice?"),
                    UiText.T("إلغاء", "Cancel"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);

                if (confirm != MessageBoxResult.Yes)
                    return;

                _loading.Show();

                // If invoice was saved before (Held)
                if (_currentInvoice.Id > 0)
                {
                    _currentInvoice.InvoiceLines = _invoiceLines
                        .Where(line => line.ProductId > 0 && line.ProductUnitId > 0 && line.Quantity != 0)
                        .ToList();
                    _currentInvoice.Status = InvoiceStatus.Cancelled;
                    _currentInvoice.ClosedAt = DateTime.Now;

                    var updateResult = await _invoiceService.UpdateAsync(_currentInvoice);
                    if (!updateResult.Success)
                    {
                        MessageBox.Show(updateResult.Message ?? UiText.T("فشل إلغاء الفاتورة", "Failed to cancel the invoice."), UiText.T("خطأ", "Error"));
                        return;
                    }
                }

                ResetPOS();
                FocusBarcodeGridCellDeferred();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("حدث خطأ أثناء إلغاء الفاتورة", "An error occurred while cancelling the invoice")}: {ex.Message}", UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _loading.Hide();
                FocusBarcodeGridCellDeferred();
            }
        }


        //print Invoice 
        private async Task PrintSavedSmallInvoiceAsync(int invoiceId, bool preview = false)
        {
            if (invoiceId <= 0)
                return;

            var loadingShown = false;
            try
            {
                _loading.Show();
                loadingShown = true;

                var invoice = await _invoiceService.GetFullInvoiceByIdAsync(invoiceId);
                if (invoice == null)
                {
                    MessageBox.Show(
                        UiText.T("تعذر تحميل الفاتورة للطباعة.", "The invoice could not be loaded for printing."),
                        UiText.T("تنبيه", "Notice"));
                    return;
                }

                _lastSavedInvoice = invoice;

                // The preview is modal and can remain open while the user reviews it.
                // Do not leave the application loading window visible behind it.
                _loading.Hide();
                loadingShown = false;
                if(preview)ReportPrintService.PreviewSmallInvoice(invoice, this);
                else ReportPrintService.PrintSmallInvoice(invoice, this);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"{UiText.T("تعذر طباعة الفاتورة", "Could not print the invoice")}: {ex.Message}",
                    UiText.T("خطأ", "Error"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                if (loadingShown)
                    _loading.Hide();
            }
        }

        private async void PrintBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_lastSavedInvoice == null || string.IsNullOrWhiteSpace(_lastSavedInvoice.InvoiceNumber))
                {
                    MessageBox.Show(
                        UiText.T("لا توجد فاتورة للطباعة.\nيرجى إنهاء البيع أولاً.", "There is no invoice to print.\nPlease finish the sale first."),
                        UiText.T("تنبيه", "Notice"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning
                    );
                    return;
                }

                await PrintSavedSmallInvoiceAsync(_lastSavedInvoice.Id, preview:true);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("تعذر طباعة الفاتورة", "Could not print the invoice")}: {ex.Message}", UiText.T("خطأ", "Error"));
            }
        }

        private void DiscountBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsurePosPermission("Sales.PointOfSale.Discounts")) return;
            DiscountTextBox.Focus();
            DiscountTextBox.SelectAll();
        }

        private async Task OpenSelectedProductCardAsync()
        {
            var line = GetSelectedInvoiceLine();
            if (line?.ProductId > 0)
            {
                await WindowManager.ShowDialogAsync<UpdateProduct>(
                    WindowSizeType.MediumRectangle,
                    window => window.Initialize(line.ProductId));
                return;
            }

            SearchProductBtn_Click(this, new RoutedEventArgs());
        }

        private void InvoiceDiscount_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (sender is TextBox textBox)
                textBox.SelectAll();
        }

        private void RefocusInvoiceDiscountInput()
        {
            if (_invoiceDiscountRefocusPending)
                return;

            _invoiceDiscountRefocusPending = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _invoiceDiscountRefocusPending = false;
                if (!IsLoaded)
                    return;

                DiscountTextBox.Focus();
                DiscountTextBox.SelectAll();
            }), DispatcherPriority.Input);
        }

        private void InvoiceDiscount_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is not TextBox textBox)
                return;

            if (!textBox.IsKeyboardFocusWithin)
            {
                e.Handled = true;
                textBox.Focus();
            }

            Dispatcher.BeginInvoke(new Action(textBox.SelectAll), DispatcherPriority.Input);
        }

        private void InvoiceDiscount_LostFocus(object sender, RoutedEventArgs e)
        {
            if (_skipNextInvoiceDiscountLostFocus)
            {
                _skipNextInvoiceDiscountLostFocus = false;
                return;
            }

            if (_invoiceDiscountInputResetPending)
            {
                _invoiceDiscountInputResetPending = false;
                return;
            }

            ApplyInvoiceDiscountInput();
            RecalculateTotals();
        }

        #region Printing, receipts, reports, and display actions
        // ===================== PRINTING AND RECEIPTS =====================
        private void InvoiceGrid_LoadingRow(object? sender, DataGridRowEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_currentInvoice?.HeldColor))
            {
                e.Row.ClearValue(Control.BackgroundProperty);
                e.Row.ClearValue(Control.ForegroundProperty);
                return;
            }

            try
            {
                e.Row.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_currentInvoice.HeldColor)!);
                e.Row.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(ResumeHeldInvoiceWindow.GetTextColor(_currentInvoice.HeldColor))!);
            }
            catch
            {
                e.Row.ClearValue(Control.BackgroundProperty);
                e.Row.ClearValue(Control.ForegroundProperty);
            }
        }
        private void SaveSalesInvoicePdf(InvoiceReadDto invoice)
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "PDF File (*.pdf)|*.pdf",
                FileName = $"Invoice_{invoice.InvoiceNumber}.pdf"
            };

            if (dialog.ShowDialog() == true)
            {
                var path = dialog.FileName;

                PdfGenerator.SalesInvoice(invoice, path);

                MessageBox.Show(UiText.T("تم حفظ ملف PDF بنجاح.", "The PDF file was saved successfully."), UiText.T("تم الحفظ", "Saved"), MessageBoxButton.OK, MessageBoxImage.Information);

                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true
                });
            }
        }

        private void OpenReceipt_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsurePosPermission("Sales.PointOfSale.CashOperations")) return;
            var loadingShown = false;
            try
            {
                if (!TryGetActiveCashierSession(out var session))
                    return;

                var sessionId = session.Id;
                var cashierId = session.CashierId;

                _loading.Show();
                loadingShown = true;

                var win = new ReceiptWindow(_financialService, _userService, sessionId, cashierId)
                {
                    Owner = this
                };

                _loading.Hide();
                loadingShown = false;

                win.ShowDialog();
                FocusBarcodeInput();
            }
            catch (Exception ex)
            {
                RaccoonWarehouse.Common.Diagnostics.ErrorLogger.Log("POS", "Process payment and save invoice", ex);
                if (loadingShown)
                {
                    _loading.Hide();
                    loadingShown = false;
                }
                MessageBox.Show($"{UiText.T("تعذر فتح نافذة المقبوضات", "Could not open the receipts window")}: {ex.Message}", UiText.T("خطأ", "Error"));
                FocusBarcodeInput();
            }
            finally
            {
                if (loadingShown)
                    _loading.Hide();
            }
        }


        private void OpenPayment_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsurePosPermission("Sales.PointOfSale.CashOperations")) return;
            var loadingShown = false;
            try
            {
                if (!TryGetActiveCashierSession(out var session))
                    return;

                var sessionId = session.Id;
                var cashierId = session.CashierId;

                _loading.Show();
                loadingShown = true;

                var win = new PaymentWindow(_financialService, _userService, sessionId, cashierId)
                {
                    Owner = this
                };

                _loading.Hide();
                loadingShown = false;

                win.ShowDialog();
                FocusBarcodeInput();
            }
            catch (Exception ex)
            {
                if (loadingShown)
                {
                    _loading.Hide();
                    loadingShown = false;
                }
                MessageBox.Show($"{UiText.T("تعذر فتح نافذة المدفوعات", "Could not open the payments window")}: {ex.Message}", UiText.T("خطأ", "Error"));
                FocusBarcodeInput();
            }
            finally
            {
                if (loadingShown)
                    _loading.Hide();
            }
        }

        #endregion

        #region Product search and suggestions
        // Keep track of the current Popup for the editing cell
        public ObservableCollection<ProductReadDto> ProductSuggestions { get; set; }
    = new();
        private readonly SemaphoreSlim _searchLock = new(1, 1);

        private void ProductSearchResetTimer_Tick(object? sender, EventArgs e)
        {
            _productSearchResetTimer.Stop();
            _productSearchText = string.Empty;
        }

        private async void ProductCombo_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (sender is not ComboBox combo)
                return;

            if (e.Key == Key.Back)
            {
                e.Handled = true;

                if (string.IsNullOrEmpty(_productSearchText))
                    return;

                _productSearchText = _productSearchText[..^1];
                _ = SearchProductsForComboAsync(combo, _productSearchText);
                RestartProductSearchResetTimer();
                return;
            }

            if (e.Key == Key.Down)
            {
                if (!combo.IsDropDownOpen)
                {
                    combo.IsDropDownOpen = true;
                    FocusProductSuggestionGrid(combo, selectFirstWhenInactive: true);
                    e.Handled = true;
                    return;
                }

                if (combo.IsDropDownOpen)
                {
                    FocusProductSuggestionGrid(combo, selectFirstWhenInactive: true);
                    e.Handled = true; // stop DataGrid from moving to new row
                }
            }

            if (e.Key == Key.Enter)
            {
                e.Handled = true;

                if (combo.SelectedItem is ProductReadDto selectedProduct)
                {
                    if (selectedProduct.CurrentStockQuantity <= 0m)
                    {
                        MessageBox.Show(
                            UiText.T("هذا الصنف غير متوفر حالياً في المخزون.", "This product is currently out of stock."),
                            UiText.T("الصنف غير متوفر", "Product unavailable"),
                            MessageBoxButton.OK,
                            MessageBoxImage.Information);
                        return;
                    }

                    if (combo.DataContext is InvoiceLineWriteDto line)
                    {
                        line.SelectedProduct = selectedProduct;
                        if (!await ApplyLinePricingFromProductAsync(line, selectedProduct))
                        {
                        MessageBox.Show(UiText.T("لا توجد وحدات معرفة لهذا الصنف.", "There are no units defined for this item."), UiText.T("تنبيه", "Notice"));
                        return;
                    }
                        RecalculateTotals();
                    }

                    combo.IsDropDownOpen = false;
                    var grid = FindParent<DataGrid>(combo);
                    if (grid != null && combo.DataContext is InvoiceLineWriteDto focusLine)
                    {
                        var currentColumn = grid.CurrentCell.Column ?? grid.Columns.FirstOrDefault();
                        if (currentColumn != null)
                            MoveGridFocusAfterEnter(grid, focusLine, grid.Items.IndexOf(focusLine), currentColumn);
                    }
                    return;
                }

                if (combo.IsDropDownOpen)
                    return;
            }

            if (e.Key == Key.Escape)
            {
                combo.IsDropDownOpen = false;
                _productSearchText = string.Empty;
                _productSearchResetTimer.Stop();
                e.Handled = true;
            }
        }

        private void ProductCombo_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            if (sender is not ComboBox combo || string.IsNullOrWhiteSpace(e.Text))
                return;

            _productSearchText += e.Text;
            RestartProductSearchResetTimer();
            _ = SearchProductsForComboAsync(combo, _productSearchText);
            e.Handled = true;
        }

        private void RestartProductSearchResetTimer()
        {
            _productSearchResetTimer.Stop();
            _productSearchResetTimer.Start();
        }

        private async Task SearchProductsForComboAsync(ComboBox combo, string searchText)
        {
            var text = searchText?.Trim();
            var searchVersion = ++_comboSearchVersion;
            var currentGrid = GetProductSuggestionsGrid(combo);
            var selectedProductId = (currentGrid?.SelectedItem as ProductReadDto)?.Id
                ?? (combo.SelectedItem as ProductReadDto)?.Id;
            var currentColumnIndex = currentGrid?.CurrentCell.Column?.DisplayIndex;

            if (string.IsNullOrWhiteSpace(text))
            {
                ProductSuggestions.Clear();
                FocusProductComboSearchBox(combo);
                foreach (var product in Products)
                {
                    ProductSuggestions.Add(product);
                    FocusProductComboSearchBox(combo);
                }

                combo.IsDropDownOpen = ProductSuggestions.Any();
                RestoreProductSuggestionSelection(combo, selectedProductId, currentColumnIndex);
                FocusProductComboSearchBox(combo);
                return;
            }

            var lockTaken = false;
            try
            {
                await Task.Delay(110);
                if (searchVersion != _comboSearchVersion)
                    return;

                await _searchLock.WaitAsync();
                lockTaken = true;

                if (searchVersion != _comboSearchVersion)
                    return;

                var searchResult = await _stockService.SearchPosProductsAsync(text, ProductDropdownPageSize);
                var matches = new List<ProductReadDto>();
                foreach (var productRows in (searchResult?.Data ?? new List<PosProductSearchResultDto>()).GroupBy(row => row.ProductId))
                {
                    var first = productRows.First();
                    var productUnits = productRows.Select(row => new ProductUnitReadDto
                    {
                        Id = row.ProductUnitId,
                        ProductId = row.ProductId,
                        AlternateBarcode = row.AlternateBarcode,
                        SalePrice = row.UnitSalePrice,
                        PurchasePrice = row.UnitPurchasePrice,
                        QuantityPerUnit = row.QuantityPerUnit,
                        AllowFractionalSale = row.AllowFractionalSale,
                        FractionalPartsPerUnit = row.FractionalPartsPerUnit,
                        FractionalPartName = row.FractionalPartName,
                        FractionalSalePrice = row.FractionalSalePrice,
                        FractionalSaleCost = row.FractionalSaleCost,
                        IsBaseUnit = row.IsBaseUnit,
                        IsDefaultSaleUnit = row.IsDefaultSaleUnit,
                        IsDefaultPurchaseUnit = row.IsDefaultPurchaseUnit,
                        Unit = new UnitReadDto { Id = 0, Name = row.UnitName }
                    }).ToList();

                    var product = new ProductReadDto
                    {
                        Id = first.ProductId,
                        Name = first.ProductName,
                        ITEMCODE = first.ItemCode,
                        TaxExempt = first.TaxExempt,
                        TaxRate = first.TaxRate,
                        Supplier = string.IsNullOrWhiteSpace(first.SupplierName)
                            ? null
                            : new UserReadDto { Name = first.SupplierName },
                        ProductUnits = productUnits,
                        CurrentStockQuantity = productRows.Sum(row => Math.Max(0m, row.StockQuantity)),
                        CurrentSalePrice = productUnits.FirstOrDefault(unit => unit.IsDefaultSaleUnit)?.SalePrice
                            ?? productUnits.FirstOrDefault()?.SalePrice
                            ?? 0m,
                        CurrentPurchasePrice = productRows
                            .Where(row => row.StockQuantity > 0)
                            .Select(row => row.StockPurchasePrice)
                            .FirstOrDefault()
                    };

                    matches.Add(product);

                    CacheStocks(productRows.Select(row => new StockReadDto
                    {
                        ProductId = row.ProductId,
                        Product = product,
                        ProductUnitId = row.ProductUnitId,
                        ProductUnit = new ProductUnit
                        {
                            Id = row.ProductUnitId,
                            ProductId = row.ProductId,
                            SalePrice = row.StockSalePrice,
                            PurchasePrice = row.StockPurchasePrice,
                            QuantityPerUnit = row.QuantityPerUnit,
                            AllowFractionalSale = row.AllowFractionalSale,
                            FractionalPartsPerUnit = row.FractionalPartsPerUnit,
                            FractionalPartName = row.FractionalPartName,
                            FractionalSalePrice = row.FractionalSalePrice,
                            FractionalSaleCost = row.FractionalSaleCost,
                            IsBaseUnit = row.IsBaseUnit,
                            IsDefaultSaleUnit = row.IsDefaultSaleUnit,
                            IsDefaultPurchaseUnit = row.IsDefaultPurchaseUnit,
                            Unit = new Unit { Name = row.UnitName }
                        },
                        Quantity = row.StockQuantity,
                        PurchasePrice = row.StockPurchasePrice,
                        SalePrice = row.StockSalePrice,
                        ExpiryDate = row.ExpiryDate
                    }).ToList());
                }

                if (searchVersion != _comboSearchVersion)
                    return;

                ProductSuggestions.Clear();
                FocusProductComboSearchBox(combo);
                foreach (var product in matches.OrderBy(p => p.Name))
                {
                    ProductSuggestions.Add(product);
                    FocusProductComboSearchBox(combo);
                }

                combo.IsDropDownOpen = ProductSuggestions.Any();
                RestoreProductSuggestionSelection(combo, selectedProductId, currentColumnIndex);
                FocusProductComboSearchBox(combo);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("تعذر البحث عن الصنف", "Could not search for the item")}: {ex.Message}", UiText.T("خطأ", "Error"));
            }
            finally
            {
                if (lockTaken)
                    _searchLock.Release();
            }
        }

        private static DataGrid? GetProductSuggestionsGrid(ComboBox combo)
        {
            var popup = combo.Template?.FindName("Popup", combo) as Popup;
            return popup?.Child == null
                ? null
                : FindVisualChildren<DataGrid>(popup.Child).FirstOrDefault();
        }

        private void FocusProductSuggestionGrid(ComboBox combo, bool selectFirstWhenInactive)
        {
            Dispatcher.BeginInvoke(() =>
            {
                var grid = GetProductSuggestionsGrid(combo);
                if (grid == null || !ProductSuggestions.Any())
                    return;

                var hasActiveCell = grid.IsKeyboardFocusWithin &&
                                    grid.SelectedItem != null &&
                                    grid.CurrentCell.Column != null;

                if (selectFirstWhenInactive && !hasActiveCell)
                    grid.SelectedIndex = 0;

                if (grid.SelectedItem is not ProductReadDto selectedProduct)
                    return;

                var column = grid.CurrentCell.Column ?? grid.Columns.FirstOrDefault();
                if (column != null)
                {
                    grid.CurrentCell = new DataGridCellInfo(selectedProduct, column);
                    grid.ScrollIntoView(selectedProduct, column);
                }

                grid.Focus();
                Keyboard.Focus(grid);
            }, DispatcherPriority.Input);
        }

        private void FocusProductComboSearchBox(ComboBox combo)
        {
            Dispatcher.BeginInvoke(() =>
            {
                var searchBox = combo.Template?.FindName("PART_EditableTextBox", combo) as TextBox;
                if (searchBox != null)
                {
                    searchBox.Focus();
                    Keyboard.Focus(searchBox);
                    return;
                }

                combo.Focus();
                Keyboard.Focus(combo);
            }, DispatcherPriority.ContextIdle);
        }

        private void RestoreProductSuggestionSelection(
            ComboBox combo,
            int? selectedProductId,
            int? currentColumnIndex)
        {
            var selectedProduct = selectedProductId.HasValue
                ? ProductSuggestions.FirstOrDefault(product => product.Id == selectedProductId.Value)
                : null;
            selectedProduct ??= ProductSuggestions.FirstOrDefault();
            if (selectedProduct == null)
                return;

            combo.SelectedItem = selectedProduct;

            var grid = GetProductSuggestionsGrid(combo);
            if (grid == null)
                return;

            grid.SelectedItem = selectedProduct;
            grid.ScrollIntoView(selectedProduct);

            var column = currentColumnIndex.HasValue
                ? grid.Columns.FirstOrDefault(item => item.DisplayIndex == currentColumnIndex.Value)
                : grid.Columns.FirstOrDefault();
            if (column != null)
                grid.CurrentCell = new DataGridCellInfo(selectedProduct, column);
        }

        private async Task LoadNextProductPageAsync()
        {
            await LoadSellableProductsAsync();

            ProductSuggestions.Clear();
            foreach (var product in Products.Take(ProductDropdownPageSize))
                ProductSuggestions.Add(product);
        }




        private void ProductCombo_Loaded(object sender, RoutedEventArgs e)
        {
            if (sender is ComboBox combo && combo.SelectedItem is ProductReadDto selectedProduct)
                _ = EnsureSelectedProductVisibleAsync(selectedProduct);
        }

        private async void ProductCombo_DropDownOpened(object sender, EventArgs e)
        {
            if (sender is ComboBox combo)
            {
                _productSearchText = string.Empty;
                _productSearchResetTimer.Stop();

                if (!ProductSuggestions.Any())
                {
                    await LoadNextProductPageAsync();
                }

                Dispatcher.BeginInvoke(() =>
                {
                    var popup = combo.Template?.FindName("Popup", combo) as Popup;
                    if (popup?.Child is Border border)
                    {
                        if (_productDropdownScrollViewer != null)
                            _productDropdownScrollViewer.ScrollChanged -= ProductDropdownScrollViewer_ScrollChanged;

                        var scrollViewer = border.Child as ScrollViewer;
                        _productDropdownScrollViewer = scrollViewer;
                        if (_productDropdownScrollViewer != null)
                            _productDropdownScrollViewer.ScrollChanged += ProductDropdownScrollViewer_ScrollChanged;

                        var grid = scrollViewer?.Content as DataGrid;
                        if (grid != null)
                        {
                            grid.MouseDoubleClick -= ProductGrid_MouseDoubleClick;
                            grid.PreviewKeyDown -= ProductGrid_PreviewKeyDown;
                            grid.MouseDoubleClick += ProductGrid_MouseDoubleClick;
                            grid.PreviewKeyDown += ProductGrid_PreviewKeyDown;

                            if (grid.SelectedItem == null && ProductSuggestions.Any())
                                grid.SelectedIndex = 0;

                            if (grid.SelectedItem is ProductReadDto selectedProduct && grid.Columns.Count > 0)
                            {
                                grid.CurrentCell = new DataGridCellInfo(selectedProduct, grid.Columns[0]);
                                grid.ScrollIntoView(selectedProduct, grid.Columns[0]);
                                grid.Focus();
                                Keyboard.Focus(grid);
                            }
                        }
                    }
                }, DispatcherPriority.Loaded);
            }
        }

        private async void ProductDropdownScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (e.VerticalChange <= 0)
                return;

            if (e.VerticalOffset + e.ViewportHeight < e.ExtentHeight - 40)
                return;

            await LoadNextProductPageAsync();
        }

        private void ProductGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (sender is DataGrid grid && grid.SelectedItem is ProductReadDto product)
            {
                SelectProductFromGrid(product, grid);
            }
        }

        private void ProductGrid_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (sender is DataGrid grid)
            {
                if (e.Key == Key.Enter && grid.SelectedItem is ProductReadDto product)
                {
                    e.Handled = true;
                    SelectProductFromGrid(product, grid);
                }
                else if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    var combo = FindParent<ComboBox>(grid);
                    if (combo != null)
                    {
                        combo.IsDropDownOpen = false;
                        combo.Focus();
                    }
                }
            }
        }

        private async void SelectProductFromGrid(ProductReadDto product, DataGrid grid)
        {
            // Find the ComboBox that contains this DataGrid
            var combo = FindParent<ComboBox>(grid);
            if (combo == null) return;

            // Find the InvoiceLineWriteDto from the ComboBox's DataContext
            if (combo.DataContext is not InvoiceLineWriteDto line) return;

            if (product.CurrentStockQuantity <= 0m)
            {
                MessageBox.Show(
                    UiText.T("هذا الصنف غير متوفر حالياً في المخزون.", "This product is currently out of stock."),
                    UiText.T("الصنف غير متوفر", "Product unavailable"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            // Set the selected product
            line.SelectedProduct = product;
            line.ProductId = product.Id;
            line.ProductName = product.Name ?? string.Empty;
            if (line.Quantity <= 0)
                line.Quantity = 1;

            if (!await ApplyLinePricingFromProductAsync(line, product))
            {
                MessageBox.Show(UiText.T("لا توجد وحدات معرفة لهذا الصنف.", "There are no units defined for this item."), UiText.T("تنبيه", "Notice"));
                return;
            }

            // Update ComboBox selection and text
            combo.SelectedItem = product;
            combo.Text = product.Name ?? string.Empty;

            // Close the dropdown
            combo.IsDropDownOpen = false;

            // Commit the edit and move to quantity cell
            var dataGrid = FindParent<DataGrid>(combo);
            if (dataGrid != null)
            {
                try
                {
                    // Commit cell edit
                    dataGrid.CommitEdit(DataGridEditingUnit.Cell, true);

                    // Commit row edit
                    dataGrid.CommitEdit(DataGridEditingUnit.Row, true);

                    Dispatcher.BeginInvoke(() =>
                    {
                        var qtyColumn = FindColumnByHeader(dataGrid, "الكمية");
                        if (qtyColumn != null)
                        {
                            dataGrid.CurrentCell = new DataGridCellInfo(line, qtyColumn);
                            dataGrid.ScrollIntoView(line, qtyColumn);
                            dataGrid.SelectedItem = line;
                            dataGrid.BeginEdit();
                        }
                        RecalculateTotals();
                    }, DispatcherPriority.Background);
                }
                catch (Exception ex)
                {
                    // If commit fails, cancel edit
                    try
                    {
                        dataGrid.CancelEdit(DataGridEditingUnit.Cell);
                        dataGrid.CancelEdit(DataGridEditingUnit.Row);
                    }
                    catch { }
                    System.Diagnostics.Debug.WriteLine($"SelectProductFromGrid commit error: {ex.Message}");
                }
            }
        }

        private async void ProductCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            return;

            if (sender is not ComboBox combo) return;
            if (combo.SelectedItem is not ProductReadDto product) return;

            if (combo.DataContext is not InvoiceLineWriteDto line) return;

            line.SelectedProduct = product;
            line.Quantity = 1;
            if (!await ApplyLinePricingFromProductAsync(line, product))
            {
                MessageBox.Show(UiText.T("لا توجد وحدات معرفة لهذا الصنف.", "There are no units defined for this item."), UiText.T("تنبيه", "Notice"));
                return;
            }

            FocusBarcodeInputDeferred();
        }

        private async void ApplyProduct(ComboBox combo)
        {
            if (combo.SelectedItem is not ProductReadDto product)
                return;

            if (combo.DataContext is not InvoiceLineWriteDto line)
                return;

            line.Quantity = 1;
            if (!await ApplyLinePricingFromProductAsync(line, product))
            {
                MessageBox.Show("لا توجد وحدات معرفة لهذا الصنف.", "تنبيه");
                return;
            }
            RecalculateTotals();

            FocusBarcodeInputDeferred();
        }

        private void FocusQuantityCell(ComboBox combo)
        {
            var grid = FindParent<DataGrid>(combo);
            if (grid == null) return;

            grid.CommitEdit(DataGridEditingUnit.Cell, true);

            grid.Dispatcher.BeginInvoke(() =>
            {
                grid.CurrentCell = new DataGridCellInfo(
                    combo.DataContext,
                    FindColumnByHeader(grid, "الكمية")!
                );

                grid.ScrollIntoView(combo.DataContext, FindColumnByHeader(grid, "الكمية"));
                grid.Focus();
                grid.BeginEdit();
            }, DispatcherPriority.Background);
        }

        private void MoveGridFocusToColumn(DataGrid grid, object item, string headerText)
        {
            var targetColumn = grid.Columns.FirstOrDefault(c => string.Equals(c.Header?.ToString(), headerText, StringComparison.Ordinal));
            if (targetColumn == null)
                return;

            grid.Dispatcher.BeginInvoke(() =>
            {
                grid.CurrentCell = new DataGridCellInfo(item, targetColumn);
                grid.ScrollIntoView(item, targetColumn);
                grid.Focus();
                grid.BeginEdit();
            }, DispatcherPriority.Background);
        }

        private void MoveGridFocusToNextEditableCell(DataGrid grid, object item, int currentColumnIndex, bool isRtl)
        {
            var nextColumnIndex = currentColumnIndex + (isRtl ? 1 : -1);
            while (nextColumnIndex >= 0 && nextColumnIndex < grid.Columns.Count && grid.Columns[nextColumnIndex].IsReadOnly)
                nextColumnIndex += isRtl ? 1 : -1;

            if (nextColumnIndex < 0 || nextColumnIndex >= grid.Columns.Count)
                return;

            var nextCell = new DataGridCellInfo(item, grid.Columns[nextColumnIndex]);
            grid.Dispatcher.BeginInvoke(() =>
            {
                grid.CurrentCell = nextCell;
                grid.ScrollIntoView(item, nextCell.Column);
                grid.Focus();
                grid.BeginEdit();
            }, DispatcherPriority.Background);
        }

        private static T FindParent<T>(DependencyObject child) where T : DependencyObject
        {
            while (child != null)
            {
                if (child is T parent) return parent;
                child = VisualTreeHelper.GetParent(child);
            }
            return null;
        }

        private static IEnumerable<T> FindVisualChildren<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent == null)
                yield break;

            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T typedChild)
                    yield return typedChild;

                foreach (var descendant in FindVisualChildren<T>(child))
                    yield return descendant;
            }
        }



        private void ProductNameTextBox_Loaded(object sender, RoutedEventArgs e)
        {
            if (sender is TextBox tb)
            {
                _currentEditingTextBox = tb; // store reference
                                             // Find the Popup in the same template
                var parentGrid = VisualTreeHelper.GetParent(tb);
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parentGrid); i++)
                {
                    var child = VisualTreeHelper.GetChild(parentGrid, i);
                    if (child is Popup popup && popup.Name == "ProductSuggestionsPopup")
                    {
                        _currentPopup = popup;
                        break;
                    }
                }
            }
        }


        private async void ProductNameTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (sender is not TextBox tb) return;
            if (tb.DataContext is not InvoiceLineWriteDto line) return;

            string text = tb.Text.Trim();
            var searchVersion = ++_popupSearchVersion;
            if (text.Length < 2)
            {
                if (_currentPopup != null) _currentPopup.IsOpen = false;
                return;
            }

            try
            {
                await Task.Delay(300); // debounce
                if (searchVersion != _popupSearchVersion)
                    return;

                var result = await _stockService.GetAllWithFilteringAndIncludeAsync(
                    s => s.Product.Name.Contains(text) || s.Product.ITEMCODE.ToString().Contains(text),
                    new Expression<Func<Stock, object>>[] { s => s.Product, s => s.Product.ProductUnits });

                if (searchVersion != _popupSearchVersion) return;

                var suggestions = result.Data.Select(s => s.Product).Distinct().ToList();

                if (_currentPopup != null && _currentPopup.Child is Border border && border.Child is ListBox listBox)
                {
                    listBox.ItemsSource = suggestions;
                    if (suggestions.Any())
                    {
                        listBox.SelectedIndex = 0;
                        _currentPopup.IsOpen = true;
                    }
                }
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, UiText.T("خطأ", "Error")); }
        }

        private void ProductSuggestionsListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            /*if (sender is not ListBox lb || lb.SelectedItem is not ProductReadDto selectedProduct)
                return;

            if (_currentEditingTextBox == null)
                return;

            if (_currentEditingTextBox.DataContext is not InvoiceLineWriteDto line)
                return;

            try
            {
                // Lookup full product info from stock service
                var result = await _stockService.GetAllWithFilteringAndIncludeAsync(
                    s => s.Product.Id == selectedProduct.Id,
                    new Expression<Func<Stock, object>>[]
                    {
                            s => s.Product,
                            s => s.Product.SubCategory,
                            s => s.Product.Brand,
                            s => s.Product.ProductUnits
                    });

                if (result == null || result.Data == null || !result.Data.Any())
                {
                    MessageBox.Show("الصنف غير موجود", "تنبيه");
                    return;
                }

                var stockItem = result.Data.First().Product;

                // Fill current line (like AddProductToInvoice, but update existing line)
                line.ProductId = stockItem.Id;
                line.ProductName = stockItem.Name;
                var defaultSaleUnit = ProductUnitSelector.GetDefaultSaleUnit(stockItem.ProductUnits);
                line.UnitPrice = defaultSaleUnit?.SalePrice ?? 0;
                line.ProductUnitId = defaultSaleUnit?.Id ?? 0;
                line.Quantity = 1; // default quantity

                // Close popup
                _currentPopup.IsOpen = false;

                // Commit current edits
                InvoiceGrid.CommitEdit(DataGridEditingUnit.Cell, true);
                InvoiceGrid.CommitEdit(DataGridEditingUnit.Row, true);

                // Move focus to Quantity column
                var quantityColumn = InvoiceGrid.Columns.FirstOrDefault(c => c.Header.ToString().Contains("الكمية"));
                if (quantityColumn != null)
                {
                    InvoiceGrid.CurrentCell = new DataGridCellInfo(line, quantityColumn);
                    InvoiceGrid.ScrollIntoView(line, quantityColumn);
                    InvoiceGrid.Focus();
                    InvoiceGrid.BeginEdit();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "خطأ");
            }*/
        }
        private async void ProductSuggestionsListBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (sender is not ListBox lb) return;

            if (e.Key == Key.Enter && lb.SelectedItem is ProductReadDto product)
            {
                e.Handled = true;
                await SelectProduct(product);
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                _currentPopup.IsOpen = false;
                _currentEditingTextBox?.Focus();
            }
        }
        private async void ProductSuggestionsListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (sender is ListBox lb && lb.SelectedItem is ProductReadDto product)
            {
                await SelectProduct(product);
            }
        }


        private void ProductNameTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (_currentPopup == null || !_currentPopup.IsOpen)
                return;

            if (_currentPopup.Child is not Border border ||
                border.Child is not ListBox listBox ||
                listBox.Items.Count == 0)
                return;

            switch (e.Key)
            {
                case Key.Down:
                    e.Handled = true;
                    listBox.Focus();
                    listBox.SelectedIndex = Math.Min(
                        listBox.SelectedIndex + 1,
                        listBox.Items.Count - 1);
                    listBox.ScrollIntoView(listBox.SelectedItem);
                    break;

                case Key.Up:
                    e.Handled = true;
                    listBox.Focus();
                    listBox.SelectedIndex = Math.Max(
                        listBox.SelectedIndex - 1,
                        0);
                    listBox.ScrollIntoView(listBox.SelectedItem);
                    break;

                case Key.Enter:
                    e.Handled = true;
                    if (listBox.SelectedItem != null)
                    {
                        _ = SelectProduct((ProductReadDto)listBox.SelectedItem);
                    }
                    break;

                case Key.Escape:
                    e.Handled = true;
                    _currentPopup.IsOpen = false;
                    _currentEditingTextBox?.Focus();
                    break;
            }
        }


        private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T t) return t;
                var result = FindVisualChild<T>(child);
                if (result != null) return result;
            }
            return null;
        }
        private async void InvoiceGrid_PreparingCellForEdit(object sender, DataGridPreparingCellForEditEventArgs e)
        {
            if (HeaderMatches(e.Column, "الصنف"))
            {
                if (e.EditingElement is ComboBox combo)
                {
                    // Set the Text property based on ProductName
                    if (e.Row.DataContext is InvoiceLineWriteDto line)
                    {
                        if (line.SelectedProduct != null)
                        {
                            combo.Text = line.SelectedProduct.Name;
                            combo.SelectedItem = line.SelectedProduct;
                        }
                        else if (!string.IsNullOrEmpty(line.ProductName))
                        {
                            combo.Text = line.ProductName;
                        }
                        else
                        {
                            combo.Text = string.Empty;
                        }
                    }

                    // Open dropdown after a short delay to allow text to be set
                    Dispatcher.BeginInvoke(() =>
                    {
                        combo.IsDropDownOpen = true;
                        combo.Focus();
                    }, DispatcherPriority.Loaded);
                }
            }

            if (HeaderMatches(e.Column, "الوحدة") &&
                e.EditingElement is ComboBox unitCombo &&
                e.Row.DataContext is InvoiceLineWriteDto unitLine)
            {
                var units = await GetAvailableUnitsForProductAsync(unitLine.ProductId);

                _suppressUnitSelectionChanged = true;
                unitCombo.ItemsSource = units;
                unitCombo.SelectedValue = unitLine.ProductUnitId > 0
                    ? unitLine.ProductUnitId
                    : ProductUnitSelector.GetDefaultSaleUnit(units)?.Id ?? 0;

                Dispatcher.BeginInvoke(() =>
                {
                    _suppressUnitSelectionChanged = false;
                    unitCombo.IsDropDownOpen = true;
                    unitCombo.Focus();
                }, DispatcherPriority.Loaded);
            }

            if ((HeaderMatches(e.Column, "الكمية") ||
                 HeaderMatches(e.Column, "السعر")) &&
                e.EditingElement is TextBox numericTextBox)
            {
                numericTextBox.FlowDirection = FlowDirection.LeftToRight;
                numericTextBox.TextAlignment = TextAlignment.Left;
                numericTextBox.Language = XmlLanguage.GetLanguage("en-US");
                numericTextBox.PreviewKeyDown -= NumericEditor_PreviewKeyDown;
                numericTextBox.PreviewKeyDown += NumericEditor_PreviewKeyDown;
                numericTextBox.PreviewTextInput -= NumericEditor_PreviewTextInput;
                numericTextBox.PreviewTextInput += NumericEditor_PreviewTextInput;
            }
        }

        private void NumericEditor_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (sender is not TextBox textBox)
                return;

            if (ReferenceEquals(textBox, DiscountTextBox) && e.Key == Key.Enter)
            {
                var applied = ApplyInvoiceDiscountInput();
                RecalculateTotals();
                if (applied)
                {
                    _skipNextInvoiceDiscountLostFocus = true;
                    FocusBarcodeGridCellDeferred();
                }
                e.Handled = true;
                return;
            }

            if (e.Key is Key.Decimal or Key.OemPeriod or Key.OemComma)
            {
                InsertDecimalSeparator(textBox);
                e.Handled = true;
            }
        }

        private void NumericEditor_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            if (sender is not TextBox textBox)
                return;

            if (string.Equals(textBox.Tag?.ToString(), "Discount", StringComparison.OrdinalIgnoreCase))
            {
                var input = e.Text ?? string.Empty;
                if (input.Contains('%'))
                {
                    var current = textBox.Text ?? string.Empty;
                    var caretAtEnd = textBox.SelectionStart + textBox.SelectionLength >= current.Length;
                    e.Handled = current.Contains('%') || !caretAtEnd;
                    return;
                }

                if (!string.IsNullOrWhiteSpace(input) && input.Any(ch => !char.IsDigit(ch)))
                {
                    InsertDecimalSeparator(textBox);
                    e.Handled = true;
                }
                return;
            }

            if (!string.IsNullOrWhiteSpace(e.Text) &&
                e.Text.Any(ch => !char.IsDigit(ch)))
            {
                InsertDecimalSeparator(textBox);
                e.Handled = true;
            }
        }

        private void ApplyDiscountEditorValue(TextBox textBox, InvoiceLineWriteDto line)
        {
            var rawDiscount = textBox.Text.Trim();
            if (_invoiceDiscountRows.ContainsKey(line) &&
                string.Equals(rawDiscount, line.LineDiscountInput.Trim(), StringComparison.Ordinal))
                return;
            var isPercentage = rawDiscount.EndsWith('%');
            var enteredDiscount = isPercentage ? rawDiscount[..^1].Trim() : rawDiscount;
            var grossLineTotal = Math.Abs(line.Quantity * line.UnitPrice);

            if (!TryParseDecimalInput(enteredDiscount, out var discountValue) || discountValue < 0m)
            {
                textBox.Text = line.LineDiscountInput;
                return;
            }

            var discountAmount = isPercentage
                ? Math.Round(grossLineTotal * discountValue / 100m, 3, MidpointRounding.AwayFromZero)
                : Math.Round(discountValue, 3, MidpointRounding.AwayFromZero);
            if ((isPercentage && discountValue > 100m) || (!isPercentage && discountAmount > grossLineTotal))
            {
                textBox.Text = line.LineDiscountInput;
                return;
            }

            // Product-line discounts may not reduce the selling price below
            // the recorded unit cost. This rule applies only to the line
            // editor; invoice-level discounts are handled independently.
            var maximumDiscountAmount = Math.Max(0m,
                grossLineTotal - Math.Max(0m, line.Quantity * line.UnitCost));
            if (discountAmount > maximumDiscountAmount)
            {
                MessageBox.Show(
                    UiText.T("لا يمكن أن يتجاوز خصم الصنف هامش الربح المتاح.",
                        "The product discount cannot exceed the available profit margin."),
                    UiText.T("الخصم يتجاوز التكلفة", "Discount exceeds cost"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                textBox.Text = line.LineDiscountInput;
                return;
            }

            var candidateDiscountPercent = grossLineTotal <= 0m
                ? 0m
                : Math.Round(discountAmount / grossLineTotal * 100m, 3, MidpointRounding.AwayFromZero);
            if (IsLineDiscountBlocked(line, candidateDiscountPercent))
            {
                textBox.Text = line.LineDiscountInput;
                return;
            }

            DetachDistributedInvoiceDiscount(line);
            line.LineDiscountIsPercentage = isPercentage;
            line.LineDiscountAmount = discountAmount;
            line.LineDiscountInput = isPercentage
                ? $"{discountValue:0.000}%"
                : $"{discountAmount:0.000}";
            textBox.Text = line.LineDiscountInput;
        }

        private void DiscountEditor_LostFocus(object sender, RoutedEventArgs e)
        {
            if (sender is not TextBox textBox || textBox.DataContext is not InvoiceLineWriteDto line)
                return;

            ApplyDiscountEditorValue(textBox, line);
            RecalculateLineFromCurrentValues(line);
            RecalculateTotals();
        }

        private static void InsertDecimalSeparator(TextBox textBox)
        {
            var text = textBox.Text ?? string.Empty;
            var selectionStart = textBox.SelectionStart;
            var selectionLength = textBox.SelectionLength;
            var decimalSeparator = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;

            if (string.IsNullOrEmpty(decimalSeparator))
                decimalSeparator = ".";

            var textWithoutSelection = selectionLength > 0
                ? text.Remove(selectionStart, selectionLength)
                : text;

            if (textWithoutSelection.Contains('.') ||
                textWithoutSelection.Contains(',') ||
                textWithoutSelection.Contains(decimalSeparator))
            {
                return;
            }

            var updatedText = selectionLength > 0
                ? text.Remove(selectionStart, selectionLength).Insert(selectionStart, decimalSeparator)
                : text.Insert(selectionStart, decimalSeparator);

            textBox.Text = updatedText;
            textBox.SelectionStart = selectionStart + decimalSeparator.Length;
            textBox.SelectionLength = 0;
        }

        private ProductReadDto? ResolveProductForLine(InvoiceLineWriteDto line)
        {
            return line.SelectedProduct
                   ?? Products.FirstOrDefault(product => product.Id == line.ProductId);
        }

        private async Task<ProductReadDto?> ResolveProductForLineAsync(InvoiceLineWriteDto line)
        {
            var cachedProduct = ResolveProductForLine(line);
            if (cachedProduct != null)
                return cachedProduct;

            if (line.ProductId <= 0)
                return null;

            try
            {
                var result = await _productService.GetByIdAsync(line.ProductId);
                return result?.Data;
            }
            catch
            {
                return null;
            }
        }

        private async void InvoiceUnitCombo_Loaded(object sender, RoutedEventArgs e)
        {
            if (sender is not ComboBox combo ||
                combo.DataContext is not InvoiceLineWriteDto line)
            {
                return;
            }

            var units = await GetAvailableUnitsForProductAsync(line.ProductId);

            _suppressUnitSelectionChanged = true;
            combo.ItemsSource = units;
            combo.SelectedValue = line.ProductUnitId > 0
                ? line.ProductUnitId
                : ProductUnitSelector.GetDefaultSaleUnit(units)?.Id ?? 0;
            _suppressUnitSelectionChanged = false;

            if (ReferenceEquals(_openUnitListForLine, line))
            {
                _openUnitListForLine = null;
                if (combo.IsLoaded)
                    UnitListKeyboard.Open(combo);
            }
        }

        private async void InvoiceUnitCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (sender is not ComboBox combo ||
                combo.DataContext is not InvoiceLineWriteDto line)
            {
                return;
            }

            if (_suppressUnitSelectionChanged)
                return;

            if (combo.SelectedValue is not int selectedUnitId || selectedUnitId <= 0)
                return;

            var product = ResolveProductForLine(line)
                         ?? await ResolveProductForLineAsync(line);
            if (product == null)
                return;

            try
            {
                var lotExpiryDate = line.ExpiryDate;
                var previousFactor = line.QuantityPerUnitSnapshot;
                if (!await ApplyLinePricingFromProductAsync(line, product, selectedUnitId))
                    return;

                // The chosen lot stays on the line; only the unit it is counted in changes.
                if (line.PreferredStockLotId is > 0)
                {
                    line.ExpiryDate = lotExpiryDate;
                    if (previousFactor > 0m && line.QuantityPerUnitSnapshot > 0m)
                        line.PreferredLotQuantity = line.PreferredLotQuantity * previousFactor / line.QuantityPerUnitSnapshot;
                }

                // A decimal quantity counts strips of the previous unit (0.002 = 2 strips) and
                // means nothing for the new one, so continue with whole units.
                var hadPartialQuantity = line.PartialSaleResolved;
                if (hadPartialQuantity)
                {
                    line.PartialSaleResolved = false;
                    line.Quantity = Math.Max(1m, decimal.Truncate(line.Quantity));
                    RecalculateLineFromCurrentValues(line);
                }

                RecalculateTotals();

                // Pricing takes a moment: when the keyboard has already moved to another cell, the
                // list is gone and the edit open now is that cell's, so it is left alone.
                if (combo.IsLoaded)
                {
                    InvoiceGrid.CommitEdit(DataGridEditingUnit.Cell, true);
                    InvoiceGrid.CommitEdit(DataGridEditingUnit.Row, true);
                }

                if (hadPartialQuantity)
                {
                    MessageBox.Show(
                        UiText.T(
                            $"كان السطر يحتوي على كمية جزئية، فأصبحت الكمية {line.Quantity:0} بالوحدة الجديدة ({line.UnitNameSnapshot}). راجع الكمية قبل إكمال البيع.",
                            $"The line had a partial quantity, so the quantity is now {line.Quantity:0} in the new unit ({line.UnitNameSnapshot}). Check it before finishing the sale."),
                        UiText.T("تنبيه", "Notice"));
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"{UiText.T("تعذر تحديث الوحدة", "Could not update the unit")}: {ex.Message}",
                    UiText.T("خطأ", "Error"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void ProductCombo_LostFocus(object sender, RoutedEventArgs e)
        {
            if (sender is ComboBox combo)
            {
                combo.IsDropDownOpen = false;
            }
        }

        private async Task SelectProduct(ProductReadDto selectedProduct)
        {
            if (_currentEditingTextBox?.DataContext is not InvoiceLineWriteDto line)
                return;

            line.Quantity = 1;
            if (!await ApplyLinePricingFromProductAsync(line, selectedProduct))
            {
                MessageBox.Show(UiText.T("لا توجد وحدات معرفة لهذا الصنف.", "There are no units defined for this item."), UiText.T("تنبيه", "Notice"));
                return;
            }
            RecalculateTotals();

            _currentPopup.IsOpen = false;

            InvoiceGrid.CommitEdit(DataGridEditingUnit.Cell, true);
            InvoiceGrid.CommitEdit(DataGridEditingUnit.Row, true);

            FocusBarcodeInputDeferred();
        }

        // ===================== PRODUCT SEARCH UI AND CELL EDITORS =====================
        // Search by name cell.

        #endregion
        #region Payment and financial posting

        private void CommitActiveInvoiceEdits()
        {
            try
            {
                InvoiceGrid.CommitEdit(DataGridEditingUnit.Cell, true);
                InvoiceGrid.CommitEdit(DataGridEditingUnit.Row, true);
            }
            catch (InvalidOperationException)
            {
                // There may be no active grid edit; keep the current values.
            }
        }

        private void ShowPaymentValidationMessage(
            string message,
            string title,
            MessageBoxButton buttons = MessageBoxButton.OK,
            MessageBoxImage image = MessageBoxImage.Warning)
        {
            _loading.Hide();
            MessageBox.Show(message, title, buttons, image);
        }

        private static string GetPaymentTypeDisplayName(PaymentType paymentType) => paymentType switch
        {
            PaymentType.Cash => UiText.T("نقدي", "Cash"),
            PaymentType.Visa => "Visa",
            PaymentType.Master => "Master",
            PaymentType.Debit => UiText.T("تحويل بنكي", "Bank transfer"),
            PaymentType.Check => UiText.T("شيك", "Check"),
            PaymentType.MobilePayment => UiText.T("دفع إلكتروني", "Mobile payment"),
            PaymentType.Credit => UiText.T("آجل", "Credit"),
            _ => paymentType.ToString()
        };

        private async Task<bool> ConfirmReturnPasswordAtCompletionAsync()
        {
            var currentUser = _userSession.CurrentUser;
            if (currentUser == null)
                return false;

            if (!await _refundAuthorizationCodeService.IsConfiguredAsync())
            {
                MessageBox.Show(
                    UiText.T("لم يتم إعداد رمز المرتجع. يرجى إعداده من الإعدادات أولاً.", "No refund code is configured. Set it from Settings first."),
                    UiText.T("إعداد مطلوب", "Configuration required"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return false;
            }

            var prompt = new Window
            {
                Title = UiText.T("تأكيد كلمة مرور الإرجاع", "Return password confirmation"),
                Width = 390,
                Height = 250,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                ResizeMode = ResizeMode.NoResize,
                WindowStyle = WindowStyle.ToolWindow,
                FlowDirection = FlowDirection.RightToLeft
            };

            var code = new PasswordBox
            {
                Margin = new Thickness(0, 0, 0, 12),
                Height = 32
            };
            var message = new TextBlock
            {
                Text = UiText.T(
                    "أدخل اسم مستخدم وكلمة مرور المدير أو المسؤول لإتمام عملية الإرجاع.",
                    "Enter an Admin or Manager username and password to complete the return."),
                TextWrapping = TextWrapping.Wrap
            };
            prompt.Title = UiText.T("تأكيد رمز المرتجع", "Refund code confirmation");
            message.Text = UiText.T(
                "أدخل رمز المرتجع المستقل لإتمام عملية الإرجاع.",
                "Enter the dedicated refund code to complete the return.");
            var confirm = new Button
            {
                Content = UiText.T("تأكيد", "Confirm"),
                Width = 100,
                Margin = new Thickness(0, 0, 8, 0),
                IsDefault = true
            };
            var cancel = new Button
            {
                Content = UiText.T("إلغاء", "Cancel"),
                Width = 100,
                IsCancel = true
            };
            var buttons = new StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            buttons.Children.Add(confirm);
            buttons.Children.Add(cancel);

            var panel = new StackPanel { Margin = new Thickness(18) };
            panel.Children.Add(message);
            panel.Children.Add(code);
            panel.Children.Add(buttons);
            prompt.Content = panel;

            confirm.Click += async (_, _) =>
            {
                confirm.IsEnabled = false;
                try
                {
                    prompt.DialogResult = await _refundAuthorizationCodeService.ValidateCodeAsync(code.Password);
                }
                finally
                {
                    if (prompt.IsVisible)
                        confirm.IsEnabled = true;
                }
            };
            cancel.Click += (_, _) => prompt.DialogResult = false;
            prompt.Loaded += (_, _) => code.Focus();

            var accepted = prompt.ShowDialog() == true;
            if (!accepted)
            {
                MessageBox.Show(
                    UiText.T("كلمة المرور غير صحيحة أو تم إلغاء العملية.", "The password is incorrect or the operation was cancelled."),
                    UiText.T("تم رفض الإرجاع", "Return denied"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }

            return accepted;
        }

        private async Task ProcessPaymentAsync(PaymentType paymentType)
        {
            if (_posInsuranceDetails != null && !_insurancePaymentReady)
            { await OpenInsurancePaymentAsync(); return; }
            if (_isProcessingPayment)
                return;

            CommitActiveInvoiceEdits();
            if (DiscountTextBox.IsKeyboardFocusWithin && !ApplyInvoiceDiscountInput())
                return;
            if (!ValidateDistributedInvoiceDiscount())
                return;
            if (!await EnsureAllFractionalSalesConfiguredAsync())
                return;

            _isProcessingPayment = true;
            var loadingShown = false;
            try
            {
                var timing = System.Diagnostics.Stopwatch.StartNew();
                var stepTiming = System.Diagnostics.Stopwatch.StartNew();

                void HideLoadingForDialog()
                {
                    if (loadingShown)
                    {
                        _loading.Hide();
                        loadingShown = false;
                    }
                }

                void ShowLoadingForWork()
                {
                    _loading.Show();
                    loadingShown = true;
                }

                void StopForValidationMessage()
                {
                    HideLoadingForDialog();
                }

                // Commit an active return-quantity cell before reading the invoice total.
                // Otherwise a cashier can click a payment button while the DataGrid still
                // contains the old zero quantity.
                InvoiceGrid.CommitEdit(DataGridEditingUnit.Cell, true);
                InvoiceGrid.CommitEdit(DataGridEditingUnit.Row, true);
                if (_currentInvoice.InvoiceType is InvoiceType.Return or InvoiceType.PurchaseReturn)
                    RecalculateTotals();

                if (_currentInvoice.InvoiceType is InvoiceType.Return or InvoiceType.PurchaseReturn)
                {
                    HideLoadingForDialog();
                    if (paymentType == PaymentType.Credit ||
                        _currentInvoice.Payments?.Any(payment => payment.PaymentType == PaymentType.Credit && payment.Amount > 0m) == true)
                    {
                        ShowPaymentValidationMessage(
                            UiText.T("Credit payment is not allowed for returns.", "Credit payment is not allowed for returns."),
                            UiText.T("Invalid refund payment method", "Invalid refund payment method"));
                        return;
                    }

                    if (_returnPaymentLimits == null || !_returnPaymentLimits.ContainsKey(paymentType))
                    {
                        var allowedMethods = _returnPaymentLimits?.Keys
                            .Select(GetPaymentTypeDisplayName)
                            .ToList() ?? new List<string>();
                        ShowPaymentValidationMessage(
                            UiText.T(
                                $"طريقة الدفع المختارة غير موجودة في الفاتورة الأصلية. الطرق المسموحة: {string.Join("، ", allowedMethods)}.",
                                $"The selected payment method was not used on the original invoice. Allowed methods: {string.Join(", ", allowedMethods)}."),
                            UiText.T("طريقة دفع غير صحيحة", "Invalid payment method"));
                        return;
                    }

                    if (!await ConfigureReturnPaymentAllocationsAsync(paymentType))
                        return;

                    paymentType = _currentInvoice.PaymentType ?? paymentType;
                }

                _currentInvoice.PaymentType = paymentType;

                // 1. Validate draft lines, return rules, and cashier session.
                RecalculateTotals();
                if (!CanSaveInvoice())
                {
                    StopForValidationMessage();
                    return;
                }

                StopForValidationMessage();
                if (MessageBox.Show(
                        UiText.T("هل تريد حفظ فاتورة البيع؟", "Do you want to save the sales invoice?"),
                        UiText.T("تأكيد الحفظ", "Confirm save"),
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return;

                if ((_currentInvoice.InvoiceType is InvoiceType.Return or InvoiceType.PurchaseReturn) &&
                    !_returnPasswordConfirmed)
                {
                    if (!await ConfirmReturnPasswordAtCompletionAsync())
                        return;

                    _returnPasswordConfirmed = true;
                }

                ShowLoadingForWork();
                if (!await ValidateReturnOrExchangeAgainstOriginalInvoiceAsync())
                {
                    StopForValidationMessage();
                    return;
                }

                ShowLoadingForWork();
                if (!TryGetActiveCashierSession(out var session))
                {
                    StopForValidationMessage();
                    return;
                }

                ShowLoadingForWork();
                LogPosTiming("payment validation", timing, stepTiming);
                ShowLoadingForWork();
                LogPosTiming("stock validation", timing, stepTiming);

                if (!await ValidateStockAvailabilityAsync())
                {
                    StopForValidationMessage();
                    FocusBarcodeGridCellDeferred();
                    return;
                }

                // 2. Prepare lines, expand FEFO allocations, and calculate final amounts.
                PrepareInvoiceForSave();
                // Preserve the already-calculated invoice total, including line and
                // invoice discounts, before FEFO expansion creates replacement lines.
                // The expanded lines are used for stock/accounting details, but must
                // not replace the authoritative checkout total.
                var preparedInvoiceTotal = _currentInvoice.TotalAmount;
#if DEBUG
                foreach (var line in _invoiceLines.Where(line => line.ProductId > 0))
                {
                    PosPerformanceLogger.WriteQuantityTrace("pos.before_fefo", line.ProductId, line.ProductUnitId,
                        line.Quantity, line.BaseQuantity, line.QuantityPerUnitSnapshot,
                        $"invoice_number={_currentInvoice.InvoiceNumber}\tpartial_resolved={line.PartialSaleResolved}\tparts_per_unit={line.ProductUnit?.FractionalPartsPerUnit}\tlot_id={line.PreferredStockLotId}");
                }
#endif
                var expandedLines = await ExpandInvoiceLinesByFefoAsync(_invoiceLines);
                if (expandedLines == null)
                {
                    StopForValidationMessage();
                    return;
                }

                if (_currentInvoice.InvoiceType == InvoiceType.Sale &&
                    !ConfirmExpiredSaleLines(expandedLines))
                {
                    StopForValidationMessage();
                    return;
                }

                ShowLoadingForWork();
                LogPosTiming("FEFO expansion", timing, stepTiming);
                _currentInvoice.InvoiceLines = expandedLines;
                var signlessPurchaseReturn = _currentInvoice.InvoiceType == InvoiceType.PurchaseReturn;
                _currentInvoice.SubTotal = signlessPurchaseReturn
                    ? Math.Abs(expandedLines.Sum(l => l.LineSubTotal))
                    : expandedLines.Sum(l => l.LineSubTotal);
                _currentInvoice.TotalTax = signlessPurchaseReturn
                    ? Math.Abs(expandedLines.Sum(l => l.TaxAmount))
                    : expandedLines.Sum(l => l.TaxAmount);
                _currentInvoice.TotalCOGS = signlessPurchaseReturn
                    ? Math.Abs(expandedLines.Sum(l => l.Quantity * l.UnitCost))
                    : expandedLines.Sum(l => l.Quantity * l.UnitCost);
                _currentInvoice.NetSales = _currentInvoice.SubTotal - (_currentInvoice.DiscountAmount ?? 0m);
                _currentInvoice.GrossProfit = _currentInvoice.NetSales - _currentInvoice.TotalCOGS;
                _currentInvoice.TotalAmount = signlessPurchaseReturn
                    ? Math.Abs(preparedInvoiceTotal)
                    : preparedInvoiceTotal;

                // 3. Collect check details and validate credit-customer requirements.
                var checkAllocation = _currentInvoice.Payments?.FirstOrDefault(payment => payment.PaymentType == PaymentType.Check);
                if (checkAllocation != null)
                {
                    HideLoadingForDialog();
                    if (!await CaptureCheckDetailsAsync(checkAllocation.Amount))
                        return;

                    ShowLoadingForWork();
                }

                if (paymentType == PaymentType.Credit ||
                    _currentInvoice.Payments?.Any(payment => payment.PaymentType == PaymentType.Credit && payment.Amount > 0m) == true)
                {
                    if (CustomerComboBox.SelectedItem is not UserReadDto)
                    {
                        ShowPaymentValidationMessage(
                            UiText.T("يرجى اختيار الزبون قبل إنشاء فاتورة آجل.", "Please select a customer before creating a credit invoice."),
                            UiText.T("تنبيه", "Notice"));
                        return;
                    }

                    ShowLoadingForWork();
                    if (!await EnsureCustomerCreditAllowedAsync(_currentInvoice.TotalAmount))
                        return;

                    ShowLoadingForWork();
                }

                if (_returnOriginalInvoice?.IsInsuranceSale == true && _currentInvoice.InvoiceType == InvoiceType.Return)
                {
                    HideLoadingForDialog();
                    if (!await ConfirmInsuranceReturnAsync())
                        return;
                    ShowLoadingForWork();
                }
                else
                {
                    AddReturnPaymentMethodAuditNote();
                }

                // 4. Complete the atomic checkout, then print and reset the draft.
                _currentInvoice.DeferAccountingPosting = true;
                _loading.UpdateProgress(
                    85,
                    UiText.T("جاري حفظ الفاتورة...", "Saving the invoice..."),
                    UiText.T("يرجى الانتظار قليلاً", "Please wait a moment"));
                var checkoutResult = await _saleCheckoutService.CompleteAsync(new SaleCheckoutRequest
                {
                    Invoice = _currentInvoice,
                    InsuranceDetails = _posInsuranceDetails,
                    Session = session,
                    StockMovementsFactory = savedInvoiceId => BuildPosStockMovements(expandedLines, savedInvoiceId, session),
                    // This screen queues the stock summary refresh itself, right after the checkout.
                    RefreshStockSummaries = false
                });
                LogPosTiming("sale checkout", timing, stepTiming);
                if (!checkoutResult.Success || checkoutResult.Data == null)
                {
                    HideLoadingForDialog();
                    MessageBox.Show(checkoutResult.Message ?? UiText.T("فشل حفظ الفاتورة", "Failed to save the invoice."), UiText.T("خطأ", "Error"));
                    return;
                }

                EnqueueCatalogRefreshAfterCheckout(expandedLines);

                if (_activeCustomerRequestSale != null)
                {
                    var soldQuantities = _activeCustomerRequestSale.Lines
                        .GroupBy(x => x.RequestLineId)
                        .ToDictionary(x => x.Key, x => x.Sum(y => y.Quantity));
                    await _customerRequestService.MarkSoldAsync(_activeCustomerRequestSale.RequestId, soldQuantities);
                    _activeCustomerRequestSale = null;
                }

                _lastSavedInvoice = null;

                HideLoadingForDialog();
                MessageBox.Show(
                    paymentType == PaymentType.Credit
                        ? UiText.T("تم حفظ الفاتورة الآجلة بنجاح ✅", "The credit invoice was saved successfully.")
                        : UiText.T("تم حفظ الفاتورة، وسيتم تسجيل الحركة المالية تلقائياً ✅", "The invoice was saved; the financial transaction will be posted automatically."),
                    UiText.T("نجاح", "Success"));

                // JoFotara POS submission is temporarily disabled while the
                // accountant finalizes the integration configuration. The
                // settings and submission service remain available for reactivation.

                var printChoice = MessageBox.Show(
                    UiText.T("هل تريد طباعة الفاتورة الصغيرة؟", "Do you want to print the small invoice?"),
                    UiText.T("طباعة الفاتورة", "Print invoice"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question,
                    MessageBoxResult.No);

                if (printChoice == MessageBoxResult.Yes)
                    await PrintSavedSmallInvoiceAsync(checkoutResult.Data.SavedInvoice.Id);

                ResetPOS();
                FocusBarcodeGridCellDeferred();
            }
            catch (Exception ex)
            {
                if (loadingShown)
                {
                    _loading.Hide();
                    loadingShown = false;
                }
                MessageBox.Show($"{UiText.T("تعذر إتمام عملية الدفع", "Could not complete the payment")}: {ex.Message}", UiText.T("خطأ", "Error"));
            }
            finally
            {
                if (loadingShown)
                    _loading.Hide();

                _isProcessingPayment = false;
            }
        }

        private void EnqueueCatalogRefreshAfterCheckout(IEnumerable<InvoiceLineWriteDto> lines)
        {
            var productIds = lines
                .Select(line => line.ProductId)
                .Where(productId => productId > 0)
                .Distinct()
                .ToList();

            if (productIds.Count == 0)
                return;

            try
            {
                var refreshQueue = _serviceProvider.GetRequiredService<
                    RaccoonWarehouse.Application.Service.Stocks.IPosProductCatalogRefreshQueue>();
                // The invoice transaction has already committed. Queue only the
                // affected products so the POS can finish immediately while the
                // dedicated refresh worker updates stock summaries and the shared
                // catalog cache without blocking the UI thread.
                refreshQueue.Enqueue(productIds, refreshStockSummary: true);
            }
            catch (Exception ex)
            {
                // The invoice is already committed. Failure to enqueue a derived
                // cache refresh must not make a successful sale look like a failed
                // checkout.
                System.Diagnostics.Debug.WriteLine($"[POS catalog refresh] Failed to enqueue targeted refresh: {ex}");
            }
        }

        private async Task AskToSubmitToJordanEInvoiceAsync(int invoiceId)
        {
            var choice = MessageBox.Show(
                UiText.T("هل تريد إرسال هذه الفاتورة إلى نظام الفوترة الوطني؟", "Do you want to submit this invoice to JoFotara?"),
                UiText.T("الفوترة الوطنية", "National e-invoicing"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (choice != MessageBoxResult.Yes)
                return;

            try
            {
                _loading.Show();
                _loading.UpdateProgress(0, UiText.T("جاري إرسال الفاتورة...", "Submitting invoice..."), UiText.T("جوافوترة", "JoFotara"));
                var result = await _jordanEInvoiceService.SubmitAsync(invoiceId);
                _loading.Hide();

                MessageBox.Show(
                    result.Success
                        ? result.Message
                        : UiText.T($"تم حفظ الفاتورة لكن فشل الإرسال:\n{result.Message}", $"The invoice was saved, but JoFotara submission failed:\n{result.Message}"),
                    result.Success
                        ? UiText.T("تم الإرسال", "Submitted")
                        : UiText.T("فشل الإرسال", "Submission failed"),
                    MessageBoxButton.OK,
                    result.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                _loading.Hide();
                MessageBox.Show(
                    UiText.T($"تم حفظ الفاتورة لكن حدث خطأ أثناء الإرسال:\n{ex.Message}", $"The invoice was saved, but submission failed:\n{ex.Message}"),
                    UiText.T("فشل الإرسال", "Submission failed"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private static void LogPosTiming(
            string step,
            System.Diagnostics.Stopwatch totalTiming,
            System.Diagnostics.Stopwatch stepTiming)
        {
            var stepMilliseconds = stepTiming.ElapsedMilliseconds;
            var totalMilliseconds = totalTiming.ElapsedMilliseconds;
            PosPerformanceLogger.Write(step, stepMilliseconds, totalMilliseconds);
            System.Diagnostics.Debug.WriteLine($"[POS timing] {step}: {stepMilliseconds} ms (total {totalMilliseconds} ms)");
            stepTiming.Restart();
        }

        private bool ConfirmExpiredSaleLines(IEnumerable<InvoiceLineWriteDto> lines)
        {
            var today = DateTime.Today;
            var expiredLines = lines
                .Where(line => line.ExpiryDate != default && line.ExpiryDate.Date < today)
                .GroupBy(line => new
                {
                    ProductId = line.ProductId,
                    ProductName = line.ProductName ?? "Unknown product",
                    ExpiryDate = line.ExpiryDate.Date
                })
                .Select(group => group.Key)
                .ToList();

            if (expiredLines.Count == 0)
                return true;

            _loading.Hide();
            var details = string.Join(
                Environment.NewLine,
                expiredLines.Select(item =>
                    $"- {item.ProductName} ({item.ExpiryDate:yyyy-MM-dd})"));

            var result = MessageBox.Show(
                UiText.T(
                    $"يوجد صنف منتهي الصلاحية في الفاتورة:\n{details}\n\nهل تريد المتابعة في البيع؟",
                    $"This sale contains expired product(s):\n{details}\n\nDo you want to continue the sale?"),
                UiText.T("تحذير انتهاء الصلاحية", "Expired product warning"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);

            return result == MessageBoxResult.Yes;
        }

        private async Task<bool> CaptureCheckDetailsAsync(decimal invoiceAmount)
        {
            var dialog = new CheckDetailsWindow(invoiceAmount, _currentInvoice.Checks?.ToList())
            {
                Owner = this
            };

            if (dialog.ShowDialog() != true)
                return false;

            _currentInvoice.Checks = dialog.ResultChecks.ToList();
            await Task.CompletedTask;
            return true;
        }
        #region Legacy disabled financial-posting code
        // Disabled legacy implementation retained temporarily for historical reference.
        #if false
        private FinancialSourceType MapSourceTypeByInvoiceType(InvoiceType invoiceType)
        {
            return invoiceType switch
            {
                InvoiceType.Sale => FinancialSourceType.PosSaleInvoice,
                InvoiceType.Return => FinancialSourceType.SaleReturn,
                InvoiceType.Exchange => FinancialSourceType.PosSaleInvoice, // أو SaleInvoice إذا بتحب
                _ => FinancialSourceType.Manual
            };
        }

        private TransactionDirection ResolveDirection(InvoiceType invoiceType, decimal totalAmount)
        {
            // Return دائماً Refund = OUT
            if (invoiceType == InvoiceType.Return)
                return TransactionDirection.Out;

            // Exchange يعتمد على الإشارة: + يعني الزبون دفع، - يعني رجعت له
            if (invoiceType == InvoiceType.Exchange)
                return totalAmount >= 0 ? TransactionDirection.In : TransactionDirection.Out;

            // Sale
            return TransactionDirection.In;
        }

        private async Task PostFinancialForInvoiceAsync(int invoiceId)
        {
            var total = _currentInvoice.TotalAmount;

            // إذا صفر ما في حركة مالية
            if (total == 0)
                return;
            if (!TryGetActiveCashierSession(out var session))
                return;

            var direction = ResolveDirection(_currentInvoice.InvoiceType, total);
            var amount = Math.Abs(total);

            // طريقة الدفع من الفاتورة (أو خليها Cash إذا ما عندك اختيار)
            var method = MapPaymentMethod(_currentInvoice.PaymentType.Value);

            var postDto = new FinancialPostDto
            {
                Direction = direction,
                Method = method,
                Amount = amount,
                TransactionDate = DateTime.Now,

                SourceType = MapSourceTypeByInvoiceType(_currentInvoice.InvoiceType),
                SourceId = invoiceId,

                CashierSessionId = session.Id,
                CashierId = session.CashierId,

                Notes = $"{_currentInvoice.InvoiceType} Invoice #{_currentInvoice.InvoiceNumber}"
            };

            var postResult = await _financialService.PostAsync(postDto);
            if (!postResult.Success)
                throw new Exception(postResult.Message ?? UiText.T("فشل تسجيل الحركة المالية", "Failed to post the financial transaction."));
        }


        #endif
        #endregion
        #endregion
        #endregion

        #region SessionManagement
        private void RefreshSessionButtons()
        {
            bool hasSession = _userSession.CurrentCashierSession != null;

            OpenSessionBtn.Visibility = hasSession ? Visibility.Collapsed : Visibility.Visible;
            CloseSessionBtn.Visibility = hasSession ? Visibility.Visible : Visibility.Collapsed;
        }
        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            RefreshSessionButtons();
        }
        private void OpenSessionBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var win = ScopedWindowFactory.Create<StartCashierSessionWindow>();
                if (win.ShowDialog() == true)
                {
                    RefreshSessionButtons();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("تعذر فتح جلسة الصيدلي", "Could not open the pharmacist session")}: {ex.Message}", UiText.T("خطأ", "Error"));
            }
        }

        private void CloseSessionBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var confirm = MessageBox.Show(
                    this,
                    UiText.T(
                        "هل أنت متأكد أنك تريد إغلاق الجلسة؟\n\nبعد المتابعة يجب إدخال المبالغ وإنهاء الجلسة، ثم سيتم تسجيل خروجك.",
                        "Are you sure you want to close the session?\n\nOnce you continue, you must enter the amounts and finish the session, and you will then be logged out."),
                    UiText.T("تأكيد إغلاق الجلسة", "Confirm session closing"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning,
                    MessageBoxResult.No);

                if (confirm != MessageBoxResult.Yes)
                    return;

                var win = _serviceProvider.GetRequiredService<CloseCashierSessionWindow>();
                if (win.ShowDialog() == true)
                {
                    RefreshSessionButtons();

                    // A finalized cashier session must end the current login session.
                    // Close POS first so the user cannot continue working while the
                    // dashboard transitions back to the login window.
                    var dashboard = System.Windows.Application.Current.Windows
                        .OfType<RaccoonWarehouse.Dashboard>()
                        .FirstOrDefault();

                    Close();

                    if (dashboard != null)
                        dashboard.LogoutAfterSessionClosed();
                    else
                        _userSession.EndSession();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("تعذر إغلاق جلسة الصيدلي", "Could not close the pharmacist session")}: {ex.Message}", UiText.T("خطأ", "Error"));
            }
        }

        private static bool TryParseDecimalInput(string? text, out decimal value)
        {
            return decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out value)
                || decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
        }

        private static bool HasMoreThanThreeDecimalPlaces(decimal value)
            => value != Math.Round(value, 3, MidpointRounding.AwayFromZero);
        #endregion


    }
}


