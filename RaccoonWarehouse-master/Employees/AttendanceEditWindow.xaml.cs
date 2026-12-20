using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Employees;
using RaccoonWarehouse.Application.Service.HR;
using RaccoonWarehouse.Domain.HR;
using RaccoonWarehouse.Helpers.Localization;
using System.Globalization;
using System.Windows;

namespace RaccoonWarehouse.Employees;

/// <summary>
/// Manual add / correction of one attendance record (wrong or missing check-in / check-out).
/// Times are entered in 12-hour format with AM/PM.
/// </summary>
public partial class AttendanceEditWindow : Window
{
    private static readonly CultureInfo TimeCulture = CultureInfo.InvariantCulture;
    private static readonly string[] TimeFormats = { "h:mm tt", "hh:mm tt", "h tt", "hh tt" };

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly AttendanceRowDto? _row;
    private bool _saving;

    public AttendanceEditWindow(IServiceScopeFactory scopeFactory, AttendanceRowDto? row = null)
    {
        _scopeFactory = scopeFactory;
        _row = row;
        InitializeComponent();

        CheckInPeriod.ItemsSource = new[] { "AM", "PM" };
        CheckOutPeriod.ItemsSource = new[] { "AM", "PM" };
        ApplyLocalization();
        Loaded += async (_, _) => await LoadAsync();
    }

    private void ApplyLocalization()
    {
        var title = _row == null ? UiText.T("إضافة سجل دوام", "Add attendance record") : UiText.T("تعديل سجل الدوام", "Edit attendance record");
        Title = title;
        TitleText.Text = title;
        SubtitleText.Text = UiText.T("صحّح وقت الحضور أو الانصراف عند وجود خطأ أو نسيان تسجيل الخروج.", "Correct the check-in or check-out time when it is wrong or the logout was missed.");
        EmployeeLabel.Text = UiText.T("الموظف", "Employee");
        CheckInLabel.Text = UiText.T("الحضور (التاريخ والوقت)", "Check in (date and time)");
        CheckOutLabel.Text = UiText.T("الانصراف (التاريخ والوقت)", "Check out (date and time)");
        CheckOutHint.Text = UiText.T("اترك وقت الانصراف فارغاً إذا كان الموظف ما زال داخل الدوام. مثال للوقت: 08:30", "Leave the check-out time empty if the employee is still on duty. Time example: 08:30");
        ReasonLabel.Text = UiText.T("سبب التعديل (إجباري)", "Correction reason (required)");
        SaveButton.Content = UiText.T("حفظ", "Save");
        CancelButton.Content = UiText.T("إلغاء", "Cancel");
    }

    private async Task LoadAsync()
    {
        try
        {
            if (_row == null)
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                EmployeeBox.ItemsSource = await scope.ServiceProvider.GetRequiredService<IEmployeeService>().SearchAsync(null);
                SetDateTime(CheckInDate, CheckInTime, CheckInPeriod, DateTime.Now);
                SetDateTime(CheckOutDate, CheckOutTime, CheckOutPeriod, null);
            }
            else
            {
                EmployeeBox.ItemsSource = new[] { new { Id = _row.EmployeeId, FullName = _row.EmployeeName } };
                EmployeeBox.SelectedValue = _row.EmployeeId;
                EmployeeBox.IsEnabled = false;
                SetDateTime(CheckInDate, CheckInTime, CheckInPeriod, _row.CheckIn ?? _row.WorkDate);
                SetDateTime(CheckOutDate, CheckOutTime, CheckOutPeriod, _row.CheckOut);
            }
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }

        UpdateHours();
    }

    private static void SetDateTime(System.Windows.Controls.DatePicker date, System.Windows.Controls.TextBox time, System.Windows.Controls.ComboBox period, DateTime? value)
    {
        date.SelectedDate = value?.Date;
        time.Text = value?.ToString("hh:mm", TimeCulture) ?? string.Empty;
        period.SelectedItem = value == null ? "AM" : value.Value.ToString("tt", TimeCulture);
    }

    /// <returns>false when the fields hold an invalid value; <paramref name="value"/> is null when the time is left empty.</returns>
    private static bool TryRead(System.Windows.Controls.DatePicker date, System.Windows.Controls.TextBox time, System.Windows.Controls.ComboBox period, out DateTime? value)
    {
        value = null;
        var text = time.Text.Trim();
        if (text.Length == 0)
            return true;
        if (date.SelectedDate is not { } day)
            return false;
        if (!DateTime.TryParseExact($"{text} {period.SelectedItem as string ?? "AM"}", TimeFormats, TimeCulture, DateTimeStyles.None, out var parsed))
            return false;
        value = day.Date + parsed.TimeOfDay;
        return true;
    }

    private void Input_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
            UpdateHours();
    }

    private void UpdateHours()
    {
        var label = UiText.T("ساعات الدوام: ", "Worked hours: ");
        if (TryRead(CheckInDate, CheckInTime, CheckInPeriod, out var checkIn) && checkIn.HasValue
            && TryRead(CheckOutDate, CheckOutTime, CheckOutPeriod, out var checkOut) && checkOut.HasValue
            && checkOut.Value > checkIn.Value)
        {
            HoursText.Text = label + (checkOut.Value - checkIn.Value).TotalHours.ToString("0.##", TimeCulture);
        }
        else
        {
            HoursText.Text = label + "—";
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_saving)
            return;

        ErrorText.Visibility = Visibility.Collapsed;

        if (EmployeeBox.SelectedValue is not int employeeId)
        {
            ShowError(UiText.T("اختر الموظف.", "Select an employee."));
            return;
        }
        if (!TryRead(CheckInDate, CheckInTime, CheckInPeriod, out var checkIn) || !checkIn.HasValue)
        {
            ShowError(UiText.T("أدخل تاريخ ووقت الحضور بشكل صحيح، مثال: 08:30", "Enter a valid check-in date and time, for example 08:30"));
            return;
        }
        if (!TryRead(CheckOutDate, CheckOutTime, CheckOutPeriod, out var checkOut))
        {
            ShowError(UiText.T("أدخل تاريخ ووقت الانصراف بشكل صحيح، أو اترك الوقت فارغاً.", "Enter a valid check-out date and time, or leave the time empty."));
            return;
        }
        if (checkOut.HasValue && checkOut.Value <= checkIn.Value)
        {
            ShowError(UiText.T("وقت الانصراف يجب أن يكون بعد وقت الحضور.", "Check-out must be after check-in."));
            return;
        }
        if (string.IsNullOrWhiteSpace(ReasonBox.Text))
        {
            ShowError(UiText.T("اكتب سبب التعديل.", "Enter the correction reason."));
            return;
        }

        _saving = true;
        IsEnabled = false;
        try
        {
            // Own scope = own DbContext, independent of any other open screen.
            await using var scope = _scopeFactory.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<IHrService>().SaveAttendanceAsync(new AttendanceEditDto
            {
                Id = _row?.Id ?? 0,
                EmployeeId = employeeId,
                WorkDate = checkIn.Value.Date,
                CheckIn = checkIn,
                CheckOut = checkOut,
                CorrectionReason = ReasonBox.Text.Trim()
            });

            if (!result.Success)
            {
                ShowError(result.Errors is { Count: > 0 } ? string.Join("\n", result.Errors) : result.Message);
                return;
            }

            DialogResult = true;
            Close();
        }
        catch (UnauthorizedAccessException)
        {
            ShowError(UiText.T("لا تملك صلاحية تعديل سجلات الدوام.", "You do not have permission to edit attendance records."));
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
        finally
        {
            _saving = false;
            IsEnabled = true;
        }
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
