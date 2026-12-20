using RaccoonWarehouse.Application.Service.HR;
using RaccoonWarehouse.Application.Service.Modules;
using RaccoonWarehouse.Core.Modules;
using RaccoonWarehouse.Domain.HR;
using RaccoonWarehouse.Helpers.Localization;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using RaccoonWarehouse.Navigation;
namespace RaccoonWarehouse.Employees;
public partial class HrFeatureSettingsWindow : Window
{
    private readonly IModuleStateStore _modules;
    private readonly IAttendanceDayService _days;
    public HrFeatureSettingsWindow(IModuleStateStore modules, IAttendanceDayService days)
    {
        _modules = modules; _days = days; InitializeComponent();
        Loaded += async (_, _) =>
        {
            Enabled.IsChecked = _modules.IsEnabled(ModuleStateStore.HrModuleKey);
            try
            {
                var policy = await _days.GetPolicyAsync();
                LateGraceBox.Text = policy.LateGraceMinutes.ToString(CultureInfo.InvariantCulture);
                EarlyGraceBox.Text = policy.EarlyLeaveGraceMinutes.ToString(CultureInfo.InvariantCulture);
                OvertimeMinBox.Text = policy.OvertimeMinimumMinutes.ToString(CultureInfo.InvariantCulture);
                var rules = await _days.GetLeaveRulesAsync();
                foreach (var box in RestDaysPanel.Children.OfType<CheckBox>())
                    box.IsChecked = rules.DefaultRestDays.Contains((DayOfWeek)int.Parse((string)box.Tag, CultureInfo.InvariantCulture));
                PendingReservesBox.IsChecked = rules.PendingReservesBalance;
                var payroll = await _days.GetPayrollRulesAsync();
                MonthDivisorBox.Text = payroll.MonthDivisorDays.ToString(CultureInfo.InvariantCulture);
                FallbackHoursBox.Text = payroll.FallbackDailyHours.ToString("0.##", CultureInfo.InvariantCulture);
                OvertimeRateBox.Text = payroll.OvertimeRate.ToString("0.####", CultureInfo.InvariantCulture);
                HolidayOvertimeRateBox.Text = payroll.HolidayOvertimeRate.ToString("0.####", CultureInfo.InvariantCulture);
                LateDeductionBox.IsChecked = payroll.LateDeductionEnabled;
                AutoAbsenceBox.IsChecked = payroll.AutoAbsenceDeduction;
                ProrateBox.IsChecked = payroll.ProrateEnabled;
            }
            catch (Exception ex) { MessageBox.Show(ex.Message); }
        };
    }
    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        static bool TryMinutes(string text, out int value)
            => int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value is >= 0 and <= 240;
        if (!TryMinutes(LateGraceBox.Text, out var late) || !TryMinutes(EarlyGraceBox.Text, out var early) || !TryMinutes(OvertimeMinBox.Text, out var overtime))
        {
            MessageBox.Show(UiText.T("أدخل عدد دقائق صحيح من 0 إلى 240.", "Enter a whole number of minutes from 0 to 240."), UiText.T("قيمة غير صحيحة", "Invalid value"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        static bool TryNumber(string text, decimal min, decimal max, out decimal value)
            => decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out value) && value >= min && value <= max;
        if (!int.TryParse(MonthDivisorBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var divisor) || divisor is < 1 or > 31
            || !TryNumber(FallbackHoursBox.Text, 1m, 24m, out var fallbackHours)
            || !TryNumber(OvertimeRateBox.Text, 0m, 10m, out var overtimeRate)
            || !TryNumber(HolidayOvertimeRateBox.Text, 0m, 10m, out var holidayRate))
        {
            MessageBox.Show(
                UiText.T("قواعد الرواتب: قاسم الشهر من 1 إلى 31، ساعات اليوم من 1 إلى 24، ومعامل الإضافي من 0 إلى 10 (مثال 1.25).",
                         "Payroll rules: month divisor 1 to 31, daily hours 1 to 24, overtime multiplier 0 to 10 (example 1.25)."),
                UiText.T("قيمة غير صحيحة", "Invalid value"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        try
        {
            await _modules.SetEnabledAsync(ModuleStateStore.HrModuleKey, Enabled.IsChecked == true);
            await _days.SavePolicyAsync(new HrAttendancePolicy(late, early, overtime));
            var restDays = RestDaysPanel.Children.OfType<CheckBox>().Where(x => x.IsChecked == true).Select(x => (DayOfWeek)int.Parse((string)x.Tag, CultureInfo.InvariantCulture)).ToList();
            await _days.SaveLeaveRulesAsync(new HrLeaveRules(restDays, PendingReservesBox.IsChecked == true));
            await _days.SavePayrollRulesAsync(new HrPayrollRules(divisor, fallbackHours, overtimeRate, holidayRate,
                LateDeductionBox.IsChecked == true, AutoAbsenceBox.IsChecked == true, ProrateBox.IsChecked == true));
            MessageBox.Show("تم حفظ إعدادات الموارد البشرية.");
            Close();
        }
        catch (Exception ex) { MessageBox.Show(ex.Message); }
    }
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void LeaveTypes_Click(object sender, RoutedEventArgs e) => WindowManager.Show<LeaveTypesWindow>(WindowSizeType.LargeRectangle);
}
