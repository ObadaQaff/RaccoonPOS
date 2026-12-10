using RaccoonWarehouse.Application.Service.Employees;
using RaccoonWarehouse.Application.Service.HR;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.HR;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using System.Windows;

namespace RaccoonWarehouse.Employees;

public partial class LeaveDetailsWindow : Window
{
    private readonly IHrService _hr; private readonly IEmployeeService _employees; private int _id; private LeaveRequest? _item;
    public LeaveDetailsWindow(IHrService hr, IEmployeeService employees) { _hr = hr; _employees = employees; InitializeComponent(); TitleText.Text = UiText.T("تفاصيل الإجازة", "Leave details"); SubtitleText.Text = UiText.T("راجع البيانات وعدّل الطلب أو اتخذ القرار.", "Review, edit, or decide on this request."); EmployeeLabel.Text = UiText.T("الموظف", "Employee"); TypeLabel.Text = UiText.T("نوع الإجازة", "Leave type"); DatesLabel.Text = UiText.T("الفترة", "Period"); DaysLabel.Text = UiText.T("الأيام", "Days"); StatusLabel.Text = UiText.T("الحالة", "Status"); ReasonLabel.Text = UiText.T("السبب", "Reason"); DecisionLabel.Text = UiText.T("سبب القرار (اختياري)", "Decision reason (optional)"); EditButton.Content = UiText.T("تعديل", "Edit"); ApproveButton.Content = UiText.T("قبول", "Approve"); RejectButton.Content = UiText.T("رفض", "Reject"); }
    public async Task InitializeAsync(int id) { _id = id; await LoadAsync(); }
    private async Task LoadAsync()
    {
        _item = await _hr.GetLeaveAsync(_id) ?? throw new InvalidOperationException("Leave request was not found."); EmployeeText.Text = _item.Employee?.FullName ?? "-"; TypeText.Text = _item.LeaveType?.Name ?? "-"; DatesText.Text = $"{_item.StartDate:d} - {_item.EndDate:d}"; DaysText.Text = _item.Days.ToString("0.#"); StatusText.Text = _item.Status switch { LeaveRequestStatus.Pending => UiText.T("قيد الانتظار", "Pending"), LeaveRequestStatus.Approved => UiText.T("مقبولة", "Approved"), LeaveRequestStatus.Rejected => UiText.T("مرفوضة", "Rejected"), _ => UiText.T("ملغاة/مسودة", "Cancelled/Draft") }; ReasonBox.Text = _item.Reason ?? "-"; DecisionBox.Text = _item.DecisionReason ?? string.Empty; var pending = _item.Status == LeaveRequestStatus.Pending; ApproveButton.IsEnabled = pending; RejectButton.IsEnabled = pending;
    }
    private async void Edit_Click(object sender, RoutedEventArgs e) { await WindowManager.ShowDialogAsync<LeaveRequestWindow>(WindowSizeType.MediumRectangle, w => w.InitializeAsync(_id)); await LoadAsync(); }
    private async void Approve_Click(object sender, RoutedEventArgs e) => await DecideAsync(true);
    private async void Reject_Click(object sender, RoutedEventArgs e) => await DecideAsync(false);
    private async Task DecideAsync(bool approve) { var result = await _hr.DecideLeaveAsync(_id, approve, string.IsNullOrWhiteSpace(DecisionBox.Text) ? null : DecisionBox.Text.Trim()); if (!result.Success) { MessageBox.Show(this, string.Join(Environment.NewLine, result.Errors), UiText.T("تعذر حفظ القرار", "Could not save decision")); return; } await LoadAsync(); }
}
