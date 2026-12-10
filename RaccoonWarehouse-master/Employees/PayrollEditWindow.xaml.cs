using RaccoonWarehouse.Application.Service.HR;
using RaccoonWarehouse.Domain.HR;
using RaccoonWarehouse.Helpers.Localization;
using System.Globalization;
using System.Windows;

namespace RaccoonWarehouse.Employees;

public partial class PayrollEditWindow : Window
{
    private readonly IHrService _hr;
    private readonly PayrollDetailDto _payroll;

    public PayrollEditWindow(IHrService hr, PayrollDetailDto payroll)
    {
        _hr = hr; _payroll = payroll;
        InitializeComponent();
        TitleText.Text = UiText.T("تعديل بيانات الراتب", "Edit payroll data");
        EmployeeText.Text = $"{payroll.EmployeeName} • {payroll.PeriodMonth:yyyy-MM}";
        BasicLabel.Text = UiText.T("الراتب الأساسي", "Basic salary"); AllowancesLabel.Text = UiText.T("البدلات", "Allowances"); BonusesLabel.Text = UiText.T("المكافآت", "Bonuses"); OvertimeLabel.Text = UiText.T("العمل الإضافي", "Overtime"); AbsenceLabel.Text = UiText.T("الغياب غير المدفوع", "Unpaid absence"); DeductionsLabel.Text = UiText.T("الخصومات", "Deductions"); SaveButton.Content = UiText.T("حفظ", "Save"); CancelButton.Content = UiText.T("إلغاء", "Cancel");
        BasicBox.Text = payroll.BasicSalary.ToString("0.##", CultureInfo.CurrentCulture); AllowancesBox.Text = payroll.Allowances.ToString("0.##", CultureInfo.CurrentCulture); BonusesBox.Text = payroll.Bonuses.ToString("0.##", CultureInfo.CurrentCulture); OvertimeBox.Text = payroll.Overtime.ToString("0.##", CultureInfo.CurrentCulture); AbsenceBox.Text = payroll.UnpaidAbsence.ToString("0.##", CultureInfo.CurrentCulture); DeductionsBox.Text = payroll.Deductions.ToString("0.##", CultureInfo.CurrentCulture);
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!TryRead(BasicBox, out var basic) || !TryRead(AllowancesBox, out var allowances) || !TryRead(BonusesBox, out var bonuses) || !TryRead(OvertimeBox, out var overtime) || !TryRead(AbsenceBox, out var absence) || !TryRead(DeductionsBox, out var deductions))
        {
            MessageBox.Show(this, UiText.T("أدخل أرقاماً صحيحة وغير سالبة في جميع الحقول.", "Enter valid non-negative numbers in all fields."), UiText.T("بيانات غير صحيحة", "Invalid data"), MessageBoxButton.OK, MessageBoxImage.Warning); return;
        }
        var result = await _hr.UpdatePayrollAsync(new PayrollEditDto { Id = _payroll.Id, BasicSalary = basic, Allowances = allowances, Bonuses = bonuses, Overtime = overtime, UnpaidAbsence = absence, Deductions = deductions });
        MessageBox.Show(this, result.Success ? UiText.T("تم تحديث الراتب بنجاح.", "Payroll updated successfully.") : result.Message, UiText.T(result.Success ? "نجاح" : "تعذر الحفظ", result.Success ? "Success" : "Could not save"), MessageBoxButton.OK, result.Success ? MessageBoxImage.Information : MessageBoxImage.Warning);
        if (result.Success) DialogResult = true;
    }

    private static bool TryRead(System.Windows.Controls.TextBox box, out decimal value) => decimal.TryParse(box.Text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out value) && value >= 0;
    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
