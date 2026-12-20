using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.HR;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.HR;
using RaccoonWarehouse.Helpers.Converters;
using RaccoonWarehouse.Helpers.Localization;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;

namespace RaccoonWarehouse.Employees;

public partial class HrAttendanceWindow : Window
{
    private static readonly CultureInfo TimeCulture = CultureInfo.InvariantCulture;

    private readonly IServiceScopeFactory _scopeFactory;
    // Light auto refresh: one small query per minute, only while the window is shown.
    private readonly DispatcherTimer _autoRefresh = new() { Interval = TimeSpan.FromSeconds(60) };
    private IReadOnlyList<AttendanceRowDto> _rows = Array.Empty<AttendanceRowDto>();
    private IReadOnlyList<AttendanceDayDto> _days = Array.Empty<AttendanceDayDto>();
    private DayRowView? _drill;
    private bool _refreshing;
    private bool _suppressDateRefresh;

    public HrAttendanceWindow(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
        InitializeComponent();
        ApplyLocalization();

        _suppressDateRefresh = true;
        FromDate.SelectedDate = DateTime.Today;
        ToDate.SelectedDate = DateTime.Today;
        _suppressDateRefresh = false;

        _autoRefresh.Tick += async (_, _) =>
        {
            if (IsVisible && WindowState != WindowState.Minimized)
                await RefreshAsync();
        };
        Loaded += async (_, _) => { _autoRefresh.Start(); await RefreshAsync(); };
        Activated += async (_, _) => { if (IsLoaded) await RefreshAsync(); };
        Closed += (_, _) => _autoRefresh.Stop();
    }

    private void ApplyLocalization()
    {
        Title = UiText.T("الحضور والانصراف", "Attendance");
        TitleText.Text = UiText.T("الحضور والانصراف", "Attendance");
        RefreshButton.Content = UiText.T("تحديث", "Refresh");
        AddButton.Content = UiText.T("إضافة سجل", "Add record");
        HolidaysButton.Content = UiText.T("العطل الرسمية", "Public holidays");
        DaysTab.Header = UiText.T("حسب اليوم", "By day");
        RecordsTab.Header = UiText.T("السجلات", "Records");
        DaysGrid.ToolTip = UiText.T("انقر مرتين لعرض سجلات هذا اليوم", "Double-click to see this day's records");
        AttendanceGrid.ToolTip = UiText.T("انقر مرتين على السجل لتعديله", "Double-click a record to edit it");
        InsideKpiLabel.Text = UiText.T("داخل الدوام الآن", "On duty now");
        PresentKpiLabel.Text = UiText.T("أيام حضور", "Days present");
        LateKpiLabel.Text = UiText.T("تأخير", "Late");
        AbsentKpiLabel.Text = UiText.T("غياب", "Absent");
        LeaveKpiLabel.Text = UiText.T("إجازة / عطلة", "Leave / holiday");
        SearchLabel.Text = UiText.T("بحث عن موظف", "Search employee");
        SearchBox.ToolTip = UiText.T("اسم الموظف", "Employee name");
        FromLabel.Text = UiText.T("من تاريخ", "From date");
        ToLabel.Text = UiText.T("إلى تاريخ", "To date");
        TodayButton.Content = UiText.T("اليوم", "Today");
        YesterdayButton.Content = UiText.T("أمس", "Yesterday");
        WeekButton.Content = UiText.T("آخر 7 أيام", "Last 7 days");
        MonthButton.Content = UiText.T("هذا الشهر", "This month");
        DayEmployeeColumn.Header = UiText.T("الموظف", "Employee");
        DayShiftColumn.Header = UiText.T("الوردية", "Shift");
        DayScheduleColumn.Header = UiText.T("الموعد", "Scheduled");
        DayInColumn.Header = UiText.T("أول حضور", "First in");
        DayOutColumn.Header = UiText.T("آخر انصراف", "Last out");
        DayHoursColumn.Header = UiText.T("الساعات", "Hours");
        DayLateColumn.Header = UiText.T("تأخير (د)", "Late (min)");
        DayEarlyColumn.Header = UiText.T("خروج مبكر (د)", "Early (min)");
        DayOvertimeColumn.Header = UiText.T("إضافي", "Overtime");
        DayStatusColumn.Header = UiText.T("الحالة", "Status");
        EmployeeColumn.Header = UiText.T("الموظف", "Employee");
        DateColumn.Header = UiText.T("التاريخ", "Date");
        CheckInColumn.Header = UiText.T("الحضور", "Check in");
        CheckOutColumn.Header = UiText.T("الانصراف", "Check out");
        HoursColumn.Header = UiText.T("الساعات", "Hours");
        StatusColumn.Header = UiText.T("الحالة", "Status");
        ClearDrillButton.Content = UiText.T("عرض كل السجلات", "Show all records");
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async void Add_Click(object sender, RoutedEventArgs e) => await OpenEditorAsync(null);

    private async void Holidays_Click(object sender, RoutedEventArgs e)
    {
        var window = new HrHolidaysWindow(_scopeFactory) { Owner = this };
        window.ShowDialog();
        if (window.Changed)
            await RefreshAsync();
    }

    private async void Grid_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (AttendanceGrid.SelectedItem is AttendanceRowView view)
            await OpenEditorAsync(view.Source);
    }

    // Drill-down: from a day row to the check-in / check-out records behind it.
    private void DaysGrid_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (DaysGrid.SelectedItem is not DayRowView day)
            return;
        _drill = day;
        ApplyRecordsView();
        ViewTabs.SelectedItem = RecordsTab;
    }

    private void ClearDrill_Click(object sender, RoutedEventArgs e)
    {
        _drill = null;
        ApplyRecordsView();
    }

    private void ViewTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Inner DataGrid selection changes bubble up here too; only react to the tab itself.
        if (!ReferenceEquals(e.OriginalSource, ViewTabs) || !IsLoaded)
            return;
        UpdateEmptyText();
    }

    private async Task OpenEditorAsync(AttendanceRowDto? row)
    {
        var editor = new AttendanceEditWindow(_scopeFactory, row) { Owner = this };
        if (editor.ShowDialog() == true)
            await RefreshAsync();
    }

    private async void DateChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressDateRefresh || !IsLoaded)
            return;
        await RefreshAsync();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded)
            ApplyView();
    }

    private async void Today_Click(object sender, RoutedEventArgs e) => await SetRangeAsync(DateTime.Today, DateTime.Today);

    private async void Yesterday_Click(object sender, RoutedEventArgs e) => await SetRangeAsync(DateTime.Today.AddDays(-1), DateTime.Today.AddDays(-1));

    private async void Week_Click(object sender, RoutedEventArgs e) => await SetRangeAsync(DateTime.Today.AddDays(-6), DateTime.Today);

    private async void Month_Click(object sender, RoutedEventArgs e) => await SetRangeAsync(new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1), DateTime.Today);

    private async Task SetRangeAsync(DateTime from, DateTime to)
    {
        _suppressDateRefresh = true;
        FromDate.SelectedDate = from;
        ToDate.SelectedDate = to;
        _suppressDateRefresh = false;
        await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        if (_refreshing)
            return;

        _refreshing = true;
        RefreshButton.IsEnabled = false;
        try
        {
            var from = FromDate.SelectedDate ?? DateTime.Today;
            var to = ToDate.SelectedDate ?? DateTime.Today;
            if (to < from)
                (from, to) = (to, from);

            // Own scope = own DbContext, so a refresh never collides with another screen's query.
            // The two queries run one after the other on that context, never at the same time.
            await using var scope = _scopeFactory.CreateAsyncScope();
            _rows = await scope.ServiceProvider.GetRequiredService<IHrService>().GetAttendanceAsync(from, to, includeOpen: to >= DateTime.Today);
            _days = await scope.ServiceProvider.GetRequiredService<IAttendanceDayService>().GetDaysAsync(from, to);

            ApplyView();
            LastUpdatedText.Text = UiText.T("آخر تحديث ", "Last updated ")
                + DateTime.Now.ToString("hh:mm:ss tt", TimeCulture)
                + UiText.T(" · يتحدث تلقائياً كل دقيقة", " · refreshes automatically every minute");
        }
        catch (Exception ex)
        {
            LastUpdatedText.Text = UiText.T("تعذر التحديث: ", "Refresh failed: ") + ex.Message;
        }
        finally
        {
            _refreshing = false;
            RefreshButton.IsEnabled = true;
        }
    }

    private bool MatchesSearch(string? name)
    {
        var term = SearchBox.Text.Trim();
        return term.Length == 0 || (name ?? string.Empty).Contains(term, StringComparison.CurrentCultureIgnoreCase);
    }

    private void ApplyView()
    {
        ApplyDaysView();
        ApplyRecordsView();
    }

    private void ApplyDaysView()
    {
        var days = _days.Where(d => MatchesSearch(d.EmployeeName)).ToList();

        // Day header text: holiday name shown once per day when the day is a holiday.
        var dayCulture = new CultureInfo(UiText.T("ar-JO", "en-US"));
        var holidayByDate = days.Where(d => d.HolidayName != null)
            .GroupBy(d => d.Date.Date)
            .ToDictionary(g => g.Key, g => g.First().HolidayName!);
        var rows = days.Select(d =>
        {
            var header = d.Date.ToString("dddd  dd/MM/yyyy", dayCulture);
            if (holidayByDate.TryGetValue(d.Date.Date, out var holiday))
                header += UiText.T("  ·  عطلة رسمية: ", "  ·  Public holiday: ") + holiday;
            return new DayRowView(d, header);
        }).ToList();

        var view = new ListCollectionView(rows);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(DayRowView.DayHeader)));
        DaysGrid.ItemsSource = view;

        InsideKpiValue.Text = days.Count(d => d.Status == AttendanceDayStatus.Open).ToString(TimeCulture);
        PresentKpiValue.Text = days.Count(d => d.RecordCount > 0).ToString(TimeCulture);
        LateKpiValue.Text = days.Count(d => d.LateMinutes > 0).ToString(TimeCulture);
        AbsentKpiValue.Text = days.Count(d => d.Status == AttendanceDayStatus.Absent).ToString(TimeCulture);
        LeaveKpiValue.Text = days.Count(d => d.Status is AttendanceDayStatus.OnLeave or AttendanceDayStatus.Holiday).ToString(TimeCulture);
        UpdateEmptyText();
    }

    private void ApplyRecordsView()
    {
        IEnumerable<AttendanceRowDto> rows;
        if (_drill is { } day)
        {
            // Same rule as the day engine: records whose check-in falls in the shift window, or on that work date.
            rows = _rows.Where(r => r.EmployeeId == day.Source.EmployeeId
                && (r.WorkDate.Date == day.Source.Date.Date
                    || (day.Source.ScheduledStart is { } start && day.Source.ScheduledEnd is { } end
                        && r.CheckIn is { } checkIn && checkIn >= start.AddHours(-4) && checkIn < end)));
            DrillText.Text = UiText.T("سجلات ", "Records of ") + day.EmployeeName + " · " + day.Source.Date.ToString("dd/MM/yyyy", TimeCulture);
            DrillBar.Visibility = Visibility.Visible;
        }
        else
        {
            rows = _rows.Where(r => MatchesSearch(r.EmployeeName));
            DrillBar.Visibility = Visibility.Collapsed;
        }

        AttendanceGrid.ItemsSource = rows.Select(x => new AttendanceRowView(x)).ToList();
        UpdateEmptyText();
    }

    private void UpdateEmptyText()
    {
        var onDays = ViewTabs.SelectedItem == DaysTab;
        var empty = onDays
            ? DaysGrid.Items.Count == 0
            : AttendanceGrid.Items.Count == 0;
        EmptyText.Text = onDays
            ? UiText.T("لا يوجد دوام مجدول أو سجلات في هذه الفترة.", "No scheduled shifts or records in this period.")
            : UiText.T("لا توجد سجلات حضور في هذه الفترة.", "No attendance records in this period.");
        EmptyText.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string Time(DateTime value, DateTime day)
        => value.Date != day.Date
            ? value.ToString("dd/MM hh:mm tt", TimeCulture)
            : value.ToString("hh:mm tt", TimeCulture);

    private sealed class DayRowView
    {
        public DayRowView(AttendanceDayDto day, string dayHeader)
        {
            Source = day;
            DayHeader = dayHeader;
            EmployeeName = day.EmployeeName;
            ShiftName = day.ShiftName ?? UiText.T("خارج الجدول", "Off roster");
            ScheduleText = day.ScheduledStart is { } start && day.ScheduledEnd is { } end
                ? start.ToString("hh:mm tt", TimeCulture) + " – " + Time(end, day.Date)
                : "—";
            FirstInText = day.FirstIn is { } firstIn ? Time(firstIn, day.Date) : "—";
            LastOutText = day.LastOut is { } lastOut
                ? Time(lastOut, day.Date)
                : day.Status == AttendanceDayStatus.Open ? UiText.T("لم ينصرف", "Not out yet") : "—";
            WorkedText = day.RecordCount > 0 ? HoursClockConverter.Format(day.WorkedHours) : "—";
            LateText = day.LateMinutes > 0 ? day.LateMinutes.ToString(TimeCulture) : "—";
            EarlyText = day.EarlyLeaveMinutes > 0 ? day.EarlyLeaveMinutes.ToString(TimeCulture) : "—";
            OvertimeText = day.OvertimeMinutes > 0 ? HoursClockConverter.Format(day.OvertimeMinutes / 60m) : "—";

            (StatusText, Tone) = day.Status switch
            {
                AttendanceDayStatus.Present => (UiText.T("حاضر", "Present"), "good"),
                AttendanceDayStatus.Late => (UiText.T("متأخر", "Late"), "warn"),
                AttendanceDayStatus.EarlyLeave => (UiText.T("خروج مبكر", "Left early"), "warn"),
                AttendanceDayStatus.LateAndEarly => (UiText.T("متأخر وخروج مبكر", "Late and left early"), "warn"),
                AttendanceDayStatus.Absent => (UiText.T("غائب", "Absent"), "bad"),
                AttendanceDayStatus.OnLeave => (UiText.T("إجازة", "On leave"), "leave"),
                AttendanceDayStatus.Unscheduled => (UiText.T("خارج الجدول", "Off roster"), "info"),
                AttendanceDayStatus.Open => (UiText.T("داخل الدوام", "On duty"), "good"),
                AttendanceDayStatus.Upcoming => (UiText.T("لم يبدأ بعد", "Upcoming"), "muted"),
                AttendanceDayStatus.Holiday => (UiText.T("عطلة رسمية", "Public holiday"), "leave"),
                _ => ("—", "muted")
            };
            // Worked on a holiday: keep the real status and mark the day.
            if (day.IsHoliday && day.Status != AttendanceDayStatus.Holiday)
                StatusText += UiText.T(" · عطلة", " · holiday");
        }

        public AttendanceDayDto Source { get; }
        public string DayHeader { get; }
        public string EmployeeName { get; }
        public string ShiftName { get; }
        public string ScheduleText { get; }
        public string FirstInText { get; }
        public string LastOutText { get; }
        public string WorkedText { get; }
        public string LateText { get; }
        public string EarlyText { get; }
        public string OvertimeText { get; }
        public string StatusText { get; }
        public string Tone { get; }
    }

    private sealed class AttendanceRowView
    {
        public AttendanceRowView(AttendanceRowDto row)
        {
            Source = row;
            EmployeeName = row.EmployeeName;
            WorkDate = row.WorkDate;
            var isCorrected = row.Status == AttendanceStatus.Corrected;
            var isInside = row.CheckIn.HasValue && !row.CheckOut.HasValue;
            CheckInText = row.CheckIn?.ToString("hh:mm tt", TimeCulture) ?? "—";

            // Show the date too when the check-out fell on a different day than the check-in.
            CheckOutText = row.CheckOut is not { } checkOut
                ? "—"
                : row.CheckIn.HasValue && checkOut.Date != row.CheckIn.Value.Date
                    ? checkOut.ToString("dd/MM hh:mm tt", TimeCulture)
                    : checkOut.ToString("hh:mm tt", TimeCulture);

            HoursText = row.CheckOut.HasValue ? HoursClockConverter.Format(row.WorkedHours) : "—";
            StatusText = isInside
                ? UiText.T("داخل الدوام", "On duty")
                : isCorrected
                    ? UiText.T("معدّل", "Corrected")
                    : row.CheckOut.HasValue
                        ? UiText.T("انصرف", "Checked out")
                        : "—";
            Tone = isInside ? "good" : isCorrected ? "warn" : "muted";
        }

        public AttendanceRowDto Source { get; }
        public string EmployeeName { get; }
        public DateTime WorkDate { get; }
        public string CheckInText { get; }
        public string CheckOutText { get; }
        public string HoursText { get; }
        public string StatusText { get; }
        public string Tone { get; }
    }
}
