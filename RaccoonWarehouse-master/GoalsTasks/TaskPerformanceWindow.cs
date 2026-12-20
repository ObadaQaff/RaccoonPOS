using RaccoonWarehouse.Core.GoalsTasks;
using RaccoonWarehouse.Domain.GoalsTasks;
using RaccoonWarehouse.Helpers.Localization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace RaccoonWarehouse.GoalsTasks;

// Per employee: tasks due in the period, completed, on time, open, overdue and average days to complete.
public sealed class TaskPerformanceWindow : Window
{
    public TaskPerformanceWindow(IWorkRoutineService routines)
    {
        var shell = new WorkShell(this, UiText.T("تقرير أداء المهام", "Task performance"), 1100, 760);
        MinWidth = 800;
        shell.SetSubtitle(UiText.T("المهام المستحقة في الفترة (أو المُنشأة فيها إن لم يكن لها موعد)، بدون الملغاة.", "Tasks due in the period (or created in it when they have no due date), cancelled tasks excluded."));

        var filter = shell.Card();
        var row = new WrapPanel();
        filter.Children.Add(row);
        StackPanel Field() { var cell = new StackPanel { Margin = new Thickness(0, 0, 14, 0), Width = 190 }; row.Children.Add(cell); return cell; }
        var today = DateTime.Today;
        var from = WorkUi.DocField(Field(), UiText.T("من", "From"), new DatePicker { SelectedDate = new DateTime(today.Year, today.Month, 1) });
        var to = WorkUi.DocField(Field(), UiText.T("إلى", "To"), new DatePicker { SelectedDate = today });
        var buttons = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 1) };
        row.Children.Add(buttons);

        var summary = new UniformGrid4();
        shell.Body.Children.Add(summary.Grid);

        var table = shell.Card();
        var grid = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, MinHeight = 260 };
        grid.SetResourceReference(StyleProperty, "Doc.DataGrid");
        foreach (var (header, path, width) in new[]
        {
            (UiText.T("الموظف", "Employee"), nameof(TaskPerformanceRow.Name), 0.0),
            (UiText.T("المهام", "Tasks"), nameof(TaskPerformanceRow.Assigned), 90.0),
            (UiText.T("مكتملة", "Completed"), nameof(TaskPerformanceRow.Completed), 90.0),
            (UiText.T("نسبة الإنجاز %", "Completion %"), nameof(TaskPerformanceRow.CompletionPercent), 120.0),
            (UiText.T("في الموعد %", "On time %"), nameof(TaskPerformanceRow.OnTimePercent), 110.0),
            (UiText.T("مفتوحة", "Open"), nameof(TaskPerformanceRow.Open), 90.0),
            (UiText.T("متأخرة", "Overdue"), nameof(TaskPerformanceRow.Overdue), 90.0),
            (UiText.T("متوسط أيام الإنجاز", "Avg. days to complete"), nameof(TaskPerformanceRow.AverageDays), 150.0)
        })
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = header, Binding = new Binding(path),
                Width = width == 0 ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(width)
            });
        table.Children.Add(grid);
        var empty = new TextBlock { Text = UiText.T("لا توجد مهام في هذه الفترة.", "No tasks in this period."), Foreground = WorkUi.Paint("#8A9AA5"), Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
        table.Children.Add(empty);

        async Task Show()
        {
            var start = from.SelectedDate ?? today;
            var end = to.SelectedDate ?? today;
            var rows = await shell.Load(() => routines.GetPerformanceAsync(start, end));
            grid.ItemsSource = rows;
            empty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            var total = rows.Sum(x => x.Assigned);
            var done = rows.Sum(x => x.Completed);
            var onTime = rows.Sum(x => x.CompletedOnTime);
            summary.Set(total.ToString(), total == 0 ? "0%" : $"{100m * done / total:0.#}%", done == 0 ? "0%" : $"{100m * onTime / done:0.#}%", rows.Sum(x => x.Overdue).ToString());
        }
        shell.AddButton(buttons, UiText.T("عرض", "Show"), "Work.FilterButton", Show);
        shell.Action(UiText.T("إغلاق", "Close"), "Work.ActionGhostButton", () => { Close(); return Task.CompletedTask; });
        Loaded += async (_, _) => await WorkUi.RunUi(this, Show);
    }

    // Four summary cards in the Work.StatCard look.
    private sealed class UniformGrid4
    {
        private readonly TextBlock[] _values = new TextBlock[4];
        public System.Windows.Controls.Primitives.UniformGrid Grid { get; } = new() { Columns = 4, Margin = new Thickness(0, 0, -10, 12) };
        public UniformGrid4()
        {
            var labels = new[] { UiText.T("إجمالي المهام", "Total tasks"), UiText.T("نسبة الإنجاز", "Completion"), UiText.T("الإنجاز في الموعد", "Completed on time"), UiText.T("متأخرة الآن", "Overdue now") };
            var colors = new[] { "#2478D4", "#1E8A4C", "#6A45C2", "#D64545" };
            for (var i = 0; i < 4; i++)
            {
                var card = new Border { BorderBrush = WorkUi.Paint(colors[i]) };
                card.SetResourceReference(StyleProperty, "Work.StatCard");
                var panel = new StackPanel();
                var label = new TextBlock { Text = labels[i] };
                label.SetResourceReference(StyleProperty, "Work.StatLabel");
                _values[i] = new TextBlock { Text = "—" };
                _values[i].SetResourceReference(StyleProperty, "Work.StatValue");
                panel.Children.Add(label);
                panel.Children.Add(_values[i]);
                card.Child = panel;
                Grid.Children.Add(card);
            }
        }
        public void Set(params string[] values)
        {
            for (var i = 0; i < 4; i++) _values[i].Text = values[i];
        }
    }
}
