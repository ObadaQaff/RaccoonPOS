using RaccoonWarehouse.Application.Service.Permissions;
using RaccoonWarehouse.Helpers.Localization;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Controls;
using IPermissionService = RaccoonWarehouse.Core.Permissions.IPermissionService;

namespace RaccoonWarehouse.Helpers.Reports
{
    /// <summary>
    /// The "period" drop-down of a report (today, yesterday, this week, ...). It fills the report's
    /// from/to date pickers and applies the user's "longest period" permission for that report:
    /// periods that start before the allowed date are not offered, the calendars do not go back
    /// further, and <see cref="EnsureAllowed"/> corrects any older date before the report loads.
    /// </summary>
    public sealed class ReportPeriodFilter
    {
        private const string CustomKey = "custom";
        private const string AllKey = "all";

        private readonly ComboBox _periodBox;
        private readonly DatePicker _fromPicker;
        private readonly DatePicker _toPicker;
        private readonly Func<Task>? _reload;
        private readonly int? _maxDays;
        private readonly string _initialKey;
        private readonly bool _includeAll;
        private bool _updating;

        private ReportPeriodFilter(ComboBox periodBox, DatePicker fromPicker, DatePicker toPicker, int? maxDays, Func<Task>? reload, string initialKey, bool includeAll)
        {
            _periodBox = periodBox;
            _fromPicker = fromPicker;
            _toPicker = toPicker;
            _maxDays = maxDays;
            _reload = reload;
            _initialKey = initialKey;
            _includeAll = includeAll;
        }

        /// <summary>The oldest date the user may see in this report; null when there is no limit.</summary>
        public DateTime? MinDate => _maxDays is int days ? DateTime.Today.AddDays(-days) : null;

        /// <param name="areaKey">Permission area of the report, e.g. "Sales.SalesReports.Sales".</param>
        /// <param name="reload">Reloads the report after the user picks a period (not called for the initial selection).</param>
        /// <param name="initialKey">Period the screen opens on: today, yesterday, this-week, this-month, last-7, last-14, last-month, last-year or all.</param>
        /// <param name="includeAll">Adds "all periods" (empty dates) for follow-up lists; not offered to a user with a period limit.</param>
        public static ReportPeriodFilter Attach(ComboBox periodBox, DatePicker fromPicker, DatePicker toPicker, string areaKey, Func<Task>? reload = null, string initialKey = "today", bool includeAll = false)
        {
            var permissions = (System.Windows.Application.Current as RaccoonWarehouse.App)?.ServiceProvider?
                .GetService(typeof(IPermissionService)) as IPermissionService;
            var maxDays = permissions?.GetLimit(areaKey, PermissionLimitRegistry.ReportMaxDays);

            var filter = new ReportPeriodFilter(periodBox, fromPicker, toPicker, maxDays, reload, initialKey, includeAll);
            filter.Initialize();
            return filter;
        }

        private void Initialize()
        {
            var today = DateTime.Today;
            var minDate = MinDate;

            _updating = true;
            try
            {
                _periodBox.Items.Clear();
                foreach (var (key, name, start, end) in BuildPeriods(today))
                {
                    if (minDate.HasValue && start < minDate.Value)
                        continue;
                    _periodBox.Items.Add(new ComboBoxItem { Content = name, Tag = new PeriodRange(key, start, end) });
                }
                if (_includeAll && !minDate.HasValue)
                    _periodBox.Items.Add(new ComboBoxItem { Content = UiText.T("كل الفترات", "All periods"), Tag = new PeriodRange(AllKey, today, today) });
                _periodBox.Items.Add(new ComboBoxItem { Content = UiText.T("مخصص", "Custom"), Tag = new PeriodRange(CustomKey, today, today) });

                _fromPicker.DisplayDateStart = minDate;
                _toPicker.DisplayDateStart = minDate;

                // Reports open on today ("today" is always inside the allowed period); a screen may ask
                // for another period, used only when the user is allowed to see it.
                var initialIndex = 0;
                for (var i = 0; i < _periodBox.Items.Count; i++)
                {
                    if (_periodBox.Items[i] is ComboBoxItem { Tag: PeriodRange candidate }
                        && candidate.Key != CustomKey && candidate.Key == _initialKey)
                    {
                        initialIndex = i;
                        break;
                    }
                }

                var initial = (PeriodRange)((ComboBoxItem)_periodBox.Items[initialIndex]).Tag;
                _periodBox.SelectedIndex = initialIndex;
                _fromPicker.SelectedDate = initial.Key == AllKey ? null : initial.From;
                _toPicker.SelectedDate = initial.Key == AllKey ? null : initial.To;
            }
            finally
            {
                _updating = false;
            }

            _periodBox.SelectionChanged += PeriodBox_SelectionChanged;
            _fromPicker.SelectedDateChanged += DatePicker_SelectedDateChanged;
            _toPicker.SelectedDateChanged += DatePicker_SelectedDateChanged;
        }

        private static IEnumerable<(string Key, string Name, DateTime From, DateTime To)> BuildPeriods(DateTime today)
        {
            // The week starts on Saturday.
            var weekStart = today.AddDays(-(((int)today.DayOfWeek + 1) % 7));
            var monthStart = new DateTime(today.Year, today.Month, 1);

            yield return ("today", UiText.T("اليوم", "Today"), today, today);
            yield return ("yesterday", UiText.T("الأمس", "Yesterday"), today.AddDays(-1), today.AddDays(-1));
            yield return ("this-week", UiText.T("هذا الأسبوع", "This week"), weekStart, today);
            yield return ("this-month", UiText.T("هذا الشهر", "This month"), monthStart, today);
            yield return ("last-7", UiText.T("آخر أسبوع", "Last week"), today.AddDays(-6), today);
            yield return ("last-14", UiText.T("آخر أسبوعين", "Last two weeks"), today.AddDays(-13), today);
            yield return ("last-month", UiText.T("آخر شهر", "Last month"), today.AddMonths(-1).AddDays(1), today);
            yield return ("last-year", UiText.T("آخر سنة", "Last year"), today.AddYears(-1).AddDays(1), today);
        }

        /// <summary>
        /// Brings the chosen dates inside the allowed period (also covers typed dates and empty pickers).
        /// Call it before every report load.
        /// </summary>
        public void EnsureAllowed()
        {
            if (MinDate is not DateTime minDate)
                return;

            _updating = true;
            try
            {
                if (_fromPicker.SelectedDate == null || _fromPicker.SelectedDate.Value.Date < minDate)
                    _fromPicker.SelectedDate = minDate;
                if (_toPicker.SelectedDate != null && _toPicker.SelectedDate.Value.Date < minDate)
                    _toPicker.SelectedDate = minDate;
            }
            finally
            {
                _updating = false;
            }
        }

        private async void PeriodBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_updating || (_periodBox.SelectedItem as ComboBoxItem)?.Tag is not PeriodRange range || range.Key == CustomKey)
                return;

            _updating = true;
            try
            {
                _fromPicker.SelectedDate = range.Key == AllKey ? null : range.From;
                _toPicker.SelectedDate = range.Key == AllKey ? null : range.To;
            }
            finally
            {
                _updating = false;
            }

            if (_reload == null)
                return;

            try
            {
                await _reload();
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"{UiText.T("خطأ", "Error")}: {ex.Message}", UiText.T("خطأ", "Error"));
            }
        }

        private void DatePicker_SelectedDateChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (_updating)
                return;

            EnsureAllowed();
            SelectCustom();
        }

        private void SelectCustom()
        {
            _updating = true;
            try
            {
                foreach (var item in _periodBox.Items)
                {
                    if (item is ComboBoxItem { Tag: PeriodRange { Key: CustomKey } } custom)
                    {
                        _periodBox.SelectedItem = custom;
                        break;
                    }
                }
            }
            finally
            {
                _updating = false;
            }
        }

        private sealed record PeriodRange(string Key, DateTime From, DateTime To);
    }
}
