using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.HR;
using RaccoonWarehouse.Helpers.Localization;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.Employees;

/// <summary>Public holidays calendar: a day (or range) on it is never counted as an absence.</summary>
public partial class HrHolidaysWindow : Window
{
    private readonly IServiceScopeFactory _scopeFactory;
    private int _editingId;
    private bool _busy;

    public HrHolidaysWindow(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
        InitializeComponent();
        ApplyLocalization();

        var thisYear = DateTime.Today.Year;
        for (var year = thisYear - 2; year <= thisYear + 2; year++)
            YearCombo.Items.Add(year);
        YearCombo.SelectedItem = thisYear;

        ClearForm();
        Loaded += async (_, _) => await LoadAsync();
    }

    /// <summary>True once a holiday was added, changed or deleted, so the caller can refresh.</summary>
    public bool Changed { get; private set; }

    private int SelectedYear => YearCombo.SelectedItem is int year ? year : DateTime.Today.Year;

    private void ApplyLocalization()
    {
        Title = UiText.T("العطل الرسمية", "Public holidays");
        TitleText.Text = UiText.T("العطل الرسمية", "Public holidays");
        SubtitleText.Text = UiText.T("الموظف لا يُحسب غائباً في أيام العطل", "Employees are not counted absent on these days");
        NameLabel.Text = UiText.T("اسم العطلة", "Holiday name");
        StartLabel.Text = UiText.T("من تاريخ", "From date");
        EndLabel.Text = UiText.T("إلى تاريخ", "To date");
        NotesLabel.Text = UiText.T("ملاحظات", "Notes");
        SaveButton.Content = UiText.T("حفظ", "Save");
        NewButton.Content = UiText.T("جديد", "New");
        DeleteButton.Content = UiText.T("حذف", "Delete");
        YearLabel.Text = UiText.T("السنة", "Year");
        NameColumn.Header = UiText.T("العطلة", "Holiday");
        FromColumn.Header = UiText.T("من", "From");
        ToColumn.Header = UiText.T("إلى", "To");
        DaysColumn.Header = UiText.T("الأيام", "Days");
        NotesColumn.Header = UiText.T("ملاحظات", "Notes");
        EmptyText.Text = UiText.T("لا توجد عطل مسجلة لهذه السنة.", "No holidays recorded for this year.");
    }

    private async Task LoadAsync()
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var holidays = await scope.ServiceProvider.GetRequiredService<IAttendanceDayService>().GetHolidaysAsync(SelectedYear);
            HolidaysGrid.ItemsSource = holidays;
            EmptyText.Visibility = holidays.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            MessageText.Text = UiText.T("تعذر التحميل: ", "Load failed: ") + ex.Message;
        }
    }

    private void ClearForm()
    {
        _editingId = 0;
        HolidaysGrid.SelectedItem = null;
        FormTitle.Text = UiText.T("عطلة جديدة", "New holiday");
        NameBox.Text = string.Empty;
        NotesBox.Text = string.Empty;
        var start = SelectedYear == DateTime.Today.Year ? DateTime.Today : new DateTime(SelectedYear, 1, 1);
        StartDatePicker.SelectedDate = start;
        EndDatePicker.SelectedDate = start;
        DeleteButton.IsEnabled = false;
        MessageText.Text = string.Empty;
    }

    private async void Year_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded)
            return;
        ClearForm();
        await LoadAsync();
    }

    // Moving the start past the end drags the end with it (one-day holiday by default).
    private void StartDate_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (StartDatePicker.SelectedDate is { } start
            && (EndDatePicker.SelectedDate is not { } end || end < start))
            EndDatePicker.SelectedDate = start;
    }

    private void HolidaysGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (HolidaysGrid.SelectedItem is not PublicHolidayDto holiday)
            return;
        _editingId = holiday.Id;
        FormTitle.Text = UiText.T("تعديل عطلة", "Edit holiday");
        NameBox.Text = holiday.Name;
        StartDatePicker.SelectedDate = holiday.StartDate;
        EndDatePicker.SelectedDate = holiday.EndDate;
        NotesBox.Text = holiday.Notes ?? string.Empty;
        DeleteButton.IsEnabled = true;
        MessageText.Text = string.Empty;
    }

    private void New_Click(object sender, RoutedEventArgs e) => ClearForm();

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
            return;
        if (string.IsNullOrWhiteSpace(NameBox.Text))
        {
            MessageText.Text = UiText.T("اكتب اسم العطلة.", "Enter the holiday name.");
            return;
        }
        if (StartDatePicker.SelectedDate is not { } start || EndDatePicker.SelectedDate is not { } end)
        {
            MessageText.Text = UiText.T("اختر تاريخ البداية والنهاية.", "Pick the start and end dates.");
            return;
        }
        if (end < start)
        {
            MessageText.Text = UiText.T("تاريخ النهاية قبل تاريخ البداية.", "End date is before start date.");
            return;
        }

        _busy = true;
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IAttendanceDayService>()
                .SaveHolidayAsync(new PublicHolidayDto(_editingId, NameBox.Text, start, end, NotesBox.Text));
            Changed = true;

            // Show the year of the saved holiday so it appears in the list.
            if (start.Year != SelectedYear && YearCombo.Items.Contains(start.Year))
                YearCombo.SelectedItem = start.Year; // Year_Changed reloads and clears the form
            else
            {
                ClearForm();
                await LoadAsync();
            }
        }
        catch (Exception ex)
        {
            MessageText.Text = UiText.T("تعذر الحفظ: ", "Save failed: ") + ex.Message;
        }
        finally
        {
            _busy = false;
        }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _editingId == 0)
            return;

        var answer = MessageBox.Show(
            UiText.T("حذف العطلة «", "Delete the holiday \"") + NameBox.Text.Trim() + UiText.T("»؟ لا يمكن التراجع.", "\"? This cannot be undone."),
            UiText.T("تأكيد الحذف", "Confirm delete"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
            return;

        _busy = true;
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IAttendanceDayService>().DeleteHolidayAsync(_editingId);
            Changed = true;
            ClearForm();
            await LoadAsync();
        }
        catch (Exception ex)
        {
            MessageText.Text = UiText.T("تعذر الحذف: ", "Delete failed: ") + ex.Message;
        }
        finally
        {
            _busy = false;
        }
    }
}
