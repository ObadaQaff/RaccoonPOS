using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Employees;
using RaccoonWarehouse.Application.Service.HR;
using RaccoonWarehouse.Domain.Employees.DTOs;
using RaccoonWarehouse.Domain.HR;
using RaccoonWarehouse.Helpers.Localization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RaccoonWarehouse.Employees;

/// <summary>New or edited leave request, with the counted days and the balance shown live.</summary>
public partial class LeaveRequestWindow : Window
{
    private readonly IServiceScopeFactory _scopeFactory;
    private List<EmployeeListItemDto> _allEmployees = new();
    private int _id;
    private bool _loading = true;
    private int _previewVersion;

    public LeaveRequestWindow(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
        InitializeComponent();
        ApplyLocalization();
    }

    private void ApplyLocalization()
    {
        Title = UiText.T("طلب إجازة", "Leave request");
        TitleText.Text = UiText.T("إضافة إجازة", "Add leave");
        SubtitleText.Text = UiText.T("أنشئ طلب إجازة جديداً للموظف", "Create a new leave request for an employee");
        EmployeeLabel.Text = UiText.T("الموظف", "Employee");
        TypeLabel.Text = UiText.T("نوع الإجازة", "Leave type");
        FromLabel.Text = UiText.T("من", "From");
        ToLabel.Text = UiText.T("إلى", "To");
        HalfDayCheck.Content = UiText.T("نص يوم", "Half day");
        ReasonLabel.Text = UiText.T("السبب (اختياري)", "Reason (optional)");
        SummaryTitle.Text = UiText.T("ملخص الطلب", "Request summary");
        DaysHint.Text = UiText.T("أيام الإجازة المحسوبة حسب قواعد النوع (العطل وأيام الراحة)", "Leave days counted by the type's rules (holidays and rest days)");
        EntitledLabel.Text = UiText.T("المستحق لهذه السنة", "Entitled this year");
        CarriedLabel.Text = UiText.T("مرحّل من السنة الماضية", "Carried from last year");
        UsedLabel.Text = UiText.T("المستخدم", "Used");
        PendingLabel.Text = UiText.T("طلبات معلّقة", "Pending requests");
        RemainingLabel.Text = UiText.T("المتبقي", "Remaining");
        AfterLabel.Text = UiText.T("بعد هذا الطلب", "After this request");
        NoBalanceText.Text = UiText.T("هذا النوع بدون رصيد، لا يُخصم منه شيء.", "This type has no balance; nothing is deducted.");
        SaveButton.Content = UiText.T("حفظ الطلب", "Save request");
        CancelButton.Content = UiText.T("إلغاء", "Cancel");
    }

    public async Task InitializeAsync(int? id = null)
    {
        _id = id ?? 0;
        _loading = true;
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var employees = scope.ServiceProvider.GetRequiredService<IEmployeeService>();
            var hr = scope.ServiceProvider.GetRequiredService<IHrService>();
            _allEmployees = (await employees.SearchAsync(null)).ToList();
            EmployeeBox.ItemsSource = _allEmployees;
            TypeBox.ItemsSource = await hr.GetLeaveTypesAsync();
            FromDate.SelectedDate = DateTime.Today;
            ToDate.SelectedDate = DateTime.Today;

            if (_id == 0)
            {
                if (TypeBox.Items.Count > 0) TypeBox.SelectedIndex = 0;
            }
            else
            {
                var item = await hr.GetLeaveAsync(_id) ?? throw new InvalidOperationException(UiText.T("طلب الإجازة غير موجود.", "Leave request was not found."));
                EmployeeBox.SelectedItem = _allEmployees.FirstOrDefault(x => x.Id == item.EmployeeId);
                TypeBox.SelectedItem = TypeBox.Items.OfType<LeaveType>().FirstOrDefault(x => x.Id == item.LeaveTypeId);
                FromDate.SelectedDate = item.StartDate;
                ToDate.SelectedDate = item.EndDate;
                ReasonBox.Text = item.Reason;
                HalfDayCheck.IsChecked = item.IsHalfDay;
                TitleText.Text = UiText.T("تعديل الإجازة", "Edit leave");
                SubtitleText.Text = UiText.T("الطلبات قيد الانتظار فقط تتعدل", "Only pending requests can be edited");
                SaveButton.Content = UiText.T("حفظ التعديل", "Save changes");
            }
        }
        finally
        {
            _loading = false;
        }
        UpdateHalfDayVisibility();
        await PreviewAsync();
    }

    // ---------- employee search (typing filters the list only) ----------
    private void EmployeeBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        EmployeeBox.SelectedItem = null;
        Dispatcher.BeginInvoke(new Action(() => FilterEmployees(EmployeeBox.Text)), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void EmployeeBox_KeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Back && e.Key != Key.Delete) return;
        if (string.IsNullOrWhiteSpace(EmployeeBox.Text))
        {
            EmployeeBox.ItemsSource = _allEmployees;
            EmployeeBox.SelectedItem = null;
            EmployeeBox.IsDropDownOpen = false;
            return;
        }
        EmployeeBox.SelectedItem = null;
        FilterEmployees(EmployeeBox.Text);
    }

    private void FilterEmployees(string text)
    {
        var filtered = _allEmployees.Where(x => x.FullName.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();
        EmployeeBox.ItemsSource = filtered;
        EmployeeBox.SelectedItem = null;
        EmployeeBox.SelectedIndex = -1;
        EmployeeBox.Text = text;
        EmployeeBox.IsDropDownOpen = filtered.Count > 0;
        if (EmployeeBox.Template.FindName("PART_EditableTextBox", EmployeeBox) is TextBox box)
            box.CaretIndex = box.Text.Length;
    }

    // ---------- live preview ----------
    private async void Input_Changed(object sender, SelectionChangedEventArgs e) => await PreviewAsync();

    private async void Type_Changed(object sender, SelectionChangedEventArgs e)
    {
        UpdateHalfDayVisibility();
        await PreviewAsync();
    }

    private async void FromDate_Changed(object sender, SelectionChangedEventArgs e)
    {
        // A new start after the end moves the end with it; a half day is always one date.
        if (FromDate.SelectedDate is DateTime from && (HalfDayCheck.IsChecked == true || ToDate.SelectedDate is not DateTime to || to < from))
            ToDate.SelectedDate = from;
        await PreviewAsync();
    }

    private async void HalfDay_Changed(object sender, RoutedEventArgs e)
    {
        var half = HalfDayCheck.IsChecked == true;
        ToDate.IsEnabled = !half;
        if (half && FromDate.SelectedDate is DateTime from) ToDate.SelectedDate = from;
        await PreviewAsync();
    }

    private void UpdateHalfDayVisibility()
    {
        var allowed = TypeBox.SelectedItem is LeaveType { AllowHalfDay: true };
        HalfDayCheck.Visibility = allowed ? Visibility.Visible : Visibility.Collapsed;
        if (!allowed && HalfDayCheck.IsChecked == true) HalfDayCheck.IsChecked = false;
        ToDate.IsEnabled = HalfDayCheck.IsChecked != true;
    }

    private LeaveRequestEditDto? BuildModel()
    {
        if (EmployeeBox.SelectedItem is not EmployeeListItemDto employee || TypeBox.SelectedItem is not LeaveType type
            || FromDate.SelectedDate is not DateTime from || ToDate.SelectedDate is not DateTime to)
            return null;
        return new LeaveRequestEditDto
        {
            Id = _id,
            EmployeeId = employee.Id,
            LeaveTypeId = type.Id,
            StartDate = from,
            EndDate = to,
            IsHalfDay = HalfDayCheck.IsChecked == true,
            Reason = string.IsNullOrWhiteSpace(ReasonBox.Text) ? null : ReasonBox.Text.Trim()
        };
    }

    // Each change starts a new preview; only the latest one is shown.
    private async Task PreviewAsync()
    {
        if (_loading || !IsInitialized) return;
        var model = BuildModel();
        var version = ++_previewVersion;
        if (model == null) { ShowSummary(null, null, null); return; }
        if (model.StartDate.Year != model.EndDate.Year)
        {
            ShowSummary(null, null, UiText.T("الإجازة لازم تكون ضمن نفس السنة، قسّمها لطلبين.", "A leave must be within one year; split it into two requests."));
            return;
        }
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<IHrService>().PreviewLeaveAsync(model);
            if (version != _previewVersion) return;
            if (!result.Success || result.Data == null)
                ShowSummary(null, null, string.Join(Environment.NewLine, result.Errors));
            else
                ShowSummary(result.Data.Days, result.Data.Balance, null);
        }
        catch (Exception ex)
        {
            if (version == _previewVersion) ShowSummary(null, null, ex.Message);
        }
    }

    private void ShowSummary(decimal? days, LeaveBalanceDto? balance, string? error)
    {
        DaysValue.Text = days.HasValue ? days.Value.ToString("0.#") + " " + UiText.T("يوم", "days") : "-";

        var hasBalance = balance is { DeductsBalance: true };
        BalanceGrid.Visibility = hasBalance ? Visibility.Visible : Visibility.Collapsed;
        NoBalanceText.Visibility = balance is { DeductsBalance: false } ? Visibility.Visible : Visibility.Collapsed;

        var warning = error ?? string.Empty;
        if (hasBalance)
        {
            EntitledValue.Text = balance!.EntitledDays.ToString("0.#");
            CarriedValue.Text = balance.CarriedOverDays.ToString("0.#");
            UsedValue.Text = balance.UsedDays.ToString("0.#");
            PendingValue.Text = balance.PendingDays.ToString("0.#");
            RemainingValue.Text = balance.RemainingDays.ToString("0.#");
            var after = balance.RemainingDays - (days ?? 0);
            AfterValue.Text = after.ToString("0.#");
            var over = after < 0;
            AfterValue.Foreground = over ? new SolidColorBrush(Color.FromRgb(0xC6, 0x28, 0x28)) : new SolidColorBrush(Color.FromRgb(0x1E, 0x8A, 0x4C));
            if (over && error == null)
                warning = UiText.T("الرصيد غير كافٍ لهذا الطلب.", "The balance is not enough for this request.");
        }
        if (days == 0 && error == null)
            warning = UiText.T("كل أيام الفترة عطل أو أيام راحة.", "Every day in this period is a holiday or a rest day.");
        WarningText.Text = warning;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        var model = BuildModel();
        if (model == null)
        {
            MessageBox.Show(this, UiText.T("يرجى تعبئة الحقول المطلوبة.", "Please fill the required fields."), UiText.T("طلب إجازة", "Leave request"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        SaveButton.IsEnabled = false;
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<IHrService>().SaveLeaveAsync(model);
            if (!result.Success)
            {
                MessageBox.Show(this, string.Join(Environment.NewLine, result.Errors.Count > 0 ? result.Errors : new List<string> { result.Message }), UiText.T("تعذر حفظ الإجازة", "Could not save leave"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            DialogResult = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, UiText.T("تعذر حفظ الإجازة", "Could not save leave"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
