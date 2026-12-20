using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Employees;
using RaccoonWarehouse.Domain.Employees.DTOs;
using RaccoonWarehouse.Helpers.Converters;
using RaccoonWarehouse.Helpers.Localization;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.Employees;

/// <summary>
/// Weekly roster: active employees x Saturday..Friday. Double-click a cell to change that weekday's shift
/// from that date onward (the weekly pattern repeats by itself, earlier weeks keep their shift).
/// </summary>
public partial class ShiftRosterWindow : Window
{
    private static readonly CultureInfo DateCulture = CultureInfo.InvariantCulture;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly DataGridColumn[] _dayColumns;
    private IReadOnlyList<RosterRowDto> _rows = Array.Empty<RosterRowDto>();
    private DateTime _weekStart = ShiftDayNames.WeekStart(DateTime.Today);
    private bool _busy;

    public ShiftRosterWindow(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
        InitializeComponent();
        _dayColumns = new DataGridColumn[] { Day0Column, Day1Column, Day2Column, Day3Column, Day4Column, Day5Column, Day6Column };
        ApplyLocalization();
        Loaded += async (_, _) => await LoadAsync();
    }

    private void ApplyLocalization()
    {
        Title = UiText.T("جدول الدوام الأسبوعي", "Weekly roster");
        TitleText.Text = UiText.T("جدول الدوام الأسبوعي", "Weekly roster");
        SubtitleText.Text = UiText.T("انقر مرتين على الخانة لتغيير الوردية من ذلك التاريخ فصاعداً", "Double-click a cell to change the shift from that date onward");
        SearchLabel.Text = UiText.T("بحث عن موظف", "Search employee");
        PrevWeekButton.Content = UiText.T("السابق", "Previous");
        ThisWeekButton.Content = UiText.T("هذا الأسبوع", "This week");
        NextWeekButton.Content = UiText.T("التالي", "Next");
        EmployeeColumn.Header = UiText.T("الموظف", "Employee");
        EmptyText.Text = UiText.T("لا يوجد موظفون نشطون.", "No active employees.");
    }

    private async void PrevWeek_Click(object sender, RoutedEventArgs e) { _weekStart = _weekStart.AddDays(-7); await LoadAsync(); }

    private async void NextWeek_Click(object sender, RoutedEventArgs e) { _weekStart = _weekStart.AddDays(7); await LoadAsync(); }

    private async void ThisWeek_Click(object sender, RoutedEventArgs e) { _weekStart = ShiftDayNames.WeekStart(DateTime.Today); await LoadAsync(); }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded)
            ApplyView();
    }

    private async Task LoadAsync()
    {
        if (_busy)
            return;
        _busy = true;
        try
        {
            WeekText.Text = _weekStart.ToString("dd/MM/yyyy", DateCulture) + "  –  " + _weekStart.AddDays(6).ToString("dd/MM/yyyy", DateCulture);
            for (var i = 0; i < 7; i++)
            {
                var date = _weekStart.AddDays(i);
                _dayColumns[i].Header = ShiftDayNames.Name(date.DayOfWeek) + "  " + date.ToString("dd/MM", DateCulture);
            }

            // Own scope = own DbContext for this load.
            await using var scope = _scopeFactory.CreateAsyncScope();
            _rows = await scope.ServiceProvider.GetRequiredService<IShiftService>().GetRosterAsync(_weekStart);
            ApplyView();
        }
        catch (Exception ex)
        {
            MessageText.Text = UiText.T("تعذر التحميل: ", "Load failed: ") + ex.Message;
        }
        finally
        {
            _busy = false;
        }
    }

    private void ApplyView()
    {
        var term = SearchBox.Text.Trim();
        var rows = _rows
            .Where(r => term.Length == 0 || r.EmployeeName.Contains(term, StringComparison.CurrentCultureIgnoreCase))
            .Select(r => new RosterRowView(r))
            .ToList();
        RosterGrid.ItemsSource = rows;
        EmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void RosterGrid_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (_busy || RosterGrid.CurrentCell.Item is not RosterRowView row || RosterGrid.CurrentCell.Column is not { } column)
            return;
        var index = Array.IndexOf(_dayColumns, column);
        if (index < 0)
            return;

        var cell = row.Source.Days[index];
        List<ShiftTemplateListItemDto> templates;
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            templates = (await scope.ServiceProvider.GetRequiredService<IShiftService>().GetTemplatesAsync())
                .Where(t => t.IsActive)
                .OrderBy(t => t.StartTime)
                .ToList();
        }
        catch (Exception ex)
        {
            MessageText.Text = ex.Message;
            return;
        }

        var currentTemplateId = cell.Shifts.Count == 1 ? cell.Shifts[0].ShiftTemplateId : (int?)null;
        var dialog = new RosterCellWindow(row.Source.EmployeeName, cell.Date, templates, currentTemplateId, cell.Shifts.Count == 0) { Owner = this };
        if (dialog.ShowDialog() != true)
            return;

        _busy = true;
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<IShiftService>()
                .SetRosterCellAsync(row.Source.EmployeeId, cell.Date, dialog.SelectedTemplateId);
            MessageText.Text = result.Success
                ? UiText.T("تم التحديث: ", "Updated: ") + row.Source.EmployeeName + " · " + ShiftDayNames.Name(cell.Date.DayOfWeek)
                    + UiText.T(" من ", " from ") + cell.Date.ToString("dd/MM/yyyy", DateCulture)
                : result.Message;
        }
        catch (Exception ex)
        {
            MessageText.Text = ex.Message;
        }
        finally
        {
            _busy = false;
        }
        await LoadAsync();
    }

    internal static string ShiftLine(EmployeeShiftDto shift)
        => shift.ShiftName + "\n" + TimeOfDay12Converter.Format(shift.StartTime) + " – " + TimeOfDay12Converter.Format(shift.EndTime);

    private sealed class RosterRowView
    {
        public RosterRowView(RosterRowDto source)
        {
            Source = source;
            EmployeeName = source.EmployeeName;
            var cells = source.Days.Select(d => new RosterCellView(d)).ToList();
            Day0 = cells[0]; Day1 = cells[1]; Day2 = cells[2]; Day3 = cells[3];
            Day4 = cells[4]; Day5 = cells[5]; Day6 = cells[6];
        }

        public RosterRowDto Source { get; }
        public string EmployeeName { get; }
        public RosterCellView Day0 { get; }
        public RosterCellView Day1 { get; }
        public RosterCellView Day2 { get; }
        public RosterCellView Day3 { get; }
        public RosterCellView Day4 { get; }
        public RosterCellView Day5 { get; }
        public RosterCellView Day6 { get; }
    }

    private sealed class RosterCellView
    {
        public RosterCellView(RosterCellDto cell)
        {
            IsRest = cell.Shifts.Count == 0;
            IsHoliday = cell.HolidayName != null;
            Text = IsRest
                ? UiText.T("راحة", "Rest")
                : string.Join("\n", cell.Shifts.Select(ShiftLine));
            if (IsHoliday)
                Text += "\n" + UiText.T("عطلة: ", "Holiday: ") + cell.HolidayName;
            ToolTip = UiText.T("انقر مرتين للتغيير", "Double-click to change");
        }

        public string Text { get; }
        public bool IsRest { get; }
        public bool IsHoliday { get; }
        public string ToolTip { get; }
    }
}
