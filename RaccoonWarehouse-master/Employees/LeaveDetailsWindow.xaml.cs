using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.HR;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.HR;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using System.Windows;

namespace RaccoonWarehouse.Employees;

/// <summary>One leave request: details, the employee's balance for that type and year, decision and cancel.</summary>
public partial class LeaveDetailsWindow : Window
{
    private readonly IServiceScopeFactory _scopeFactory;
    private int _id;
    private LeaveRequest? _item;

    public LeaveDetailsWindow(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
        InitializeComponent();
        ApplyLocalization();
    }

    public static string StatusName(LeaveRequestStatus status) => status switch
    {
        LeaveRequestStatus.Pending => UiText.T("قيد الانتظار", "Pending"),
        LeaveRequestStatus.Approved => UiText.T("مقبولة", "Approved"),
        LeaveRequestStatus.Rejected => UiText.T("مرفوضة", "Rejected"),
        LeaveRequestStatus.Cancelled => UiText.T("ملغاة", "Cancelled"),
        _ => UiText.T("مسودة", "Draft")
    };

    private void ApplyLocalization()
    {
        Title = UiText.T("تفاصيل الإجازة", "Leave details");
        TitleText.Text = UiText.T("تفاصيل الإجازة", "Leave details");
        SubtitleText.Text = UiText.T("راجع الطلب واتخذ القرار", "Review the request and decide");
        TypeLabel.Text = UiText.T("نوع الإجازة", "Leave type");
        DatesLabel.Text = UiText.T("الفترة", "Period");
        DaysLabel.Text = UiText.T("الأيام المحسوبة", "Counted days");
        CreatedLabel.Text = UiText.T("تاريخ الطلب", "Requested on");
        ReasonLabel.Text = UiText.T("السبب", "Reason");
        BalanceTitle.Text = UiText.T("رصيد الموظف", "Employee balance");
        EntitledLabel.Text = UiText.T("المستحق", "Entitled");
        CarriedLabel.Text = UiText.T("مرحّل", "Carried over");
        UsedLabel.Text = UiText.T("المستخدم", "Used");
        PendingLabel.Text = UiText.T("طلبات معلّقة أخرى", "Other pending requests");
        RemainingLabel.Text = UiText.T("المتبقي", "Remaining");
        NoBalanceText.Text = UiText.T("هذا النوع بدون رصيد، لا يُخصم منه شيء.", "This type has no balance; nothing is deducted.");
        DecisionLabel.Text = UiText.T("سبب القرار / الإلغاء", "Decision / cancel reason");
        DecisionHint.Text = UiText.T("اختياري للقبول والرفض، وإجباري لإلغاء إجازة مقبولة.", "Optional to approve or reject; required to cancel an approved leave.");
        ApproveButton.Content = UiText.T("قبول", "Approve");
        RejectButton.Content = UiText.T("رفض", "Reject");
        EditButton.Content = UiText.T("تعديل", "Edit");
        CancelLeaveButton.Content = UiText.T("إلغاء الإجازة", "Cancel leave");
        CloseButton.Content = UiText.T("إغلاق", "Close");
    }

    public async Task InitializeAsync(int id)
    {
        _id = id;
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var hr = scope.ServiceProvider.GetRequiredService<IHrService>();
        _item = await hr.GetLeaveAsync(_id) ?? throw new InvalidOperationException(UiText.T("طلب الإجازة غير موجود.", "Leave request was not found."));

        EmployeeText.Text = _item.Employee?.FullName ?? "-";
        StatusText.Text = StatusName(_item.Status);
        TypeText.Text = _item.LeaveType?.Name ?? "-";
        DatesText.Text = _item.StartDate == _item.EndDate
            ? _item.StartDate.ToString("dd/MM/yyyy")
            : $"{_item.StartDate:dd/MM/yyyy} - {_item.EndDate:dd/MM/yyyy}";
        DaysText.Text = _item.Days.ToString("0.#") + (_item.IsHalfDay ? " (" + UiText.T("نص يوم", "half day") + ")" : string.Empty);
        CreatedText.Text = _item.CreatedDate.ToString("dd/MM/yyyy");
        ReasonText.Text = string.IsNullOrWhiteSpace(_item.Reason) ? "-" : _item.Reason;
        DecisionBox.Text = _item.DecisionReason ?? string.Empty;

        // Balance of this type for the leave's year (this request left out of "pending").
        var balance = (await hr.GetLeaveBalancesAsync(_item.EmployeeId, _item.StartDate.Year)).FirstOrDefault(x => x.LeaveTypeId == _item.LeaveTypeId);
        BalanceTitle.Text = UiText.T("رصيد الموظف ", "Employee balance ") + _item.StartDate.Year;
        var hasBalance = balance is { DeductsBalance: true };
        BalanceGrid.Visibility = hasBalance ? Visibility.Visible : Visibility.Collapsed;
        NoBalanceText.Visibility = _item.LeaveType is { DeductsBalance: false } ? Visibility.Visible : Visibility.Collapsed;
        BalanceHint.Text = string.Empty;
        if (hasBalance)
        {
            var pendingOthers = balance!.PendingDays - (_item.Status == LeaveRequestStatus.Pending ? _item.Days : 0);
            EntitledValue.Text = balance.EntitledDays.ToString("0.#");
            CarriedValue.Text = balance.CarriedOverDays.ToString("0.#");
            UsedValue.Text = balance.UsedDays.ToString("0.#");
            PendingValue.Text = Math.Max(0, pendingOthers).ToString("0.#");
            RemainingValue.Text = balance.RemainingDays.ToString("0.#");
            BalanceHint.Text = _item.Status == LeaveRequestStatus.Approved
                ? UiText.T("هذا الطلب مخصوم من الرصيد.", "This request is already deducted.")
                : _item.Status == LeaveRequestStatus.Pending
                    ? UiText.T("المتبقي يشمل حجز هذا الطلب إذا كانت الطلبات المعلّقة تحجز الرصيد.", "Remaining includes this request when pending requests reserve the balance.")
                    : string.Empty;
        }

        var pending = _item.Status == LeaveRequestStatus.Pending;
        ApproveButton.IsEnabled = pending;
        RejectButton.IsEnabled = pending;
        EditButton.IsEnabled = pending;
        CancelLeaveButton.IsEnabled = pending || _item.Status == LeaveRequestStatus.Approved;
    }

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        await WindowManager.ShowDialogAsync<LeaveRequestWindow>(WindowSizeType.MediumRectangle, w => w.InitializeAsync(_id));
        await SafeLoadAsync();
    }

    private async void Approve_Click(object sender, RoutedEventArgs e) => await RunAsync(hr => hr.DecideLeaveAsync(_id, true, Reason()), UiText.T("تعذر حفظ القرار", "Could not save decision"));
    private async void Reject_Click(object sender, RoutedEventArgs e) => await RunAsync(hr => hr.DecideLeaveAsync(_id, false, Reason()), UiText.T("تعذر حفظ القرار", "Could not save decision"));

    private async void CancelLeave_Click(object sender, RoutedEventArgs e)
    {
        if (_item == null) return;
        if (_item.Status == LeaveRequestStatus.Approved && string.IsNullOrWhiteSpace(DecisionBox.Text))
        {
            MessageBox.Show(this, UiText.T("اكتب سبب الإلغاء أولاً.", "Write the cancel reason first."), UiText.T("إلغاء الإجازة", "Cancel leave"), MessageBoxButton.OK, MessageBoxImage.Warning);
            DecisionBox.Focus();
            return;
        }
        var confirm = MessageBox.Show(this,
            UiText.T("هل تريد إلغاء هذه الإجازة؟ الأيام المخصومة ترجع للرصيد.", "Cancel this leave? Deducted days go back to the balance."),
            UiText.T("إلغاء الإجازة", "Cancel leave"), MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;
        await RunAsync(hr => hr.CancelLeaveAsync(_id, Reason()), UiText.T("تعذر إلغاء الإجازة", "Could not cancel leave"));
    }

    private string? Reason() => string.IsNullOrWhiteSpace(DecisionBox.Text) ? null : DecisionBox.Text.Trim();

    private async Task RunAsync(Func<IHrService, Task<Result>> action, string errorTitle)
    {
        try
        {
            Result? result;
            await using (var scope = _scopeFactory.CreateAsyncScope())
                result = await action(scope.ServiceProvider.GetRequiredService<IHrService>());
            if (!result.Success)
            {
                MessageBox.Show(this, string.Join(Environment.NewLine, result.Errors.Count > 0 ? result.Errors : new List<string> { result.Message }), errorTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            await LoadAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, errorTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task SafeLoadAsync()
    {
        try { await LoadAsync(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
