using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.CustomerRequests;
using RaccoonWarehouse.Domain.CustomerRequests;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Helpers.Reports;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RaccoonWarehouse.CustomerRequests;

public partial class CustomerRequestsWindow : Window
{
    private readonly ICustomerRequestService _service;
    private readonly IServiceProvider _provider;
    private readonly RaccoonWarehouse.Core.Permissions.IPermissionService _permissions;
    private const string RequestsArea = "Customers.CustomerRequests";
    private bool _canCreate, _canEdit, _canPost, _canSell, _canPurchaseRequest;
    private List<CustomerRequestDto> _all = new();

    public CustomerRequestsWindow(ICustomerRequestService service, IServiceProvider provider, RaccoonWarehouse.Core.Permissions.IPermissionService permissions)
    {
        _service = service;
        _provider = provider;
        _permissions = permissions;
        InitializeComponent();
        _canCreate = _permissions.Can(RequestsArea, PermissionOperation.Create);
        _canEdit = _permissions.Can(RequestsArea, PermissionOperation.Edit);
        _canPost = _permissions.Can(RequestsArea, PermissionOperation.Post);
        // "Convert to sale" opens the POS, so it follows the same rule as the dashboard POS button.
        _canSell = _permissions.HasPermission("Sales.PointOfSale", PermissionLevel.Manage);
        // "Create purchase request" writes a purchase request, so it needs that permission too.
        _canPurchaseRequest = _permissions.Can("Purchasing.PurchaseRequests", PermissionOperation.Create);
        CreateButton.Visibility = _canCreate ? Visibility.Visible : Visibility.Collapsed;

        // Follow-up list: opens on the last month so open requests stay visible; "all periods" is offered too.
        // The date pickers re-apply the filter themselves, so no reload callback is needed.
        ReportPeriodFilter.Attach(PeriodComboBox, FromDate, ToDate, RequestsArea, null, "last-month", includeAll: true);

        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            var result = await _service.GetAllAsync();
            _all = result.Data ?? new();
            if (!result.Success && !string.IsNullOrWhiteSpace(result.Message))
                ShowMessage(result.Message, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            _all = new();
            ShowMessage(UiText.T("تعذر تحميل طلبات العملاء: ", "Could not load customer requests: ") + ex.Message, MessageBoxImage.Error);
        }
        ApplyFilter();
    }

    private static int SelectedTag(ComboBox? box) =>
        int.TryParse((box?.SelectedItem as ComboBoxItem)?.Tag?.ToString(), out var value) ? value : -1;

    private static int PaymentState(CustomerRequestDto x) =>
        x.PaidAmount <= 0 ? 0 : x.PaidAmount >= x.TotalAmount ? 2 : 1;

    private void ApplyFilter()
    {
        if (RequestsGrid == null) return;
        var text = SearchText?.Text?.Trim() ?? string.Empty;
        var status = SelectedTag(StatusFilter);
        var payment = SelectedTag(PaymentFilter);
        var receiving = SelectedTag(ReceivingFilter);
        var from = FromDate?.SelectedDate?.Date;
        var to = ToDate?.SelectedDate?.Date.AddDays(1);
        var filtered = _all.Where(x =>
            (!from.HasValue || x.CreatedDate >= from.Value) &&
            (!to.HasValue || x.CreatedDate < to.Value) &&
            (string.IsNullOrWhiteSpace(text) ||
             x.RequestNumber.Contains(text, StringComparison.CurrentCultureIgnoreCase) ||
             x.CustomerName.Contains(text, StringComparison.CurrentCultureIgnoreCase) ||
             (x.CustomerPhone?.Contains(text, StringComparison.CurrentCultureIgnoreCase) ?? false)) &&
            (status < 0 || (int)x.Status == status) &&
            (payment < 0 || PaymentState(x) == payment) &&
            (receiving < 0 || (int)x.ReceivingStatus == receiving)).ToList();
        RequestsGrid.ItemsSource = filtered;
        TotalCountText.Text = filtered.Count.ToString();
        SubmittedCountText.Text = filtered.Count(x => x.Status == CustomerRequestStatus.Submitted).ToString();
        ApprovedCountText.Text = filtered.Count(x => x.Status == CustomerRequestStatus.Approved).ToString();
        CancelledCountText.Text = filtered.Count(x => x.Status == CustomerRequestStatus.Cancelled).ToString();
        PartialPaidCountText.Text = filtered.Count(x => PaymentState(x) == 1).ToString();
        NotSoldCountText.Text = filtered.Count(x => x.SalesStatus == CustomerRequestSalesStatus.NotSold).ToString();
    }

    private CustomerRequestDto? Selected => RequestsGrid?.SelectedItem as CustomerRequestDto;
    private void SearchText_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();
    private void Filter_Changed(object sender, SelectionChangedEventArgs e) => ApplyFilter();
    private void DateFilter_Changed(object? sender, SelectionChangedEventArgs e) => ApplyFilter();

    private void SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var row = Selected;
        if (row == null)
        {
            SelectionSummary.Text = UiText.T("اختر طلباً لعرض الإجراءات المتاحة", "Select a request to see the available actions");
            ApproveButton.Visibility = Visibility.Collapsed;
            CancelButton.Visibility = Visibility.Collapsed;
            ReceiveButton.Visibility = Visibility.Collapsed;
            PurchaseRequestButton.Visibility = Visibility.Collapsed;
            SaleButton.Visibility = Visibility.Collapsed;
            DetailsButton.Visibility = Visibility.Collapsed;
            return;
        }

        SelectionSummary.Text = $"{row.RequestNumber}  •  {row.CustomerName}  •  {row.CustomerPhone}  •  {row.StatusText}  •  {row.SalesStatusText}";
        ApproveButton.Visibility = _canPost && row.Status == CustomerRequestStatus.Submitted ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.Visibility = _canPost && row.Status != CustomerRequestStatus.Cancelled && row.SalesStatus != CustomerRequestSalesStatus.Sold ? Visibility.Visible : Visibility.Collapsed;
        ReceiveButton.Visibility = _canEdit && row.Status == CustomerRequestStatus.Approved && row.ReceivingStatus != CustomerRequestReceivingStatus.Received ? Visibility.Visible : Visibility.Collapsed;
        PurchaseRequestButton.Visibility = _canPurchaseRequest && row.Status == CustomerRequestStatus.Approved && !row.PurchaseRequestId.HasValue
            && row.Lines.Any(x => x.Quantity > x.ReceivedQuantity) ? Visibility.Visible : Visibility.Collapsed;
        SaleButton.Visibility = _canSell && row.Status == CustomerRequestStatus.Approved && row.SalesStatus != CustomerRequestSalesStatus.Sold && HasSellableLines(row) ? Visibility.Visible : Visibility.Collapsed;
        DetailsButton.Visibility = Visibility.Visible;
    }

    private static bool HasSellableLines(CustomerRequestDto row) => row.Lines.Any(x => x.ProductId.HasValue && x.ProductUnitId.HasValue && x.Quantity > x.SoldQuantity);

    private static void ShowDenied() => MessageBox.Show(
        UiText.T("ليس لديك صلاحية لتنفيذ هذه العملية.", "You do not have permission to perform this operation."),
        UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);

    private void ShowMessage(string? message, MessageBoxImage image = MessageBoxImage.Information) => MessageBox.Show(this,
        string.IsNullOrWhiteSpace(message) ? UiText.T("تعذر تنفيذ العملية.", "The operation could not be completed.") : message,
        UiText.T("طلبات العملاء", "Customer requests"), MessageBoxButton.OK, image);

    private bool Confirm(string message) => MessageBox.Show(this, message, UiText.T("تأكيد", "Confirm"),
        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        if (!_canCreate) { ShowDenied(); return; }
        var window = _provider.GetRequiredService<CustomerRequestCreateWindow>();
        window.Owner = this;
        if (window.ShowDialog() == true) _ = LoadAsync();
    }

    private async void Approve_Click(object sender, RoutedEventArgs e)
    {
        if (!_canPost) { ShowDenied(); return; }
        var row = Selected;
        if (row == null) return;
        if (!Confirm(UiText.T($"اعتماد الطلب {row.RequestNumber} للعميل {row.CustomerName}؟", $"Approve request {row.RequestNumber} for {row.CustomerName}?"))) return;
        var result = await _service.ApproveAsync(row.Id);
        if (!result.Success) ShowMessage(result.Message, MessageBoxImage.Warning);
        await LoadAsync();
    }

    private async void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (!_canPost) { ShowDenied(); return; }
        var row = Selected;
        if (row == null) return;
        if (!Confirm(UiText.T($"إلغاء الطلب {row.RequestNumber} للعميل {row.CustomerName}؟ لا يمكن التراجع عن الإلغاء.", $"Cancel request {row.RequestNumber} for {row.CustomerName}? This cannot be undone."))) return;
        var result = await _service.CancelAsync(row.Id);
        if (!result.Success) ShowMessage(result.Message, MessageBoxImage.Warning);
        await LoadAsync();
    }

    private void Receive_Click(object sender, RoutedEventArgs e)
    {
        if (!_canEdit) { ShowDenied(); return; }
        if (Selected == null) return;
        var window = _provider.GetRequiredService<CustomerRequestReceivingWindow>();
        window.Owner = this;
        window.Initialize(Selected);
        if (window.ShowDialog() == true) _ = LoadAsync();
    }

    // Creates a purchase request for the quantities of this customer request that were not received yet.
    private async void PurchaseRequest_Click(object sender, RoutedEventArgs e)
    {
        if (!_canPurchaseRequest) { ShowDenied(); return; }
        var row = Selected;
        if (row == null) return;
        if (!Confirm(UiText.T($"إنشاء طلب شراء بالكميات غير المستلمة من الطلب {row.RequestNumber}؟", $"Create a purchase request for the quantities not yet received of request {row.RequestNumber}?"))) return;
        try
        {
            var result = await _service.CreatePurchaseRequestAsync(row.Id);
            if (result.Success)
                ShowMessage(UiText.T("تم إنشاء طلب الشراء. تجده في شاشة طلبات الشراء.", "The purchase request was created. You can find it in Purchase Requests."));
            else
                ShowMessage(result.Message, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            ShowMessage(UiText.T("تعذر إنشاء طلب الشراء: ", "Could not create the purchase request: ") + ex.Message, MessageBoxImage.Error);
        }
        await LoadAsync();
    }

    private void Report_Click(object sender, RoutedEventArgs e)
    {
        var window = _provider.GetRequiredService<CustomerRequestsReportWindow>();
        window.Owner = this;
        window.ShowDialog();
    }

    private void Details_Click(object sender, RoutedEventArgs e)
    {
        if (Selected == null) return;
        var window = _provider.GetRequiredService<CustomerRequestDetailsWindow>();
        window.Owner = this;
        window.Initialize(Selected);
        window.ShowDialog();
    }

    private void RequestsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Only a double-click on a row opens the details (not on the header or the empty area).
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(RequestsGrid, source) is DataGridRow)
            Details_Click(sender, e);
    }

    private void Sale_Click(object sender, RoutedEventArgs e)
    {
        if (!_canSell) { ShowDenied(); return; }
        var row = Selected;
        if (row == null) return;
        var lines = row.Lines
            .Where(x => x.ProductId.HasValue && x.ProductUnitId.HasValue && x.Quantity > x.SoldQuantity)
            .Select(x => new CustomerRequestSaleLine(x.Id, x.ProductId!.Value, x.ProductUnitId!.Value, x.Quantity - x.SoldQuantity, x.UnitPrice))
            .ToList();
        if (lines.Count == 0)
        {
            ShowMessage(UiText.T("لا توجد كميات قابلة للبيع.", "There are no quantities left to sell."), MessageBoxImage.Warning);
            return;
        }
        // The deposit is only a note on the request: the sale does not deduct it.
        if (row.PaidAmount > 0 && !Confirm(UiText.T(
                $"على هذا الطلب عربون بقيمة {row.PaidAmount:N3}.\nتحويل الطلب إلى بيع لا يخصم العربون: الفاتورة ستكون بكامل قيمة الأصناف.\nاخصمه يدوياً من المبلغ المطلوب من العميل. هل تريد المتابعة؟",
                $"This request has a deposit of {row.PaidAmount:N3}.\nConverting it to a sale does not deduct the deposit: the invoice will be for the full value of the items.\nDeduct it manually from the amount due from the customer. Continue?"))) return;
        CustomerRequestSaleContext.Set(new CustomerRequestSaleDraft(row.Id, row.CustomerId, lines));
        var pos = _provider.GetRequiredService<RaccoonWarehouse.Invoices.POS>();
        pos.Owner = this;
        pos.ShowDialog();
        _ = LoadAsync();
    }
}
