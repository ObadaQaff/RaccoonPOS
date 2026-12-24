using RaccoonWarehouse.Application.Service.LostCustomers;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.LostCustomers;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Helpers.Reports;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RaccoonWarehouse.LostCustomers;

public partial class LostCustomersWindow : Window
{
    private const string LostCustomersArea = "Customers.LostCustomers";
    private readonly ILostCustomerService _service;
    private readonly IServiceProvider _provider;
    private readonly RaccoonWarehouse.Core.Permissions.IPermissionService _permissions;
    private readonly bool _canEdit;
    private readonly bool _canPurchaseRequest;
    private readonly string _defaultSummary;
    private List<LostCustomerRow> _rows = new();
    private List<LostCustomerRow> _shown = new();

    private bool Allowed(PermissionOperation operation) => _permissions.Can(LostCustomersArea, operation);

    private static void ShowDenied() => MessageBox.Show(
        UiText.T("ليس لديك صلاحية لتنفيذ هذه العملية.", "You do not have permission to perform this operation."),
        UiText.T("تنبيه", "Notice"), MessageBoxButton.OK, MessageBoxImage.Warning);

    public LostCustomersWindow(ILostCustomerService service, IServiceProvider provider, RaccoonWarehouse.Core.Permissions.IPermissionService permissions)
    {
        _service = service;
        _provider = provider;
        _permissions = permissions;
        InitializeComponent();
        _defaultSummary = UiText.T("سجل العملاء الذين لم نتمكن من خدمتهم وسبب ذلك.", "Customers we could not serve, and why.");
        _canEdit = Allowed(PermissionOperation.Edit);
        // Ordering from the records changes them and writes a purchase request, so it needs both permissions.
        _canPurchaseRequest = _canEdit && _permissions.Can("Purchasing.PurchaseRequests", PermissionOperation.Create);
        AddButton.Visibility = Allowed(PermissionOperation.Create) ? Visibility.Visible : Visibility.Collapsed;
        EditButton.Visibility = _canEdit ? Visibility.Visible : Visibility.Collapsed;
        DeleteButton.Visibility = Allowed(PermissionOperation.Delete) ? Visibility.Visible : Visibility.Collapsed;
        PurchaseRequestButton.Visibility = _canPurchaseRequest ? Visibility.Visible : Visibility.Collapsed;

        // Opens on the last month; the date pickers re-apply the filter themselves.
        ReportPeriodFilter.Attach(PeriodComboBox, FromDate, ToDate, LostCustomersArea, null, "last-month", includeAll: true);

        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            var result = await _service.GetAllAsync();
            _rows = (result.Data ?? new()).Select(x => new LostCustomerRow(x)).ToList();
        }
        catch (Exception ex)
        {
            _rows = new();
            ShowMessage(UiText.T("تعذر تحميل السجلات: ", "Could not load the records: ") + ex.Message, MessageBoxImage.Error);
        }
        ApplyFilter();
    }

    private static int SelectedTag(ComboBox? box) =>
        int.TryParse((box?.SelectedItem as ComboBoxItem)?.Tag?.ToString(), out var value) ? value : -1;

    private void ApplyFilter()
    {
        if (Grid == null) return;
        var text = SearchBox?.Text?.Trim() ?? string.Empty;
        var from = FromDate?.SelectedDate?.Date;
        var to = ToDate?.SelectedDate?.Date.AddDays(1);
        var type = SelectedTag(TypeFilter);
        var status = SelectedTag(StatusFilter);
        _shown = _rows.Where(x =>
            (!from.HasValue || x.CreatedDate >= from.Value) &&
            (!to.HasValue || x.CreatedDate < to.Value) &&
            (type < 0 || (int)x.Dto.Type == type) &&
            (status < 0 || (int)x.Status == status) &&
            (string.IsNullOrWhiteSpace(text) || x.Search.Contains(text, StringComparison.OrdinalIgnoreCase))).ToList();
        Grid.ItemsSource = _shown;
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        TotalCountText.Text = _shown.Count.ToString();
        MissingProductCountText.Text = _shown.Count(x => x.IsMissingProduct).ToString();
        OtherReasonCountText.Text = _shown.Count(x => !x.IsMissingProduct).ToString();
        TotalQuantityText.Text = _shown.Sum(x => x.Quantity ?? 0).ToString("0.###", invariant);
        LostValueText.Text = _shown.Sum(x => x.LostValue ?? 0).ToString("N3", invariant);
        TodayCountText.Text = _shown.Count(x => x.CreatedDate.Date == DateTime.Today).ToString();
        UpdateSelectionActions();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();
    private void DateFilter_Changed(object? sender, SelectionChangedEventArgs e) => ApplyFilter();
    private void TypeFilter_Changed(object sender, SelectionChangedEventArgs e) => ApplyFilter();
    private void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateSelectionActions();

    private LostCustomerRow? Selected => Grid.SelectedItem as LostCustomerRow;

    // The follow-up buttons depend on where the selected record stands.
    private void UpdateSelectionActions()
    {
        if (NotifiedButton == null) return;
        var row = Selected;
        NotifiedButton.Visibility = _canEdit && row != null && row.Status is LostCustomerStatus.New or LostCustomerStatus.Ordered ? Visibility.Visible : Visibility.Collapsed;
        CloseRecordButton.Visibility = _canEdit && row != null && row.Status != LostCustomerStatus.Closed ? Visibility.Visible : Visibility.Collapsed;
        ReopenButton.Visibility = _canEdit && row != null && row.Status != LostCustomerStatus.New ? Visibility.Visible : Visibility.Collapsed;
        SelectionSummary.Text = row == null ? _defaultSummary : row.Summary;
    }

    private void ShowMessage(string? message, MessageBoxImage image = MessageBoxImage.Information) => MessageBox.Show(this,
        string.IsNullOrWhiteSpace(message) ? UiText.T("تعذر تنفيذ العملية.", "The operation could not be completed.") : message,
        UiText.T("العملاء المفقودون", "Lost customers"), MessageBoxButton.OK, image);

    private bool Confirm(string message) => MessageBox.Show(this, message, UiText.T("تأكيد", "Confirm"),
        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        if (!Allowed(PermissionOperation.Create)) { ShowDenied(); return; }
        var w = (LostCustomerCreateWindow)_provider.GetService(typeof(LostCustomerCreateWindow))!;
        w.Owner = this;
        if (w.ShowDialog() == true) _ = LoadAsync();
    }

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (Selected == null) return;
        if (!_canEdit) { ShowDenied(); return; }
        var w = (LostCustomerCreateWindow)_provider.GetService(typeof(LostCustomerCreateWindow))!;
        w.Initialize(Selected.Dto);
        w.Owner = this;
        if (w.ShowDialog() == true) _ = LoadAsync();
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (!Allowed(PermissionOperation.Delete)) { ShowDenied(); return; }
        var row = Selected;
        if (row == null) return;
        if (!Confirm(UiText.T("هل تريد حذف السجل؟ لا يمكن التراجع عن الحذف.", "Delete this record? This cannot be undone."))) return;
        try
        {
            var result = await _service.DeleteAsync(row.Dto.Id);
            if (!result.Success) { ShowMessage(result.Message, MessageBoxImage.Warning); return; }
        }
        catch (Exception ex)
        {
            ShowMessage(UiText.T("تعذر الحذف: ", "The record could not be deleted: ") + ex.Message, MessageBoxImage.Error);
            return;
        }
        await LoadAsync();
    }

    private async Task SetStatusAsync(LostCustomerStatus status)
    {
        if (!_canEdit) { ShowDenied(); return; }
        var row = Selected;
        if (row == null) return;
        try
        {
            var result = await _service.SetStatusAsync(row.Dto.Id, status);
            if (!result.Success) ShowMessage(result.Message, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            ShowMessage(UiText.T("تعذر تغيير الحالة: ", "The status could not be changed: ") + ex.Message, MessageBoxImage.Error);
        }
        await LoadAsync();
    }

    private async void Notified_Click(object sender, RoutedEventArgs e) => await SetStatusAsync(LostCustomerStatus.CustomerNotified);
    private async void CloseRecord_Click(object sender, RoutedEventArgs e) => await SetStatusAsync(LostCustomerStatus.Closed);
    private async void Reopen_Click(object sender, RoutedEventArgs e) => await SetStatusAsync(LostCustomerStatus.New);

    // One purchase request from the records shown that are still new and have a catalog product.
    private async void PurchaseRequest_Click(object sender, RoutedEventArgs e)
    {
        if (!_canPurchaseRequest) { ShowDenied(); return; }
        var candidates = _shown.Where(x => x.CanOrder).ToList();
        if (candidates.Count == 0)
        {
            ShowMessage(UiText.T("لا توجد في القائمة سجلات حالتها «جديد» وصنفها مسجل في النظام.", "No records in the list are new and have a product registered in the system."), MessageBoxImage.Warning);
            return;
        }
        var products = candidates.Select(x => (x.Dto.ProductId, x.Dto.ProductUnitId)).Distinct().Count();
        if (!Confirm(UiText.T(
                $"سيُنشأ طلب شراء واحد من {candidates.Count} سجل ({products} صنف) من السجلات المعروضة، وتتحول حالتها إلى «تم طلبه». متابعة؟",
                $"One purchase request will be created from {candidates.Count} record(s) ({products} product(s)) in the list, and they will be marked as ordered. Continue?"))) return;
        try
        {
            var result = await _service.CreatePurchaseRequestAsync(candidates.Select(x => x.Dto.Id).ToList());
            if (result.Success)
                ShowMessage(UiText.T($"تم إنشاء طلب الشراء من {result.Data} سجل. تجده في شاشة طلبات الشراء.", $"The purchase request was created from {result.Data} record(s). You can find it in Purchase Requests."));
            else
                ShowMessage(result.Message, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            ShowMessage(UiText.T("تعذر إنشاء طلب الشراء: ", "Could not create the purchase request: ") + ex.Message, MessageBoxImage.Error);
        }
        await LoadAsync();
    }

    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Only a double-click on a row opens the record (not on the header or the empty area).
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(Grid, source) is DataGridRow && _canEdit)
            Edit_Click(sender, e);
    }

    private void Report_Click(object sender, RoutedEventArgs e)
    {
        var w = (LostCustomersReportWindow)_provider.GetService(typeof(LostCustomersReportWindow))!;
        w.Owner = this;
        w.ShowDialog();
    }

    public static string StatusLabel(LostCustomerStatus status) => status switch
    {
        LostCustomerStatus.Ordered => UiText.T("تم طلبه", "Ordered"),
        LostCustomerStatus.CustomerNotified => UiText.T("تم إبلاغ العميل", "Customer notified"),
        LostCustomerStatus.Closed => UiText.T("مغلق", "Closed"),
        _ => UiText.T("جديد", "New")
    };

    private sealed class LostCustomerRow
    {
        public LostCustomerDto Dto { get; }
        public LostCustomerRow(LostCustomerDto dto) => Dto = dto;
        public bool IsMissingProduct => Dto.Type == LostCustomerType.MissingProduct;
        public LostCustomerStatus Status => Dto.Status;
        public string StatusLabel => LostCustomersWindow.StatusLabel(Dto.Status);
        public string TypeLabel => IsMissingProduct ? UiText.T("منتج غير متوفر", "Missing product") : UiText.T("سبب آخر", "Other reason");
        public string ReasonLabel => LostCustomerCreateWindow.ReasonLabel(Dto.Reason);
        public string ProductName => Dto.ProductName ?? string.Empty;
        public decimal? Quantity => Dto.Quantity;
        public decimal? LostValue => Dto.LostValue;
        public string? CustomerName => Dto.CustomerName;
        public string? CustomerPhone => Dto.CustomerPhone;
        public string? Message => Dto.Message;
        public string? Notes => Dto.Notes;
        public string CreatedByName => Dto.CreatedByName;
        public DateTime CreatedDate => Dto.CreatedDate;
        /// <summary>Still new and tied to a catalog product, so it can go into a purchase request.</summary>
        public bool CanOrder => IsMissingProduct && Dto.Status == LostCustomerStatus.New
            && Dto.ProductId.HasValue && Dto.ProductUnitId > 0 && Dto.Quantity > 0;
        public string Search => $"{TypeLabel} {ReasonLabel} {StatusLabel} {ProductName} {Dto.CustomerName} {Dto.CustomerPhone} {Dto.Message} {Dto.Notes} {CreatedByName}";
        public string Summary
        {
            get
            {
                var parts = new List<string> { StatusLabel, IsMissingProduct ? ProductName : ReasonLabel };
                if (!string.IsNullOrWhiteSpace(Dto.CustomerName)) parts.Add(Dto.CustomerName!);
                if (!string.IsNullOrWhiteSpace(Dto.CustomerPhone)) parts.Add(Dto.CustomerPhone!);
                if (Dto.StatusUpdatedDate.HasValue)
                    parts.Add(UiText.T("آخر تحديث للحالة: ", "Status updated: ")
                        + Dto.StatusUpdatedDate.Value.ToString("dd/MM/yyyy hh:mm tt", System.Globalization.CultureInfo.GetCultureInfo("en-US"))
                        + (string.IsNullOrWhiteSpace(Dto.StatusUpdatedByName) ? string.Empty : $" ({Dto.StatusUpdatedByName})"));
                return string.Join("  •  ", parts);
            }
        }
    }
}
