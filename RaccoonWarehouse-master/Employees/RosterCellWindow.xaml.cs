using RaccoonWarehouse.Domain.Employees.DTOs;
using RaccoonWarehouse.Helpers.Converters;
using RaccoonWarehouse.Helpers.Localization;
using System.Globalization;
using System.Windows;

namespace RaccoonWarehouse.Employees;

/// <summary>Picks the shift (or rest) for one roster cell. The caller applies it from that date onward.</summary>
public partial class RosterCellWindow : Window
{
    public RosterCellWindow(string employeeName, DateTime date, IReadOnlyList<ShiftTemplateListItemDto> templates, int? currentTemplateId, bool isRest)
    {
        InitializeComponent();
        Title = UiText.T("تغيير الوردية", "Change shift");
        EmployeeText.Text = employeeName;
        DateText.Text = ShiftDayNames.Name(date.DayOfWeek) + "  " + date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        ShiftLabel.Text = UiText.T("الوردية", "Shift");
        NoteText.Text = UiText.T(
            "يُطبَّق على كل يوم " + ShiftDayNames.Name(date.DayOfWeek) + " من هذا التاريخ فصاعداً. الأسابيع السابقة لا تتغير.",
            "Applies to every " + ShiftDayNames.Name(date.DayOfWeek) + " from this date onward. Earlier weeks do not change.");
        SaveButton.Content = UiText.T("تطبيق", "Apply");
        CancelButton.Content = UiText.T("إلغاء", "Cancel");

        var choices = new List<ShiftChoice> { new(null, UiText.T("راحة (بدون وردية)", "Rest (no shift)")) };
        choices.AddRange(templates.Select(t => new ShiftChoice(t.Id,
            t.Name + "   " + TimeOfDay12Converter.Format(t.StartTime) + " – " + TimeOfDay12Converter.Format(t.EndTime))));
        ShiftCombo.ItemsSource = choices;
        ShiftCombo.SelectedItem = isRest
            ? choices[0]
            : choices.FirstOrDefault(c => c.Id == currentTemplateId) ?? choices[0];
    }

    /// <summary>The chosen shift template; null means rest day.</summary>
    public int? SelectedTemplateId { get; private set; }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        SelectedTemplateId = (ShiftCombo.SelectedItem as ShiftChoice)?.Id;
        DialogResult = true;
    }

    private sealed record ShiftChoice(int? Id, string Text);
}
