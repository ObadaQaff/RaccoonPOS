using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.HR;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Domain.HR;
using RaccoonWarehouse.Helpers.Localization;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RaccoonWarehouse.Employees;

/// <summary>
/// Monthly attendance review before payroll: the manager approves overtime (or changes the hours)
/// and confirms or cancels the proposed late deduction. Absence and unpaid leave are shown only.
/// </summary>
public partial class PayrollAttendanceReviewWindow : Window
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private readonly IServiceScopeFactory _scopeFactory;
    private List<ReviewRow> _rows = new();
    private bool _busy;
    private bool _dirty;
    private int _loadVersion;
    // The month the rows on screen belong to; saving always uses it, never the picker.
    private DateTime _loadedMonth;
    private bool _revertingMonth;

    public PayrollAttendanceReviewWindow(IServiceScopeFactory scopeFactory, DateTime? month = null)
    {
        _scopeFactory = scopeFactory;
        InitializeComponent();
        ApplyLocalization();
        var start = month ?? DateTime.Today;
        _loadedMonth = new DateTime(start.Year, start.Month, 1);
        MonthPicker.SelectedDate = _loadedMonth;
        Loaded += async (_, _) => await LoadAsync();
        Closing += Window_Closing;
    }

    private void ApplyLocalization()
    {
        Title = UiText.T("مراجعة دوام الشهر", "Monthly attendance review");
        TitleText.Text = UiText.T("مراجعة دوام الشهر", "Monthly attendance review");
        SubtitleText.Text = UiText.T(
            "اعتمد الإضافي وثبّت أو ألغِ خصم التأخير قبل إنشاء كشف الرواتب. لرفض الإضافي اكتب 0 وعلّم «معتمد».",
            "Approve overtime and confirm or cancel the late deduction before generating payroll. To reject overtime, enter 0 and tick \"Approved\".");
        MonthLabel.Text = UiText.T("الشهر", "Month");
        SearchLabel.Text = UiText.T("بحث عن موظف", "Search employee");
        ApproveAllButton.Content = UiText.T("اعتماد كل الإضافي", "Approve all overtime");
        ConfirmAllLateButton.Content = UiText.T("تثبيت كل خصم التأخير", "Confirm all late deductions");
        CancelAllLateButton.Content = UiText.T("إلغاء كل خصم التأخير", "Cancel all late deductions");
        RefreshButton.Content = UiText.T("تحديث", "Refresh");
        ProposedOvertimeLabel.Text = UiText.T("الإضافي المقترح", "Proposed overtime");
        ApprovedOvertimeLabel.Text = UiText.T("الإضافي المعتمد", "Approved overtime");
        LateLabel.Text = UiText.T("خصم التأخير المثبّت", "Confirmed late deduction");
        AbsenceLabel.Text = UiText.T("خصم الغياب والإجازة بدون راتب", "Absence and unpaid leave");
        WaitingLabel.Text = UiText.T("موظفون بانتظار قرار", "Employees waiting for a decision");
        EmployeeColumn.Header = UiText.T("الموظف", "Employee");
        ProposedColumn.Header = UiText.T("إضافي مقترح", "Proposed overtime");
        ApprovedNormalColumn.Header = UiText.T("معتمد عادي (س:د)", "Approved normal (h:m)");
        ApprovedHolidayColumn.Header = UiText.T("معتمد عطل (س:د)", "Approved holiday (h:m)");
        ApprovedCheckColumn.Header = UiText.T("معتمد", "Approved");
        ApprovedAmountColumn.Header = UiText.T("مبلغ الإضافي", "Overtime amount");
        LateColumn.Header = UiText.T("التأخير", "Late");
        LateDecisionColumn.Header = UiText.T("قرار التأخير", "Late decision");
        AbsenceColumn.Header = UiText.T("الغياب", "Absence");
        UnpaidColumn.Header = UiText.T("إجازة بدون راتب", "Unpaid leave");
        NoteColumn.Header = UiText.T("ملاحظة", "Note");
        StateColumn.Header = UiText.T("الحالة", "State");
        SaveButton.Content = UiText.T("حفظ المراجعة", "Save review");
        CloseButton.Content = UiText.T("إغلاق", "Close");
        EmptyText.Text = UiText.T("لا يوجد موظفون نشطون.", "No active employees.");
    }

    private DateTime SelectedMonth
    {
        get
        {
            var date = MonthPicker.SelectedDate ?? DateTime.Today;
            return new DateTime(date.Year, date.Month, 1);
        }
    }

    private async void MonthPicker_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _revertingMonth)
            return;
        if (SelectedMonth == _loadedMonth && _rows.Count > 0)
            return; // another day of the same month
        if (_dirty && !ConfirmDiscard())
        {
            // Keep the unsaved rows and put the picker back on their month.
            _revertingMonth = true;
            MonthPicker.SelectedDate = _loadedMonth;
            _revertingMonth = false;
            return;
        }
        _dirty = false;
        await LoadAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private async Task LoadAsync()
    {
        if (_dirty && !ConfirmDiscard())
            return;

        var version = ++_loadVersion;
        var month = SelectedMonth;
        SetMessage(UiText.T("جاري التحميل...", "Loading..."), false);
        try
        {
            // Own scope = own DbContext, so this screen never collides with another screen's query.
            await using var scope = _scopeFactory.CreateAsyncScope();
            var data = await scope.ServiceProvider.GetRequiredService<IHrService>().GetPayrollAttendanceReviewAsync(month);
            if (version != _loadVersion)
                return; // another month was picked meanwhile
            _loadedMonth = month;

            _rows = data.Select(x => new ReviewRow(x, OnRowChanged)).ToList();
            _dirty = false;
            var locked = _rows.Count > 0 && _rows[0].IsLocked;
            SaveButton.IsEnabled = !locked && _rows.Count > 0;
            ApproveAllButton.IsEnabled = ConfirmAllLateButton.IsEnabled = CancelAllLateButton.IsEnabled = !locked;
            ApplyView();
            UpdateTotals();
            SetMessage(locked
                ? UiText.T("كشف رواتب هذا الشهر معتمد أو مدفوع: المراجعة للعرض فقط.", "This month's payroll is approved or paid: the review is view-only.")
                : string.Empty, locked);
        }
        catch (Exception ex)
        {
            if (version == _loadVersion)
                SetMessage(UiText.T("تعذر التحميل: ", "Load failed: ") + ex.Message, true);
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded)
            ApplyView();
    }

    private void ApplyView()
    {
        var term = SearchBox.Text.Trim();
        var view = term.Length == 0
            ? _rows
            : _rows.Where(r => r.EmployeeName.Contains(term, StringComparison.CurrentCultureIgnoreCase)).ToList();
        ReviewGrid.ItemsSource = view;
        EmptyText.Visibility = view.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnRowChanged()
    {
        _dirty = true;
        UpdateTotals();
    }

    private void UpdateTotals()
    {
        ProposedOvertimeValue.Text = _rows.Sum(r => r.ProposedAmount).ToString("N3", Invariant);
        ApprovedOvertimeValue.Text = _rows.Sum(r => r.ApprovedAmount).ToString("N3", Invariant);
        LateValue.Text = _rows.Sum(r => r.ConfirmedLateAmount).ToString("N3", Invariant);
        AbsenceValue.Text = _rows.Sum(r => r.AbsenceAndUnpaidAmount).ToString("N3", Invariant);
        WaitingValue.Text = _rows.Count(r => r.NeedsDecision).ToString(Invariant);
    }

    private void SetMessage(string text, bool isError)
    {
        MessageText.Text = text;
        MessageText.Foreground = new SolidColorBrush(isError ? Color.FromRgb(0xC6, 0x28, 0x28) : Color.FromRgb(0x1E, 0x7B, 0x3A));
    }

    // Approves the proposed hours for everyone who has proposed overtime and is not decided yet.
    private void ApproveAll_Click(object sender, RoutedEventArgs e)
    {
        var count = 0;
        foreach (var row in _rows.Where(r => r.HasProposedOvertime && !r.OvertimeApproved))
        {
            row.ApproveProposed();
            count++;
        }
        SetMessage(UiText.T($"تم اعتماد إضافي {count} موظف. اضغط «حفظ المراجعة».", $"Approved overtime for {count} employee(s). Press \"Save review\"."), false);
    }

    private void ConfirmAllLate_Click(object sender, RoutedEventArgs e) => SetAllLate(PayrollAttendanceReviewRowDto.LateConfirmed);

    private void CancelAllLate_Click(object sender, RoutedEventArgs e) => SetAllLate(PayrollAttendanceReviewRowDto.LateCancelled);

    private void SetAllLate(int decision)
    {
        var count = 0;
        foreach (var row in _rows.Where(r => r.CanDecideLate && r.LateDecision != decision))
        {
            row.LateDecision = decision;
            count++;
        }
        SetMessage(UiText.T($"تم تحديث قرار التأخير لـ {count} موظف. اضغط «حفظ المراجعة».", $"Late decision updated for {count} employee(s). Press \"Save review\"."), false);
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
            return;
        // A hours box that still has the keyboard focus has not pushed its text to the row yet.
        SaveButton.Focus();

        var invalid = _rows.FirstOrDefault(r => r.HasInvalidHours);
        if (invalid != null)
        {
            SetMessage(UiText.T($"ساعات غير صحيحة عند «{invalid.EmployeeName}». اكتبها مثل 2:30 أو 2.5.", $"Invalid hours for \"{invalid.EmployeeName}\". Enter them like 2:30 or 2.5."), true);
            return;
        }

        _busy = true;
        SaveButton.IsEnabled = false;
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var userId = scope.ServiceProvider.GetRequiredService<IUserSession>().CurrentUserId;
            var result = await scope.ServiceProvider.GetRequiredService<IHrService>()
                .SavePayrollAttendanceReviewAsync(_loadedMonth, _rows.Select(r => r.ToEdit()).ToList(), userId);
            if (!result.Success)
            {
                SetMessage(result.Errors.Count > 0 ? string.Join(Environment.NewLine, result.Errors) : result.Message, true);
                return;
            }

            _dirty = false;
            await LoadAsync();
            SetMessage(UiText.T("تم حفظ المراجعة.", "Review saved."), false);
        }
        catch (UnauthorizedAccessException)
        {
            SetMessage(UiText.T("لا تملك صلاحية اعتماد مراجعة الدوام.", "You do not have permission to save the attendance review."), true);
        }
        catch (Exception ex)
        {
            SetMessage(ex.Message, true);
        }
        finally
        {
            _busy = false;
            SaveButton.IsEnabled = _rows.Count > 0 && !_rows[0].IsLocked;
        }
    }

    private bool ConfirmDiscard()
        => MessageBox.Show(
            this,
            UiText.T("توجد تغييرات غير محفوظة. تجاهلها؟", "There are unsaved changes. Discard them?"),
            UiText.T("تغييرات غير محفوظة", "Unsaved changes"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No) == MessageBoxResult.Yes;

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_dirty && !ConfirmDiscard())
            e.Cancel = true;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private static string Hours(int minutes) => (minutes / 60).ToString(Invariant) + ":" + (minutes % 60).ToString("00", Invariant);

    // "2:30", "2.5" or "2" -> minutes.
    private static bool TryParseHours(string? text, out int minutes)
    {
        minutes = 0;
        var value = (text ?? string.Empty).Trim();
        if (value.Length == 0)
            return true;

        var parts = value.Split(':');
        if (parts.Length == 2
            && int.TryParse(parts[0], NumberStyles.None, Invariant, out var h)
            && int.TryParse(parts[1], NumberStyles.None, Invariant, out var m)
            && m < 60 && h <= 744)
        {
            minutes = h * 60 + m;
            return true;
        }
        if (parts.Length == 1
            && decimal.TryParse(value, NumberStyles.AllowDecimalPoint, Invariant, out var hours)
            && hours >= 0 && hours <= 744)
        {
            minutes = (int)Math.Round(hours * 60m, MidpointRounding.AwayFromZero);
            return true;
        }
        return false;
    }

    private sealed record LateOption(int Id, string Name);

    private sealed class ReviewRow : INotifyPropertyChanged
    {
        private static readonly IReadOnlyList<LateOption> Options = new[]
        {
            new LateOption(PayrollAttendanceReviewRowDto.LateWaiting, UiText.T("بانتظار القرار", "Waiting")),
            new LateOption(PayrollAttendanceReviewRowDto.LateConfirmed, UiText.T("تثبيت كخصم", "Confirm deduction")),
            new LateOption(PayrollAttendanceReviewRowDto.LateCancelled, UiText.T("إلغاء الخصم", "Cancel deduction"))
        };

        private readonly PayrollAttendanceReviewRowDto _source;
        private readonly Action _changed;
        private string _approvedText;
        private string _holidayApprovedText;
        private int _approvedMinutes;
        private int _holidayApprovedMinutes;
        private bool _approvedValid = true;
        private bool _holidayValid = true;
        private bool _overtimeApproved;
        private int _lateDecision;
        private string _note;

        public ReviewRow(PayrollAttendanceReviewRowDto source, Action changed)
        {
            _source = source;
            _changed = changed;
            var s = source.Summary;
            // Not decided yet: the boxes start with the proposed hours so one tick approves them.
            _approvedMinutes = source.OvertimeApproved ? source.ApprovedOvertimeMinutes : s.OvertimeMinutes;
            _holidayApprovedMinutes = source.OvertimeApproved ? source.ApprovedHolidayOvertimeMinutes : s.HolidayOvertimeMinutes;
            _approvedText = Hours(_approvedMinutes);
            _holidayApprovedText = Hours(_holidayApprovedMinutes);
            _overtimeApproved = source.OvertimeApproved;
            _lateDecision = source.LateDecision;
            _note = source.Note ?? string.Empty;

            EmployeeName = s.EmployeeName;
            DailyRateText = UiText.T("أجر اليوم: ", "Daily rate: ") + s.DailyRate.ToString("N3", Invariant)
                + (s.ProrationFactor < 1m ? UiText.T(" · راتب نسبي ", " · prorated ") + (s.ProrationFactor * 100m).ToString("0", Invariant) + "%" : string.Empty);
            ProposedAmount = s.OvertimeAmount + s.HolidayOvertimeAmount;
            ProposedText = HasProposedOvertime
                ? UiText.T("عادي ", "Normal ") + Hours(s.OvertimeMinutes) + UiText.T(" · عطل ", " · Holiday ") + Hours(s.HolidayOvertimeMinutes)
                    + Environment.NewLine + ProposedAmount.ToString("N3", Invariant)
                : "—";
            LateText = s.LateMinutes > 0
                ? s.LateMinutes.ToString(Invariant) + UiText.T(" د", " min") + Environment.NewLine + s.LateDeductionAmount.ToString("N3", Invariant)
                : "—";
            AbsenceText = s.AbsentDays > 0
                ? s.AbsentDays.ToString("0.#", Invariant) + UiText.T(" يوم", " day(s)") + Environment.NewLine + s.AbsenceAmount.ToString("N3", Invariant)
                : "—";
            UnpaidText = s.UnpaidLeaveDays > 0
                ? s.UnpaidLeaveDays.ToString("0.#", Invariant) + UiText.T(" يوم", " day(s)") + Environment.NewLine + s.UnpaidLeaveAmount.ToString("N3", Invariant)
                : "—";
            AbsenceAndUnpaidAmount = s.AbsenceAmount + s.UnpaidLeaveAmount;
        }

        public string EmployeeName { get; }
        public string DailyRateText { get; }
        public string ProposedText { get; }
        public string LateText { get; }
        public string AbsenceText { get; }
        public string UnpaidText { get; }
        public decimal ProposedAmount { get; }
        public decimal AbsenceAndUnpaidAmount { get; }
        public IReadOnlyList<LateOption> LateOptions => Options;
        public bool IsLocked => _source.IsLocked;
        public bool CanEdit => !_source.IsLocked;
        public bool HasProposedOvertime => _source.Summary.OvertimeMinutes > 0 || _source.Summary.HolidayOvertimeMinutes > 0;
        // A late decision only matters when there is a proposed amount to deduct.
        public bool CanDecideLate => !_source.IsLocked && _source.Summary.LateDeductionAmount > 0m;
        public bool HasInvalidHours => !_approvedValid || !_holidayValid;

        public string ApprovedText
        {
            get => _approvedText;
            set
            {
                _approvedValid = TryParseHours(value, out var minutes);
                if (_approvedValid)
                    _approvedMinutes = minutes;
                _approvedText = _approvedValid ? Hours(minutes) : value;
                Raise(nameof(ApprovedText));
            }
        }

        public string HolidayApprovedText
        {
            get => _holidayApprovedText;
            set
            {
                _holidayValid = TryParseHours(value, out var minutes);
                if (_holidayValid)
                    _holidayApprovedMinutes = minutes;
                _holidayApprovedText = _holidayValid ? Hours(minutes) : value;
                Raise(nameof(HolidayApprovedText));
            }
        }

        public bool OvertimeApproved
        {
            get => _overtimeApproved;
            set
            {
                if (_overtimeApproved == value)
                    return;
                _overtimeApproved = value;
                Raise(nameof(OvertimeApproved));
            }
        }

        public int LateDecision
        {
            get => _lateDecision;
            set
            {
                if (_lateDecision == value)
                    return;
                _lateDecision = value;
                Raise(nameof(LateDecision));
            }
        }

        public string Note
        {
            get => _note;
            set
            {
                var text = value ?? string.Empty;
                if (_note == text)
                    return;
                _note = text;
                Raise(nameof(Note));
            }
        }

        public decimal ApprovedAmount
        {
            get
            {
                if (!_overtimeApproved)
                    return 0m;
                var s = _source.Summary;
                return PayrollAttendanceReviewRowDto.OvertimeAmountFor(_approvedMinutes, s.OvertimeMinutes, s.OvertimeAmount, _source.OvertimeMinuteRate)
                    + PayrollAttendanceReviewRowDto.OvertimeAmountFor(_holidayApprovedMinutes, s.HolidayOvertimeMinutes, s.HolidayOvertimeAmount, _source.HolidayOvertimeMinuteRate);
            }
        }

        public string ApprovedAmountText => _overtimeApproved ? ApprovedAmount.ToString("N3", Invariant) : "—";

        public decimal ConfirmedLateAmount
            => _lateDecision == PayrollAttendanceReviewRowDto.LateConfirmed ? _source.Summary.LateDeductionAmount : 0m;

        public bool NeedsDecision
            => !_source.IsLocked
                && ((HasProposedOvertime && !_overtimeApproved)
                    || (_source.Summary.LateDeductionAmount > 0m && _lateDecision == PayrollAttendanceReviewRowDto.LateWaiting));

        // Approved hours that differ from what attendance proposes now (edited by hand, or attendance changed later).
        private bool DiffersFromProposal
            => _overtimeApproved
                && (_approvedMinutes != _source.Summary.OvertimeMinutes || _holidayApprovedMinutes != _source.Summary.HolidayOvertimeMinutes);

        public string StateText
            => NeedsDecision ? UiText.T("بانتظار قرار", "Waiting")
                : DiffersFromProposal ? UiText.T("المعتمد يختلف عن المقترح", "Differs from proposal")
                : HasProposedOvertime || _source.Summary.LateDeductionAmount > 0m ? UiText.T("تم القرار", "Decided")
                : "—";

        public Brush StateBrush
            => new SolidColorBrush(NeedsDecision ? Color.FromRgb(0xC6, 0x28, 0x28)
                : DiffersFromProposal ? Color.FromRgb(0xA8, 0x62, 0x0B)
                : Color.FromRgb(0x1E, 0x7B, 0x3A));

        public void ApproveProposed()
        {
            _approvedMinutes = _source.Summary.OvertimeMinutes;
            _holidayApprovedMinutes = _source.Summary.HolidayOvertimeMinutes;
            _approvedValid = _holidayValid = true;
            _approvedText = Hours(_approvedMinutes);
            _holidayApprovedText = Hours(_holidayApprovedMinutes);
            _overtimeApproved = true;
            Raise(nameof(ApprovedText));
            Raise(nameof(HolidayApprovedText));
            Raise(nameof(OvertimeApproved));
        }

        public PayrollAttendanceReviewEditDto ToEdit() => new()
        {
            EmployeeId = _source.Summary.EmployeeId,
            ApprovedOvertimeMinutes = _overtimeApproved ? _approvedMinutes : 0,
            ApprovedHolidayOvertimeMinutes = _overtimeApproved ? _holidayApprovedMinutes : 0,
            OvertimeApproved = _overtimeApproved,
            LateDecision = _lateDecision,
            Note = _note
        };

        public event PropertyChangedEventHandler? PropertyChanged;

        // Every edit refreshes the derived cells of the row and the window totals.
        private void Raise(string property)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ApprovedAmountText)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StateText)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StateBrush)));
            _changed();
        }
    }
}
