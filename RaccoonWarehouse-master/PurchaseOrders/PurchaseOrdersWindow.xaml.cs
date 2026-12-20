using RaccoonWarehouse.Application.Service.PurchaseOrders;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.PurchaseOrders.DTOs;
using RaccoonWarehouse.Domain.Products;
using RaccoonWarehouse.GoodsReceipts;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using PurchasingText = RaccoonWarehouse.Localization.PurchasingText;

namespace RaccoonWarehouse.PurchaseOrders;

public partial class PurchaseOrdersWindow : Window
{
    private readonly IPurchaseOrderService _service;
    private readonly ILoadingService _loadingService;
    private readonly IPermissionService _permissions;
    private readonly ObservableCollection<PurchaseOrderReadDto> _orders = new();
    private readonly ICollectionView _ordersView;
    private List<string> _supplierNames = new();
    private bool _filteringSupplierChoices;
    private bool _loaded;
    private bool _loadingOrders;
    private bool _orderOperationActive;
    private bool _canApprove;
    private bool _canReject;
    private bool _canReceive;
    private bool _canCreate;
    private bool _canCancel;
    private bool _canPrint;
    private bool _canEdit;
    private int? _initialOrderId;

    public void SelectOrder(int id) => _initialOrderId = id;

    public PurchaseOrdersWindow(
        IPurchaseOrderService service,
        ILoadingService loadingService,
        IPermissionService permissions)
    {
        _permissions = permissions;
        _service = service;
        _loadingService = loadingService;
        
        InitializeComponent();
        OrdersGrid.ItemsSource = _orders;
        _ordersView = CollectionViewSource.GetDefaultView(_orders);
        _ordersView.Filter = IsOrderVisible;
        SupplierFilter.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler(SupplierFilter_TextChanged), true);
        UiText.ApplyWindow(this);
        UpdateStatusCounters();
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        await LoadAsync();
        _loaded = true;
    }

    private async void Window_Activated(object? sender, EventArgs e)
    {
        if (_loaded && !_loadingOrders && !_orderOperationActive)
            await LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (_loadingOrders)
            return;

        _loadingOrders = true;
        _loadingService.Show();
        try
        {
            
            var result = await _service.GetAllAsync();
            if (!result.Success)
            {
                MessageBox.Show(PurchasingText.Message(result.Message), UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            _orders.Clear();
            foreach (var order in result.Data ?? new List<PurchaseOrderReadDto>())
            {
                order.ReceiptProgressText = GetReceiptProgressText(order.ReceiptProgress);
                _orders.Add(order);
            }

            var canPost = _permissions.Can("Purchasing.PurchaseOrders", PermissionOperation.Post);
            _canApprove = canPost;
            _canReject = canPost;
            _canReceive = _permissions.Can("Purchasing.PurchaseRequests", PermissionOperation.Create);
            _canCreate = _permissions.Can("Purchasing.PurchaseOrders", PermissionOperation.Create);
            _canCancel = _permissions.Can("Purchasing.PurchaseOrders", PermissionOperation.Delete);
            _canPrint = _permissions.Can("Purchasing.PurchaseOrders", PermissionOperation.Print);
            _canEdit = _permissions.Can("Purchasing.PurchaseOrders", PermissionOperation.Edit);

            ReloadSupplierSuggestions();
            _ordersView?.Refresh();
            if (_initialOrderId is int orderId)
            {
                var selected = _orders.FirstOrDefault(x => x.Id == orderId);
                if (selected != null)
                {
                    OrdersGrid.SelectedItem = selected;
                    OrdersGrid.ScrollIntoView(selected);
                }
                _initialOrderId = null;
            }
            UpdateStatusCounters();
            UpdateSelectedOrder();
            UpdateActionButtons();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, UiText.T("تعذر تحميل القائمة.", "Could not load the list.")
                + Environment.NewLine + ex.Message, UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _loadingService.Hide();
            _loadingOrders = false;
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (_orderOperationActive)
            return;

        await LoadAsync();
    }

    private void DateFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        _ordersView?.Refresh();
        UpdateStatusCounters();
    }

    private void ClearDateFilter_Click(object sender, RoutedEventArgs e)
    {
        FromDatePicker.SelectedDate = null;
        ToDatePicker.SelectedDate = null;
        SupplierFilter.SelectedItem = null;
        SupplierFilter.Text = string.Empty;
        ProductNameFilter.Clear();
        BarcodeFilter.Clear();
        ReloadSupplierSuggestions();
        _ordersView?.Refresh();
        UpdateStatusCounters();
    }

    private void RefreshSearchFilters()
    {
        if (_ordersView == null) return;
        _ordersView.Refresh();
        UpdateStatusCounters();
    }

    private void SearchFilter_Changed(object sender, TextChangedEventArgs e) => RefreshSearchFilters();

    private static bool MatchesProductName(string? name, string search)
    {
        var terms = search.Split(new[] { ' ', '\t', '\r', '\n', '%' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var start = 0;
        foreach (var term in terms)
        {
            var index = (name ?? string.Empty).IndexOf(term, start, StringComparison.OrdinalIgnoreCase);
            if (index < 0) return false;
            start = index + term.Length;
        }
        return true;
    }

    private bool MatchesSupplier(string? name)
    {
        var search = SupplierFilter?.Text.Trim() ?? string.Empty;
        if (search.Length == 0) return true;
        if (SupplierFilter?.SelectedItem is string selected && string.Equals(selected, search, StringComparison.OrdinalIgnoreCase))
            return string.Equals(name, selected, StringComparison.OrdinalIgnoreCase);
        return (name ?? string.Empty).Contains(search, StringComparison.OrdinalIgnoreCase);
    }

    private void ReloadSupplierSuggestions()
    {
        _supplierNames = _orders.Select(order => order.SupplierName)
            .Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(name => name).ToList();
        var text = SupplierFilter.Text;
        _filteringSupplierChoices = true;
        try
        {
            SupplierFilter.ItemsSource = _supplierNames;
            SupplierFilter.SelectedItem = _supplierNames.FirstOrDefault(name => string.Equals(name, text, StringComparison.OrdinalIgnoreCase));
            SupplierFilter.Text = text;
            SupplierFilter.IsDropDownOpen = false;
        }
        finally { _filteringSupplierChoices = false; }
    }

    private void SupplierFilter_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_filteringSupplierChoices) return;
        var text = SupplierFilter.Text;
        if (SupplierFilter.IsKeyboardFocusWithin &&
            !(SupplierFilter.SelectedItem is string selected && string.Equals(selected, text, StringComparison.Ordinal)))
        {
            _filteringSupplierChoices = true;
            try
            {
                var editor = SupplierFilter.Template.FindName("PART_EditableTextBox", SupplierFilter) as TextBox;
                var caret = editor?.CaretIndex ?? text.Length;
                var names = _supplierNames.Where(name => name.Contains(text, StringComparison.OrdinalIgnoreCase)).Take(50).ToList();
                SupplierFilter.SelectedItem = null;
                SupplierFilter.ItemsSource = names;
                SupplierFilter.Text = text;
                SupplierFilter.IsDropDownOpen = text.Length > 0 && names.Count > 0;
                if (editor != null) editor.CaretIndex = Math.Min(caret, text.Length);
            }
            finally { _filteringSupplierChoices = false; }
        }
        RefreshSearchFilters();
    }

    private void UpdateStatusCounters()
    {
        if (SubmittedHeadingText == null || ApprovedHeadingText == null || RejectedHeadingText == null || PaidHeadingText == null ||
            SubmittedAmountText == null || ApprovedAmountText == null || RejectedAmountText == null || PaidAmountText == null)
            return;

        var visibleOrders = _orders.Where(IsOrderVisible).ToList();
        var submittedOrders = visibleOrders.Where(x => x.Status == PurchaseOrderStatus.Submitted).ToList();
        var approvedOrders = visibleOrders.Where(x => x.Status == PurchaseOrderStatus.Approved).ToList();
        var rejectedOrders = visibleOrders.Where(x => x.Status == PurchaseOrderStatus.Rejected).ToList();
        var receivedOrders = visibleOrders.Where(x => x.ReceiptProgress == PurchaseOrderReceiptProgress.Full).ToList();

        SubmittedHeadingText.Text = UiText.T($"مقدم ({submittedOrders.Count})", $"Submitted ({submittedOrders.Count})");
        ApprovedHeadingText.Text = UiText.T($"معتمد ({approvedOrders.Count})", $"Approved ({approvedOrders.Count})");
        RejectedHeadingText.Text = UiText.T($"مرفوض ({rejectedOrders.Count})", $"Rejected ({rejectedOrders.Count})");
        PaidHeadingText.Text = UiText.T($"مستلم بالكامل ({receivedOrders.Count})", $"Fully received ({receivedOrders.Count})");

        SubmittedAmountText.Text = FormatAmount(submittedOrders.Sum(x => x.TotalAmount));
        ApprovedAmountText.Text = FormatAmount(approvedOrders.Sum(x => x.TotalAmount));
        RejectedAmountText.Text = FormatAmount(rejectedOrders.Sum(x => x.TotalAmount));
        PaidAmountText.Text = FormatAmount(receivedOrders.Sum(x => x.TotalAmount));
    }

    private bool IsOrderVisible(object item)
    {
        if (item is not PurchaseOrderReadDto order)
            return false;

        var orderDate = (order.DocumentDate ?? DateTime.MinValue).Date;
        var from = FromDatePicker?.SelectedDate?.Date;
        var to = ToDatePicker?.SelectedDate?.Date;
        if (from.HasValue && orderDate < from.Value)
            return false;
        if (to.HasValue && orderDate > to.Value)
            return false;
        if (!MatchesSupplier(order.SupplierName)) return false;
        var productName = ProductNameFilter?.Text.Trim() ?? string.Empty;
        var barcode = BarcodeLookup.Normalize(BarcodeFilter?.Text);
        if (productName.Length == 0 && barcode.Length == 0) return true;
        return order.FilterLines.Any(line => MatchesProductName(line.ProductName, productName)
            && (barcode.Length == 0 ||
                BarcodeLookup.AreEquivalent(line.Barcode, barcode) ||
                (line.Barcode?.Contains(barcode, StringComparison.OrdinalIgnoreCase) ?? false)));
    }

    private void OrdersGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateSelectedOrder();
        UpdateActionButtons();
    }

    private void UpdateSelectedOrder()
    {
        if (OrdersGrid.SelectedItem is not PurchaseOrderReadDto selected)
        {
            SelectedStatusText.Text = UiText.T("لم يتم اختيار أمر شراء", "No order selected");
            return;
        }

        SelectedStatusText.Text = UiText.T(
            $"{selected.OrderNumber} | {GetStatusText(selected.Status)} | الاستلام: {selected.ReceiptProgressText}",
            $"{selected.OrderNumber} | {GetStatusText(selected.Status)} | Receipt: {selected.ReceiptProgressText}");
    }

    private static string FormatAmount(decimal amount) =>
        UiText.T($"المبلغ: {amount:N3}", $"Amount: {amount:N3}");

    private static Visibility VisibleIf(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void UpdateActionButtons()
    {
        var selected = OrdersGrid.SelectedItem as PurchaseOrderReadDto;
        NewOrderButton.Visibility = VisibleIf(_canCreate);
        DetailsButton.Visibility = VisibleIf(selected != null);
        EditOrderButton.Visibility = VisibleIf(CanEdit(selected) && _canEdit);
        ApproveButton.Visibility = VisibleIf(selected?.Status == PurchaseOrderStatus.Submitted && _canApprove);
        RejectButton.Visibility = VisibleIf(selected?.Status == PurchaseOrderStatus.Submitted && _canReject);
        ReceiveButton.Visibility = VisibleIf(CanReceive(selected) && _canReceive);
        PrintButton.Visibility = VisibleIf(selected != null && _canPrint);
        CancelOrderButton.Visibility = VisibleIf(CanCancel(selected) && _canCancel);
    }

    private void OrdersGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (OrdersGrid.SelectedItem is PurchaseOrderReadDto)
            _ = ShowDetailsAsync();
    }

    private async void ViewDetails_Click(object sender, RoutedEventArgs e) => await ShowDetailsAsync();

    private void OrdersGrid_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var row = FindParent<DataGridRow>(e.OriginalSource as DependencyObject);
        if (row?.Item is not PurchaseOrderReadDto selected)
        {
            e.Handled = true;
            return;
        }

        OrdersGrid.SelectedItem = selected;
        var menu = new ContextMenu();
        AddMenuItem(menu, UiText.T("التفاصيل", "Details"), (_, _) => _ = ShowDetailsAsync());

        if (CanEdit(selected) && _canEdit)
            AddMenuItem(menu, UiText.T("تعديل", "Edit"), async (_, _) => await EditSelectedAsync());

        if (selected.Status == PurchaseOrderStatus.Submitted && _canApprove)
            AddMenuItem(menu, UiText.T("اعتماد", "Approve"), async (_, _) => await ApproveSelectedAsync());

        if (selected.Status == PurchaseOrderStatus.Submitted && _canReject)
            AddMenuItem(menu, UiText.T("رفض", "Reject"), async (_, _) => await RejectSelectedAsync());

        if (CanReceive(selected) && _canReceive)
            AddMenuItem(menu, UiText.T("استلام البضاعة", "Receive goods"), (_, _) => OpenGoodsReceipt(selected.Id));

        if (_canPrint)
            AddMenuItem(menu, UiText.T("طباعة", "Print"), async (_, _) => await PrintSelectedAsync());

        if (CanCancel(selected) && _canCancel)
            AddMenuItem(menu, UiText.T("إلغاء الأمر", "Cancel PO"), async (_, _) => await CancelSelectedAsync());

        row.ContextMenu = menu;
    }

    private static void AddMenuItem(ContextMenu menu, string header, RoutedEventHandler handler)
    {
        var item = new MenuItem { Header = header };
        item.Click += handler;
        menu.Items.Add(item);
    }

    private static T? FindParent<T>(DependencyObject? child) where T : DependencyObject
    {
        while (child != null)
        {
            if (child is T parent)
                return parent;
            child = VisualTreeHelper.GetParent(child);
        }
        return null;
    }

    private async Task ShowDetailsAsync()
    {
        if (OrdersGrid.SelectedItem is not PurchaseOrderReadDto selected)
            return;

        _loadingService.Show();
        Result<PurchaseOrderWriteDto>? result = null;
        try
        {
            result = await _service.GetByIdAsync(selected.Id);
        }
        finally
        {
            _loadingService.Hide();
        }

        if (result == null || !result.Success || result.Data == null)
        {
            MessageBox.Show(
                result?.Message ?? UiText.T("تعذر تحميل تفاصيل أمر الشراء.", "Purchase order details could not be loaded."),
                UiText.T("خطأ", "Error"),
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return;
        }

        var detailsWindow = new PurchaseOrderDetailsWindow(result.Data) { Owner = this };
        detailsWindow.ShowDialog();
    }

    private async void Approve_Click(object sender, RoutedEventArgs e) => await ApproveSelectedAsync();

    private async Task ApproveSelectedAsync()
    {
        if (OrdersGrid.SelectedItem is not PurchaseOrderReadDto selected)
        {
            ShowNotice("Select a purchase order first.");
            return;
        }

        if (selected.Status != PurchaseOrderStatus.Submitted)
        {
            ShowNotice("Only submitted purchase orders can be approved.");
            return;
        }

        if (MessageBox.Show(
                UiText.T("سيتم اعتماد أمر الشراء دون تسجيل مخزون أو محاسبة. هل تريد المتابعة؟", "This will approve the purchase order without posting inventory or accounting. Continue?"),
                UiText.T("تأكيد الاعتماد", "Confirm approval"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        _orderOperationActive = true;
        _loadingService.Show();
        try
        {
            var result = await _service.ApproveAsync(selected.Id);
            _loadingService.Hide();
            MessageBox.Show(PurchasingText.Message(result.Message));
            if (result.Success)
                await LoadAsync();
        }
        finally
        {
            _loadingService.Hide();
            _orderOperationActive = false;
        }
    }

    private async void Reject_Click(object sender, RoutedEventArgs e) => await RejectSelectedAsync();

    private async Task RejectSelectedAsync()
    {
        if (OrdersGrid.SelectedItem is not PurchaseOrderReadDto selected)
        {
            ShowNotice("Select a purchase order first.");
            return;
        }

        if (selected.Status != PurchaseOrderStatus.Submitted)
        {
            ShowNotice("Only submitted purchase orders can be rejected.");
            return;
        }

        var reason = RaccoonWarehouse.Helpers.ReasonPromptDialog.Show(
            this,
            UiText.T("رفض أمر الشراء", "Reject purchase order"),
            $"{UiText.T("اكتب سبب رفض الأمر", "Enter the rejection reason for")} {selected.OrderNumber}:",
            UiText.T("رفض", "Reject"));
        if (reason == null)
            return;

        _orderOperationActive = true;
        _loadingService.Show();
        try
        {
            var result = await _service.RejectAsync(selected.Id, reason);
            _loadingService.Hide();
            MessageBox.Show(PurchasingText.Message(result.Message));
            if (result.Success)
                await LoadAsync();
        }
        finally
        {
            _loadingService.Hide();
            _orderOperationActive = false;
        }
    }

    private void ShowNotice(string message) => MessageBox.Show(
        UiText.T(message switch
        {
            "Select a purchase order first." => "اختر أمر شراء أولاً.",
            "Only submitted purchase orders can be approved." => "يمكن اعتماد أوامر الشراء المرسلة فقط.",
            "Only submitted purchase orders can be rejected." => "يمكن رفض أوامر الشراء المرسلة فقط.",
            "This purchase order cannot be cancelled." => "لا يمكن إلغاء هذا الأمر: يجب أن يكون مقدماً أو معتمداً وبدون استلام.",
            "This purchase order is already marked as paid." => "أمر الشراء مسجل كمدفوع مسبقاً.",
            _ => message
        }, message),
        UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);

    private void Receive_Click(object sender, RoutedEventArgs e)
    {
        if (OrdersGrid.SelectedItem is PurchaseOrderReadDto selected && CanReceive(selected))
            OpenGoodsReceipt(selected.Id);
    }

    private void NewOrder_Click(object sender, RoutedEventArgs e)
    {
        if (!_canCreate)
        {
            MessageBox.Show(UiText.T("ليس لديك صلاحية لإنشاء أمر شراء.", "You do not have permission to create a purchase order."),
                UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // Same path as the dashboard "Create PO" tile; PayInvoice logic is unchanged.
        WindowManager.Show<RaccoonWarehouse.Invoices.PayInvoice>(WindowSizeType.FullScreen, window => window.ConfigureAsPurchaseOrder());
    }

    private async void Print_Click(object sender, RoutedEventArgs e) => await PrintSelectedAsync();

    private async Task PrintSelectedAsync()
    {
        if (OrdersGrid.SelectedItem is not PurchaseOrderReadDto selected)
        {
            ShowNotice("Select a purchase order first.");
            return;
        }

        try
        {
            var saved = await RaccoonWarehouse.Helpers.Pdf.DocumentPrintRuntime.SavedOrderAsync(selected.Id);
            RaccoonWarehouse.Helpers.Pdf.DocumentPrintRuntime.Preview(
                RaccoonWarehouse.Helpers.Pdf.PurchasingDocument.Order(saved, RaccoonWarehouse.Helpers.Pdf.DocumentPrintRuntime.Branding(warehouseId: saved.WarehouseId)),
                this);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"{UiText.T("تعذرت طباعة أمر الشراء", "Could not print the purchase order")}: {ex.Message}",
                UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void CancelOrder_Click(object sender, RoutedEventArgs e) => await CancelSelectedAsync();

    private async Task CancelSelectedAsync()
    {
        if (OrdersGrid.SelectedItem is not PurchaseOrderReadDto selected)
        {
            ShowNotice("Select a purchase order first.");
            return;
        }

        if (!CanCancel(selected))
        {
            ShowNotice("This purchase order cannot be cancelled.");
            return;
        }

        var reason = RaccoonWarehouse.Helpers.ReasonPromptDialog.Show(
            this,
            UiText.T("إلغاء أمر الشراء", "Cancel purchase order"),
            $"{UiText.T("اكتب سبب إلغاء الأمر", "Enter the cancellation reason for")} {selected.OrderNumber}:",
            UiText.T("إلغاء الأمر", "Cancel PO"));
        if (reason == null)
            return;

        _orderOperationActive = true;
        _loadingService.Show();
        try
        {
            var result = await _service.CancelAsync(selected.Id, reason);
            _loadingService.Hide();
            MessageBox.Show(PurchasingText.Message(result.Message));
            if (result.Success)
                await LoadAsync();
        }
        finally
        {
            _loadingService.Hide();
            _orderOperationActive = false;
        }
    }

    private async void EditOrder_Click(object sender, RoutedEventArgs e) => await EditSelectedAsync();

    private async Task EditSelectedAsync()
    {
        if (OrdersGrid.SelectedItem is not PurchaseOrderReadDto selected)
        {
            ShowNotice("Select a purchase order first.");
            return;
        }

        if (!CanEdit(selected))
            return;

        _orderOperationActive = true;
        try
        {
            var provider = ((App)System.Windows.Application.Current).ServiceProvider;
            var window = (PurchaseOrderEditWindow)provider.GetService(typeof(PurchaseOrderEditWindow))!;
            window.Owner = this;
            if (!await window.LoadAsync(selected.Id))
                return;
            if (window.ShowDialog() == true)
            {
                _initialOrderId = selected.Id;
                _orderOperationActive = false;
                await LoadAsync();
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, UiText.T("تعذر فتح شاشة التعديل.", "Could not open the edit window.") + Environment.NewLine + ex.Message,
                UiText.T("خطأ", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _orderOperationActive = false;
        }
    }

    // Editing is allowed while the order waits for approval or after it was rejected (it is resubmitted).
    private static bool CanEdit(PurchaseOrderReadDto? order) =>
        order != null &&
        (order.Status == PurchaseOrderStatus.Submitted || order.Status == PurchaseOrderStatus.Rejected);

    // Cancel is allowed before any receipt; the service re-checks against saved receipts.
    private static bool CanCancel(PurchaseOrderReadDto? order) =>
        order != null &&
        (order.Status == PurchaseOrderStatus.Submitted || order.Status == PurchaseOrderStatus.Approved) &&
        order.ReceiptProgress == PurchaseOrderReceiptProgress.NotReceived;

    // Receiving is documentation only; stock is entered by the purchase invoice.
    private static bool CanReceive(PurchaseOrderReadDto? order) =>
        order != null &&
        (order.Status == PurchaseOrderStatus.Approved || order.Status == PurchaseOrderStatus.Converted) &&
        order.ReceiptProgress != PurchaseOrderReceiptProgress.Full;

    private static void OpenGoodsReceipt(int purchaseOrderId) =>
        WindowManager.Show<GoodsReceiptsWindow>(WindowSizeType.LargeRectangle, window => window.SelectOrder(purchaseOrderId));

    private static string GetReceiptProgressText(PurchaseOrderReceiptProgress progress) => progress switch
    {
        PurchaseOrderReceiptProgress.Partial => UiText.T("مستلم جزئياً", "Partially received"),
        PurchaseOrderReceiptProgress.Full => UiText.T("مستلم بالكامل", "Fully received"),
        _ => UiText.T("غير مستلم", "Not received")
    };

    private static string GetStatusText(PurchaseOrderStatus status) => PurchasingText.Label(status);

    private static string GetPaymentStatusText(PurchaseOrderPaymentStatus status) => status.ToString();
}
