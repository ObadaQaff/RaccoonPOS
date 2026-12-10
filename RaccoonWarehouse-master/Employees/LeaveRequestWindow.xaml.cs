using RaccoonWarehouse.Application.Service.Employees;
using RaccoonWarehouse.Application.Service.HR;
using RaccoonWarehouse.Domain.Employees.DTOs;
using RaccoonWarehouse.Domain.HR;
using RaccoonWarehouse.Helpers.Localization;
using System.Windows;

namespace RaccoonWarehouse.Employees;

public partial class LeaveRequestWindow : Window
{
    private readonly IHrService _hr; private readonly IEmployeeService _employees; private int _id;
    public LeaveRequestWindow(IHrService hr, IEmployeeService employees) { _hr = hr; _employees = employees; InitializeComponent(); TitleText.Text = UiText.T("إضافة إجازة", "Add leave"); SubtitleText.Text = UiText.T("أنشئ طلب إجازة جديداً للموظف.", "Create a new leave request for an employee."); EmployeeLabel.Text = UiText.T("الموظف", "Employee"); TypeLabel.Text = UiText.T("نوع الإجازة", "Leave type"); FromLabel.Text = UiText.T("من", "From"); ToLabel.Text = UiText.T("إلى", "To"); ReasonLabel.Text = UiText.T("السبب (اختياري)", "Reason (optional)"); SaveButton.Content = UiText.T("حفظ الطلب", "Save request"); CancelButton.Content = UiText.T("إلغاء", "Cancel"); }
    public async Task InitializeAsync(int? id = null)
    {
        _id = id ?? 0; EmployeeBox.ItemsSource = await _employees.SearchAsync(null); TypeBox.ItemsSource = await _hr.GetLeaveTypesAsync(); FromDate.SelectedDate = DateTime.Today; ToDate.SelectedDate = DateTime.Today;
        if (_id == 0) { if (EmployeeBox.Items.Count > 0) EmployeeBox.SelectedIndex = 0; if (TypeBox.Items.Count > 0) TypeBox.SelectedIndex = 0; return; }
        var item = await _hr.GetLeaveAsync(_id) ?? throw new InvalidOperationException("Leave request was not found."); EmployeeBox.SelectedItem = EmployeeBox.Items.OfType<EmployeeListItemDto>().FirstOrDefault(x => x.Id == item.EmployeeId); TypeBox.SelectedItem = TypeBox.Items.OfType<LeaveType>().FirstOrDefault(x => x.Id == item.LeaveTypeId); FromDate.SelectedDate = item.StartDate; ToDate.SelectedDate = item.EndDate; ReasonBox.Text = item.Reason; TitleText.Text = UiText.T("تعديل الإجازة", "Edit leave"); SaveButton.Content = UiText.T("حفظ التعديل", "Save changes");
    }
    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (EmployeeBox.SelectedItem is not EmployeeListItemDto employee || TypeBox.SelectedItem is not LeaveType type || FromDate.SelectedDate is not DateTime from || ToDate.SelectedDate is not DateTime to) { MessageBox.Show(this, UiText.T("يرجى تعبئة الحقول المطلوبة.", "Please fill the required fields.")); return; }
        var result = await _hr.SaveLeaveAsync(new LeaveRequestEditDto { Id = _id, EmployeeId = employee.Id, LeaveTypeId = type.Id, StartDate = from, EndDate = to, Reason = string.IsNullOrWhiteSpace(ReasonBox.Text) ? null : ReasonBox.Text.Trim() });
        if (!result.Success) { MessageBox.Show(this, string.Join(Environment.NewLine, result.Errors), UiText.T("تعذر حفظ الإجازة", "Could not save leave")); return; } DialogResult = true;
    }
    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
