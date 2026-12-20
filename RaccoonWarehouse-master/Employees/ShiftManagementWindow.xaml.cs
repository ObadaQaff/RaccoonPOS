using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Employees;
using RaccoonWarehouse.Domain.Employees.DTOs;
using RaccoonWarehouse.Helpers.Converters;
using RaccoonWarehouse.Helpers.Localization;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.Employees;

/// <summary>Day names in the work-week order used by HR screens (Saturday first).</summary>
internal static class ShiftDayNames
{
    public static readonly DayOfWeek[] WeekOrder =
    {
        DayOfWeek.Saturday, DayOfWeek.Sunday, DayOfWeek.Monday, DayOfWeek.Tuesday,
        DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday
    };

    public static string Name(DayOfWeek day) => day switch
    {
        DayOfWeek.Saturday => UiText.T("السبت", "Saturday"),
        DayOfWeek.Sunday => UiText.T("الأحد", "Sunday"),
        DayOfWeek.Monday => UiText.T("الاثنين", "Monday"),
        DayOfWeek.Tuesday => UiText.T("الثلاثاء", "Tuesday"),
        DayOfWeek.Wednesday => UiText.T("الأربعاء", "Wednesday"),
        DayOfWeek.Thursday => UiText.T("الخميس", "Thursday"),
        _ => UiText.T("الجمعة", "Friday")
    };

    /// <summary>The Saturday on or before the date.</summary>
    public static DateTime WeekStart(DateTime date)
        => date.Date.AddDays(-(((int)date.DayOfWeek - (int)DayOfWeek.Saturday + 7) % 7));
}

public partial class ShiftManagementWindow : Window
{
    private readonly IShiftService _service;
    private readonly IServiceScopeFactory _scopeFactory;
    private ShiftTemplateListItemDto? _editing;
    private bool _busy;
    private bool _loadingEmployeeForm;
    private int _employeesVersion;

    public ShiftManagementWindow(IShiftService service, IServiceScopeFactory scopeFactory)
    {
        _service = service;
        _scopeFactory = scopeFactory;
        InitializeComponent();
        ApplyLocalization();
        WorkingDay.ItemsSource = ShiftDayNames.WeekOrder.Select(d => new DayOption(d, ShiftDayNames.Name(d))).ToList();
        // One checkbox per weekday (Saturday first) for the employee's days on the selected shift.
        foreach (var day in ShiftDayNames.WeekOrder)
            EmployeeDaysPanel.Children.Add(new CheckBox { Content = ShiftDayNames.Name(day), Tag = day, Margin = new Thickness(0, 2, 12, 2) });
        EmployeeFromDate.SelectedDate = DateTime.Today;
        ClearForm();
        Loaded += async (_, _) => { await LoadAsync(); await LoadEmployeeOptionsAsync(); };
    }

    private void ApplyLocalization()
    {
        Title = UiText.T("قوالب الورديات", "Shift templates");
        TitleText.Text = UiText.T("قوالب الورديات", "Shift templates");
        SubtitleText.Text = UiText.T("ساعات العمل التي توزَّع على الموظفين", "Working hours assigned to employees");
        RosterButton.Content = UiText.T("جدول الدوام الأسبوعي", "Weekly roster");
        NameLabel.Text = UiText.T("اسم الوردية", "Shift name");
        StartLabel.Text = UiText.T("البداية", "Start");
        EndLabel.Text = UiText.T("النهاية", "End");
        TimeHint.Text = UiText.T("مثال: 8:00 AM أو 8:30 PM", "Example: 8:00 AM or 8:30 PM");
        Overnight.Content = UiText.T("وردية ليلية (تنتهي في اليوم التالي)", "Overnight (ends next day)");
        DaysLabel.Text = UiText.T("أيام العمل", "Working days");
        SaveButton.Content = UiText.T("حفظ", "Save");
        NewButton.Content = UiText.T("جديد", "New");
        ListTitle.Text = UiText.T("القوالب المحفوظة", "Saved templates");
        NameColumn.Header = UiText.T("الاسم", "Name");
        StartColumn.Header = UiText.T("البداية", "Start");
        EndColumn.Header = UiText.T("النهاية", "End");
        OvernightColumn.Header = UiText.T("ليلية", "Overnight");
        DaysColumn.Header = UiText.T("الأيام", "Days");
        AssignmentsColumn.Header = UiText.T("تعيينات نشطة", "Active assignments");
        StatusColumn.Header = UiText.T("الحالة", "Status");
        ShiftEmployeeColumn.Header = UiText.T("الموظف", "Employee");
        ShiftEmployeeDaysColumn.Header = UiText.T("الأيام", "Days");
        EmployeesEmptyText.Text = UiText.T("لا يوجد موظفون على هذه الوردية.", "No employees on this shift.");
        EmployeePickLabel.Text = UiText.T("الموظف", "Employee");
        EmployeeDaysLabel.Text = UiText.T("أيام العمل على هذه الوردية", "Days on this shift");
        EmployeeFromLabel.Text = UiText.T("يبدأ التغيير من تاريخ", "Change applies from");
        SaveEmployeeDaysButton.Content = UiText.T("حفظ", "Save");
        RemoveEmployeeButton.Content = UiText.T("إزالة", "Remove");
        NewEmployeeButton.Content = UiText.T("موظف آخر", "Another");
    }

    private async Task LoadAsync()
    {
        try
        {
            var data = await _service.GetTemplatesAsync();
            ShiftsGrid.ItemsSource = data
                .OrderBy(x => x.IsActive ? 0 : 1)
                .ThenBy(x => x.Name)
                .Select(x => new TemplateRow(x))
                .ToList();
        }
        catch (Exception ex)
        {
            MessageText.Text = UiText.T("تعذر التحميل: ", "Load failed: ") + ex.Message;
        }
    }

    private void ClearForm()
    {
        _editing = null;
        ShiftsGrid.SelectedItem = null;
        FormTitle.Text = UiText.T("وردية جديدة", "New shift");
        ShiftName.Text = string.Empty;
        StartTime.Text = TimeOfDay12Converter.Format(TimeSpan.FromHours(8));
        EndTime.Text = TimeOfDay12Converter.Format(TimeSpan.FromHours(16));
        Overnight.IsChecked = false;
        SelectDays(ShiftDayNames.WeekOrder.Where(d => d != DayOfWeek.Friday));
        ToggleActiveButton.IsEnabled = false;
        ToggleActiveButton.Content = UiText.T("إيقاف", "Deactivate");
        MessageText.Text = string.Empty;
        _employeesVersion++;
        EmployeesCard.Visibility = Visibility.Collapsed;
    }

    private void SelectDays(IEnumerable<DayOfWeek> days)
    {
        var set = days.ToHashSet();
        WorkingDay.SelectedItems.Clear();
        foreach (var option in WorkingDay.Items.OfType<DayOption>().Where(o => set.Contains(o.Day)))
            WorkingDay.SelectedItems.Add(option);
    }

    private void ShiftsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ShiftsGrid.SelectedItem is not TemplateRow row)
            return;
        _editing = row.Source;
        FormTitle.Text = UiText.T("تعديل وردية", "Edit shift");
        ShiftName.Text = row.Source.Name;
        StartTime.Text = TimeOfDay12Converter.Format(row.Source.StartTime);
        EndTime.Text = TimeOfDay12Converter.Format(row.Source.EndTime);
        Overnight.IsChecked = row.Source.IsOvernight;
        SelectDays(row.Source.WorkingDays);
        ToggleActiveButton.IsEnabled = true;
        ToggleActiveButton.Content = row.Source.IsActive ? UiText.T("إيقاف", "Deactivate") : UiText.T("تفعيل", "Activate");
        MessageText.Text = string.Empty;
        _ = ShowEmployeesAsync(row.Source);
    }

    // ---------- Employees of the selected shift ----------

    private async Task LoadEmployeeOptionsAsync()
    {
        try
        {
            // Own scope = own DbContext, so this read never collides with the window's other queries.
            await using var scope = _scopeFactory.CreateAsyncScope();
            EmployeePick.ItemsSource = await scope.ServiceProvider.GetRequiredService<IShiftService>().GetActiveEmployeesAsync();
        }
        catch (Exception ex)
        {
            MessageText.Text = UiText.T("تعذر تحميل الموظفين: ", "Could not load employees: ") + ex.Message;
        }
    }

    private async Task ShowEmployeesAsync(ShiftTemplateListItemDto template)
    {
        EmployeesCard.Visibility = Visibility.Visible;
        EmployeesTitle.Text = UiText.T("موظفو الوردية: ", "Employees on shift: ") + template.Name;
        // Employees are only added to an active shift; a stopped one is view-only.
        SaveEmployeeDaysButton.IsEnabled = template.IsActive;
        ResetEmployeeForm(template);
        SetEmployeeMessage(template.IsActive ? string.Empty : UiText.T("الوردية موقوفة. فعّلها لتعديل موظفيها.", "This shift is inactive. Activate it to change its employees."), true);
        await LoadShiftEmployeesAsync(template.Id);
    }

    private async Task LoadShiftEmployeesAsync(int templateId)
    {
        var version = ++_employeesVersion;
        try
        {
            // Own scope: clicking quickly between shifts can start a second read before the first ends.
            await using var scope = _scopeFactory.CreateAsyncScope();
            var employees = await scope.ServiceProvider.GetRequiredService<IShiftService>().GetTemplateEmployeesAsync(templateId);
            if (version != _employeesVersion)
                return; // another shift was selected meanwhile
            var rows = employees.Select(e => new ShiftEmployeeRow(e)).ToList();
            ShiftEmployeesGrid.ItemsSource = rows;
            EmployeesEmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            if (version == _employeesVersion)
                SetEmployeeMessage(ex.Message, true);
        }
    }

    // Empty form with the shift's own working days ticked.
    private void ResetEmployeeForm(ShiftTemplateListItemDto template)
    {
        _loadingEmployeeForm = true;
        ShiftEmployeesGrid.SelectedItem = null;
        EmployeePick.SelectedItem = null;
        EmployeePick.Text = string.Empty;
        TickEmployeeDays(template.WorkingDays);
        RemoveEmployeeButton.IsEnabled = false;
        _loadingEmployeeForm = false;
    }

    private void TickEmployeeDays(IEnumerable<DayOfWeek> days)
    {
        var set = days.ToHashSet();
        foreach (var box in EmployeeDaysPanel.Children.OfType<CheckBox>())
            box.IsChecked = box.Tag is DayOfWeek day && set.Contains(day);
    }

    private void SetEmployeeMessage(string text, bool isError)
    {
        EmployeeMessage.Text = text;
        EmployeeMessage.Foreground = new System.Windows.Media.SolidColorBrush(isError
            ? System.Windows.Media.Color.FromRgb(0xC6, 0x28, 0x28)
            : System.Windows.Media.Color.FromRgb(0x1E, 0x7B, 0x3A));
    }

    // Picking a row loads that employee's days for editing.
    private void ShiftEmployeesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingEmployeeForm || ShiftEmployeesGrid.SelectedItem is not ShiftEmployeeRow row)
            return;
        _loadingEmployeeForm = true;
        EmployeePick.SelectedValue = row.Source.EmployeeId;
        TickEmployeeDays(row.Source.Days);
        RemoveEmployeeButton.IsEnabled = _editing?.IsActive == true;
        _loadingEmployeeForm = false;
        SetEmployeeMessage(string.Empty, false);
    }

    // Choosing an employee who is already on the shift shows their current days.
    private void EmployeePick_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingEmployeeForm || EmployeePick.SelectedValue is not int employeeId)
            return;
        var existing = (ShiftEmployeesGrid.ItemsSource as IEnumerable<ShiftEmployeeRow>)?.FirstOrDefault(r => r.Source.EmployeeId == employeeId);
        _loadingEmployeeForm = true;
        ShiftEmployeesGrid.SelectedItem = existing;
        if (existing != null)
            TickEmployeeDays(existing.Source.Days);
        RemoveEmployeeButton.IsEnabled = existing != null && _editing?.IsActive == true;
        _loadingEmployeeForm = false;
    }

    private void NewEmployee_Click(object sender, RoutedEventArgs e)
    {
        if (_editing is not { } template)
            return;
        ResetEmployeeForm(template);
        SetEmployeeMessage(string.Empty, false);
        EmployeePick.Focus();
    }

    private async void SaveEmployeeDays_Click(object sender, RoutedEventArgs e)
    {
        var days = EmployeeDaysPanel.Children.OfType<CheckBox>()
            .Where(box => box.IsChecked == true && box.Tag is DayOfWeek)
            .Select(box => (DayOfWeek)box.Tag)
            .ToList();
        if (days.Count == 0)
        {
            SetEmployeeMessage(UiText.T("اختر يوماً واحداً على الأقل، أو استخدم «إزالة» لإخراج الموظف من الوردية.", "Tick at least one day, or use \"Remove\" to take the employee off the shift."), true);
            return;
        }
        await ApplyEmployeeDaysAsync(days, UiText.T("تم الحفظ.", "Saved."));
    }

    private async void RemoveEmployee_Click(object sender, RoutedEventArgs e)
    {
        if (_editing is not { } template || EmployeePick.SelectedItem is not EmployeeLookupDto employee)
            return;
        var fromText = (EmployeeFromDate.SelectedDate ?? DateTime.Today).ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
        var answer = MessageBox.Show(
            this,
            UiText.T(
                $"إزالة «{employee.Name}» من وردية «{template.Name}» ابتداءً من {fromText}؟ أيامه على هذه الوردية تصبح راحة.",
                $"Remove \"{employee.Name}\" from shift \"{template.Name}\" starting {fromText}? Their days on this shift become rest days."),
            UiText.T("تأكيد الإزالة", "Confirm removal"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return;
        await ApplyEmployeeDaysAsync(Array.Empty<DayOfWeek>(), UiText.T("تمت الإزالة.", "Removed."));
    }

    private async Task ApplyEmployeeDaysAsync(IReadOnlyCollection<DayOfWeek> days, string doneMessage)
    {
        if (_busy || _editing is not { } template)
            return;
        if (EmployeePick.SelectedValue is not int employeeId)
        {
            SetEmployeeMessage(UiText.T("اختر الموظف من القائمة.", "Pick the employee from the list."), true);
            return;
        }
        if (EmployeeFromDate.SelectedDate is not DateTime from)
        {
            SetEmployeeMessage(UiText.T("اختر تاريخ بداية التغيير.", "Pick the date the change applies from."), true);
            return;
        }

        _busy = true;
        try
        {
            var result = await _service.SetEmployeeTemplateDaysAsync(employeeId, template.Id, days, from);
            if (!result.Success)
            {
                SetEmployeeMessage(result.Errors.Count > 0 ? string.Join(Environment.NewLine, result.Errors) : result.Message, true);
                return;
            }

            // Refresh the template list (assignment counts) and keep the same shift selected.
            var templateId = template.Id;
            await LoadAsync();
            if (ShiftsGrid.Items.OfType<TemplateRow>().FirstOrDefault(r => r.Source.Id == templateId) is { } row)
                ShiftsGrid.SelectedItem = row; // re-opens the employees card through SelectionChanged
            SetEmployeeMessage(doneMessage, false);
        }
        catch (UnauthorizedAccessException)
        {
            SetEmployeeMessage(UiText.T("لا تملك صلاحية تعديل الورديات.", "You do not have permission to change shifts."), true);
        }
        catch (Exception ex)
        {
            SetEmployeeMessage(ex.Message, true);
        }
        finally
        {
            _busy = false;
        }
    }

    // Normalise what was typed to "hh:mm AM/PM"; an end at or before the start means an overnight shift.
    private void Time_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox box && TimeOfDay12Converter.TryParse(box.Text, out var time))
            box.Text = TimeOfDay12Converter.Format(time);
        if (TimeOfDay12Converter.TryParse(StartTime.Text, out var start)
            && TimeOfDay12Converter.TryParse(EndTime.Text, out var end)
            && end <= start)
            Overnight.IsChecked = true;
    }

    private void New_Click(object sender, RoutedEventArgs e) => ClearForm();

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
            return;
        if (!TimeOfDay12Converter.TryParse(StartTime.Text, out var start) || !TimeOfDay12Converter.TryParse(EndTime.Text, out var end))
        {
            MessageText.Text = UiText.T("أدخل الوقت مثل 8:00 AM أو 8:30 PM.", "Enter the time like 8:00 AM or 8:30 PM.");
            return;
        }
        if (end <= start)
            Overnight.IsChecked = true;

        var days = WorkingDay.SelectedItems.OfType<DayOption>().Select(o => o.Day).ToList();
        await SaveAsync(new ShiftTemplateEditDto
        {
            Id = _editing?.Id ?? 0,
            Name = ShiftName.Text,
            StartTime = start,
            EndTime = end,
            IsOvernight = Overnight.IsChecked == true,
            IsActive = _editing?.IsActive ?? true,
            WorkingDays = days
        });
    }

    private async void ToggleActive_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _editing is not { } template)
            return;

        if (template.IsActive)
        {
            var warning = template.ActiveAssignments > 0
                ? UiText.T($"عليها {template.ActiveAssignments} تعيين نشط، ولن تُحسب في الحضور والجدول بعد الإيقاف.",
                           $"It has {template.ActiveAssignments} active assignment(s); they stop counting in attendance and the roster.")
                : string.Empty;
            var answer = MessageBox.Show(
                UiText.T("إيقاف الوردية «", "Deactivate the shift \"") + template.Name + UiText.T("»؟ ", "\"? ") + warning,
                UiText.T("تأكيد الإيقاف", "Confirm"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes)
                return;

            _busy = true;
            try
            {
                var result = await _service.DeactivateTemplateAsync(template.Id);
                if (!result.Success)
                {
                    MessageText.Text = result.Message;
                    return;
                }
                ClearForm();
                await LoadAsync();
            }
            catch (Exception ex)
            {
                MessageText.Text = ex.Message;
            }
            finally
            {
                _busy = false;
            }
            return;
        }

        // Activate again with its stored times and days.
        await SaveAsync(new ShiftTemplateEditDto
        {
            Id = template.Id,
            Name = template.Name,
            StartTime = template.StartTime,
            EndTime = template.EndTime,
            IsOvernight = template.IsOvernight,
            IsActive = true,
            WorkingDays = template.WorkingDays.ToList()
        });
    }

    private async Task SaveAsync(ShiftTemplateEditDto model)
    {
        _busy = true;
        try
        {
            var result = await _service.SaveTemplateAsync(model);
            if (!result.Success)
            {
                MessageText.Text = string.Join(Environment.NewLine, result.Errors);
                return;
            }
            ClearForm();
            await LoadAsync();
        }
        catch (Exception ex)
        {
            MessageText.Text = ex.Message;
        }
        finally
        {
            _busy = false;
        }
    }

    private void Roster_Click(object sender, RoutedEventArgs e)
    {
        new ShiftRosterWindow(_scopeFactory) { Owner = this }.ShowDialog();
        _ = LoadAsync(); // assignment counts may have changed
    }

    private sealed record DayOption(DayOfWeek Day, string Name);

    private sealed class ShiftEmployeeRow
    {
        public ShiftEmployeeRow(ShiftEmployeeDto source)
        {
            Source = source;
            EmployeeName = source.EmployeeName;
            DaysText = string.Join("، ", ShiftDayNames.WeekOrder.Where(d => source.Days.Contains(d)).Select(ShiftDayNames.Name));
        }

        public ShiftEmployeeDto Source { get; }
        public string EmployeeName { get; }
        public string DaysText { get; }
    }

    private sealed class TemplateRow
    {
        public TemplateRow(ShiftTemplateListItemDto source)
        {
            Source = source;
            Name = source.Name;
            StartText = TimeOfDay12Converter.Format(source.StartTime);
            EndText = TimeOfDay12Converter.Format(source.EndTime);
            OvernightText = source.IsOvernight ? UiText.T("نعم", "Yes") : "—";
            DaysText = string.Join("، ", ShiftDayNames.WeekOrder.Where(d => source.WorkingDays.Contains(d)).Select(ShiftDayNames.Name));
            ActiveAssignments = source.ActiveAssignments;
            StatusText = source.IsActive ? UiText.T("فعّالة", "Active") : UiText.T("موقوفة", "Inactive");
        }

        public ShiftTemplateListItemDto Source { get; }
        public string Name { get; }
        public string StartText { get; }
        public string EndText { get; }
        public string OvernightText { get; }
        public string DaysText { get; }
        public int ActiveAssignments { get; }
        public string StatusText { get; }
    }
}
