using RaccoonWarehouse.Application.Service.Products;
using RaccoonWarehouse.Application.Service.StockDocuments;
using RaccoonWarehouse.Application.Service.Stocks;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Domain.Products.DTOs;
using RaccoonWarehouse.Domain.StockDocuments.DTOs;
using RaccoonWarehouse.Domain.Users.DTOs;
using RaccoonWarehouse.Helpers;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Invoices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RaccoonWarehouse.Stocks
{
    public partial class SearchStockInWindow : Window
    {
        private const int MaxResults = 200;

        private readonly IStockDocumentService _stockDocumentService;
        private readonly IProductService? _productService;
        private readonly IStockService? _stockService;
        private readonly IUserService? _userService;
        private readonly List<UserReadDto> _allSuppliers;

        public StockDocumentReadDto? Result { get; private set; }
        private bool _stockIn;
        private bool _isBusy;
        private readonly ILoadingService _loadingService = new LoadingService();

        public SearchStockInWindow(
            IStockDocumentService stockDocumentService,
            bool StockIn,
            IProductService? productService = null,
            IStockService? stockService = null,
            IUserService? userService = null,
            IEnumerable<UserReadDto>? suppliers = null)
        {

            InitializeComponent();
            _stockDocumentService = stockDocumentService;
            _stockIn = StockIn;
            _productService = productService;
            _stockService = stockService;
            _userService = userService;
            _allSuppliers = suppliers?.GroupBy(x => x.Id).Select(x => x.First()).ToList() ?? new();

            Title = _stockIn
                ? "استعلام عن سند إدخال"
                : "استعلام عن سند إخراج";
            HeaderTitleText.Text = _stockIn
                ? "بحث عن سند إدخال"
                : "بحث عن سند إخراج";

            SupplierComboBoxSearch.Attach(SupplierTxt);
            SupplierComboBoxSearch.SetItems(SupplierTxt, _allSuppliers);

            UiText.ApplyWindow(this);

            Loaded += async (_, _) =>
            {
                DocNumberTxt.Focus();
                await SearchDocumentsAsync();
            };
        }

        private async void SearchBtn_Click(object sender, RoutedEventArgs e)
        {
            await SearchDocumentsAsync();
        }

        private async void ClearFiltersBtn_Click(object sender, RoutedEventArgs e)
        {
            DocNumberTxt.Clear();
            SupplierTxt.SelectedItem = null;
            SupplierTxt.Text = string.Empty;
            DateFrom.SelectedDate = null;
            DateTo.SelectedDate = null;
            ItemBarcodeTxt.Clear();
            await SearchDocumentsAsync();
            DocNumberTxt.Focus();
        }

        private async Task SearchDocumentsAsync()
        {
            if (_isBusy)
                return;

            var from = DateFrom.SelectedDate;
            var to = DateTo.SelectedDate;
            if (from.HasValue && to.HasValue && from.Value.Date > to.Value.Date)
            {
                MessageBox.Show(
                    UiText.T("تاريخ البداية يجب أن يكون قبل تاريخ النهاية.", "The start date must be before the end date."),
                    UiText.T("تنبيه", "Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            _isBusy = true;
            _loadingService.Show();
            try
            {
                var docs = await _stockDocumentService.SearchDocumentsAsync(
                    DocNumberTxt.Text?.Trim(),
                    SupplierTxt.Text?.Trim(),
                    from,
                    to,
                    _stockIn,
                    productBarcode: ItemBarcodeTxt.Text?.Trim(),
                    maxResults: MaxResults
                );

                ResultsGrid.ItemsSource = docs;
                if (docs.Count > 0)
                    ResultsGrid.SelectedIndex = 0;

                ResultsStatusText.Text = docs.Count == 0
                    ? UiText.T("لا توجد سندات مطابقة. جرّب تغيير الفلاتر.", "No matching documents were found. Try changing the filters.")
                    : docs.Count >= MaxResults
                        ? string.Format(UiText.T("يتم عرض آخر {0} سند. استخدم الفلاتر لتضييق البحث.", "Showing the latest {0} documents. Use the filters to narrow the search."), docs.Count)
                        : string.Format(UiText.T("تم العثور على {0} سند. اختر سنداً للمتابعة.", "{0} document(s) found. Select one to continue."), docs.Count);
                UiText.ApplyTranslations(ResultsGrid);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{UiText.T("حدث خطأ أثناء البحث عن السند", "An error occurred while searching for the document")}:\n{ex.Message}", UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _loadingService.Hide();
                _isBusy = false;
            }
        }

        private async void SearchStockInWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F1)
            {
                e.Handled = true;
                await PickProductAsync();
                return;
            }

            if (e.Key != Key.Enter)
                return;

            if (SupplierTxt.IsDropDownOpen)
                return;

            e.Handled = true;
            if (ResultsGrid.IsKeyboardFocusWithin)
                SelectBtn_Click(ResultsGrid, new RoutedEventArgs());
            else
                await SearchDocumentsAsync();
        }

        private async Task PickProductAsync()
        {
            if (_productService == null || _stockService == null || _userService == null)
            {
                ItemBarcodeTxt.Focus();
                return;
            }

            ProductReadDto? selectedProduct = null;
            ProductSearchWindow? searchWindow = null;
            searchWindow = new ProductSearchWindow(
                _productService,
                _stockService,
                _userService,
                onAddProduct: row =>
                {
                    selectedProduct = row.Product;
                    searchWindow!.DialogResult = true;
                    return Task.FromResult(true);
                },
                preloadedSupplierLookupItems: _allSuppliers)
            {
                Owner = this
            };

            if (searchWindow.ShowDialog() != true)
                return;

            selectedProduct ??= searchWindow.SelectedProduct;
            if (selectedProduct?.ITEMCODE is not long itemCode)
                return;

            ItemBarcodeTxt.Text = itemCode.ToString(System.Globalization.CultureInfo.InvariantCulture);
            await SearchDocumentsAsync();
        }

        private async void SelectBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy)
                return;

            if (ResultsGrid.SelectedItem is StockDocumentReadDto doc)
            {
                _isBusy = true;
                _loadingService.Show();
                try
                {
                    Result = await _stockDocumentService.GetFullDocumentByIdAsync(doc.Id) ?? doc;
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"{UiText.T("تعذر تحميل تفاصيل السند كاملة", "Could not load the complete document details")}:\n{ex.Message}", UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                finally
                {
                    _loadingService.Hide();
                    _isBusy = false;
                }

                DialogResult = true;
                Close();
            }
            else
            {
                MessageBox.Show(
                    UiText.T("يرجى اختيار سند من القائمة.", "Please select a document from the list."),
                    UiText.T("تنبيه", "Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
    }
}
