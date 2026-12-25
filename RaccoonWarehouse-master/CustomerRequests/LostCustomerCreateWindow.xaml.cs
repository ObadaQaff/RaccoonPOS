using RaccoonWarehouse.Application.Service.LostCustomers;
using RaccoonWarehouse.Application.Service.Products;
using RaccoonWarehouse.Domain.LostCustomers;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Invoices;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.LostCustomers;

public partial class LostCustomerCreateWindow : Window
{
    private readonly ILostCustomerService _service;
    private readonly IProductService _productService;
    private readonly ObservableCollection<PendingItem> _items = new();
    private int? _editingId;
    private int? _productId;
    private int? _productUnitId;
    private decimal? _unitPrice;

    public LostCustomerCreateWindow(ILostCustomerService service, IProductService productService)
    {
        _service = service; _productService = productService;
        InitializeComponent(); ItemsGrid.ItemsSource = _items;
        TypeCombo.SelectedIndex = 0;
    }

    private bool IsGeneral => TypeCombo.SelectedIndex == 1;

    private LostCustomerReason SelectedReason =>
        (ReasonCombo.SelectedItem as ComboBoxItem)?.Tag is LostCustomerReason reason ? reason
        : IsGeneral ? LostCustomerReason.Other : LostCustomerReason.OutOfStock;

    public static string ReasonLabel(LostCustomerReason reason) => reason switch
    {
        LostCustomerReason.OutOfStock => UiText.T("غير متوفر بالمخزون", "Out of stock"),
        LostCustomerReason.ProductNotRegistered => UiText.T("غير مسجل بالنظام", "Not registered in the system"),
        LostCustomerReason.PriceTooHigh => UiText.T("السعر مرتفع", "Price too high"),
        LostCustomerReason.AlternativeRefused => UiText.T("لم يقبل البديل", "Refused the alternative"),
        LostCustomerReason.NoPrescription => UiText.T("بدون وصفة طبية", "No prescription"),
        LostCustomerReason.LongWait => UiText.T("انتظار طويل", "Long wait"),
        _ => UiText.T("سبب آخر", "Other reason")
    };

    // The reasons offered depend on the record type.
    private void FillReasons(LostCustomerReason? select = null)
    {
        var reasons = IsGeneral
            ? new[] { LostCustomerReason.PriceTooHigh, LostCustomerReason.AlternativeRefused, LostCustomerReason.NoPrescription, LostCustomerReason.LongWait, LostCustomerReason.Other }
            : new[] { LostCustomerReason.OutOfStock, LostCustomerReason.ProductNotRegistered };
        // "No prescription" only makes sense in medical activities. A record that already
        // carries it keeps it in the list while it is being edited.
        if (!RaccoonWarehouse.Domain.Settings.BusinessProfile.OffersMedicalParties
            && select != LostCustomerReason.NoPrescription)
            reasons = reasons.Where(reason => reason != LostCustomerReason.NoPrescription).ToArray();
        ReasonCombo.Items.Clear();
        foreach (var reason in reasons)
            ReasonCombo.Items.Add(new ComboBoxItem { Content = ReasonLabel(reason), Tag = reason });
        var index = select.HasValue ? Array.IndexOf(reasons, select.Value) : 0;
        ReasonCombo.SelectedIndex = index < 0 ? 0 : index;
    }

    public void Initialize(LostCustomerDto dto)
    {
        _editingId = dto.Id; TypeCombo.SelectedIndex = (int)dto.Type;
        FillReasons(dto.Reason);
        MessageTextBox.Text = dto.Message ?? string.Empty; NotesBox.Text = dto.Notes ?? string.Empty;
        CustomerNameBox.Text = dto.CustomerName ?? string.Empty; CustomerPhoneBox.Text = dto.CustomerPhone ?? string.Empty;
        if (dto.Type == LostCustomerType.MissingProduct)
            _items.Add(new PendingItem(dto.Id, dto.ProductId, dto.ProductUnitId, dto.ProductName, dto.Quantity ?? 1m, dto.UnitPrice));
        RefreshItems();
    }

    private void TypeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProductPanel == null || ItemsGrid == null || GeneralPanel == null || ReasonCombo == null) return;
        var general = IsGeneral;
        ProductPanel.Visibility = general ? Visibility.Collapsed : Visibility.Visible;
        ItemsGrid.Visibility = general ? Visibility.Collapsed : Visibility.Visible;
        GeneralPanel.Visibility = general ? Visibility.Visible : Visibility.Collapsed;
        FillReasons();
    }

    private void ReasonCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MessageLabel == null) return;
        // The free text is required only when no listed reason fits.
        MessageLabel.Text = SelectedReason == LostCustomerReason.Other
            ? UiText.T("سبب فقدان العميل (مطلوب)", "Why the customer was lost (required)")
            : UiText.T("تفاصيل إضافية عن السبب (اختياري)", "More details about the reason (optional)");
    }

    private void SearchProduct_Click(object sender, RoutedEventArgs e)
    {
        var window = new PurchaseProductSearchWindow(_productService, async row =>
        {
            _productId = row.Product.Id;
            _productUnitId = row.ProductUnitId > 0 ? row.ProductUnitId : null;
            // Sale price at this moment, so the lost sale can be valued later.
            _unitPrice = row.SalePrice > 0 ? row.SalePrice : null;
            ProductNameBox.Text = row.ProductName;
            return true;
        }) { Owner = this };
        window.ShowDialog();
    }

    private void Warn(string message) => MessageBox.Show(this, message, UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);

    private void AddItem_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(ProductNameBox.Text) || !decimal.TryParse(QuantityBox.Text.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var quantity) || quantity <= 0)
        { Warn(UiText.T("أدخل اسم المنتج وكمية صحيحة.", "Enter the product name and a valid quantity.")); return; }
        _items.Add(new PendingItem(null, _productId, _productUnitId, ProductNameBox.Text.Trim(), quantity, _unitPrice));
        ProductNameBox.Clear(); QuantityBox.Text = "1"; _productId = null; _productUnitId = null; _unitPrice = null; RefreshItems();
    }

    private void RemoveItem_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is PendingItem item && item.ExistingId == null) { _items.Remove(item); RefreshItems(); }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        var type = IsGeneral ? LostCustomerType.GeneralReason : LostCustomerType.MissingProduct;
        var reason = SelectedReason;
        if (type == LostCustomerType.MissingProduct && _items.Count == 0) { Warn(UiText.T("أضف منتجاً واحداً على الأقل.", "Add at least one product.")); return; }
        if (type == LostCustomerType.GeneralReason && reason == LostCustomerReason.Other && string.IsNullOrWhiteSpace(MessageTextBox.Text)) { Warn(UiText.T("أدخل سبب فقدان العميل.", "Enter why the customer was lost.")); return; }
        if (type == LostCustomerType.GeneralReason)
        { if (!await SaveItemAsync(_editingId, null, null, string.Empty, null, null, reason)) return; }
        else foreach (var item in _items.ToList()) if (!await SaveItemAsync(item.ExistingId, item.ProductId, item.ProductUnitId, item.ProductName, item.Quantity, item.UnitPrice, reason)) return;
        DialogResult = true; Close();
    }

    private async Task<bool> SaveItemAsync(int? id, int? productId, int? productUnitId, string productName, decimal? quantity, decimal? unitPrice, LostCustomerReason reason)
    {
        var dto = new LostCustomerWriteDto
        {
            Type = IsGeneral ? LostCustomerType.GeneralReason : LostCustomerType.MissingProduct, Reason = reason,
            ProductId = productId, ProductUnitId = productUnitId, ProductName = productName, Quantity = quantity, UnitPrice = unitPrice,
            Message = MessageTextBox.Text, Notes = NotesBox.Text,
            CustomerName = CustomerNameBox.Text, CustomerPhone = CustomerPhoneBox.Text
        };
        try
        {
            var result = id.HasValue ? await _service.UpdateAsync(id.Value, dto) : await _service.CreateAsync(dto);
            if (result.Success) return true;
            Warn(string.IsNullOrWhiteSpace(result.Message) ? UiText.T("تعذر حفظ السجل.", "The record could not be saved.") : result.Message);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, UiText.T("تعذر حفظ السجل: ", "The record could not be saved: ") + ex.Message, UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
        return false;
    }

    private void RefreshItems() => ItemsGrid.Items.Refresh();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private sealed class PendingItem
    {
        public int? ExistingId { get; } public int? ProductId { get; } public int? ProductUnitId { get; } public string ProductName { get; } public decimal Quantity { get; set; } public decimal? UnitPrice { get; }
        public PendingItem(int? existingId, int? productId, int? productUnitId, string productName, decimal quantity, decimal? unitPrice) { ExistingId = existingId; ProductId = productId; ProductUnitId = productUnitId; ProductName = productName; Quantity = quantity; UnitPrice = unitPrice; }
    }
}
