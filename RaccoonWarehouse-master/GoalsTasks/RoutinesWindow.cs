using RaccoonWarehouse.Core.GoalsTasks;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.GoalsTasks;
using RaccoonWarehouse.Helpers.Localization;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.GoalsTasks;

// List of recurring tasks. Each one creates a task per assignee on its due days (when the task lists open).
public sealed class RoutinesWindow : Window
{
    private readonly IGoalsTasksService _service;
    private readonly IWorkRoutineService _routines;
    private readonly IPermissionService _permissions;
    private readonly WorkShell _shell;
    private readonly StackPanel _list;

    public RoutinesWindow(IGoalsTasksService service, IWorkRoutineService routines, IPermissionService permissions)
    {
        _service = service;
        _routines = routines;
        _permissions = permissions;
        _shell = new WorkShell(this, UiText.T("المهام المتكررة", "Recurring tasks"), 980, 760);
        MinWidth = 700;
        _shell.SetSubtitle(UiText.T("مهام تُنشأ تلقائياً يومياً أو أسبوعياً أو شهرياً لكل موظف محدد.", "Tasks created automatically every day, week or month for each selected employee."));
        _list = _shell.Card();
        _shell.Action(UiText.T("إضافة مهمة متكررة", "Add recurring task"), "Work.ActionButton", () => EditAsync(null));
        _shell.Action(UiText.T("إنشاء مهام اليوم الآن", "Create today's tasks now"), "Work.ActionGhostButton", async () =>
        {
            var created = await _shell.Load(() => _routines.RunDailyAsync());
            MessageBox.Show(this, UiText.T($"تم إنشاء {created} مهمة.", $"{created} task(s) created."), Title, MessageBoxButton.OK, MessageBoxImage.Information);
        });
        _shell.Action(UiText.T("تحديث", "Refresh"), "Work.ActionGhostButton", LoadAsync);
        _shell.Action(UiText.T("إغلاق", "Close"), "Work.ActionGhostButton", () => { Close(); return Task.CompletedTask; });
        Loaded += async (_, _) => await WorkUi.RunUi(this, LoadAsync);
    }

    private async Task LoadAsync()
    {
        var templates = await _shell.Load(() => _routines.GetTemplatesAsync());
        _list.Children.Clear();
        if (templates.Count == 0)
        {
            _list.Children.Add(new TextBlock
            {
                Text = UiText.T("لا توجد مهام متكررة بعد. أضف مهمة مثل «جرد الثلاجة» أو «فحص الصلاحيات».", "No recurring tasks yet. Add one such as a fridge check or an expiry review."),
                Foreground = WorkUi.Paint("#8A9AA5"), FontSize = 14, TextWrapping = TextWrapping.Wrap
            });
            return;
        }
        foreach (var template in templates)
        {
            var row = new DockPanel();
            var chips = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            chips.Children.Add(WorkUi.Chip(WorkUi.Priority(template.Priority), WorkUi.PriorityColors(template.Priority)));
            chips.Children.Add(template.IsActive
                ? WorkUi.Chip(UiText.T("مفعّلة", "Active"), ("#1E8A4C", "#E3F6EC"))
                : WorkUi.Chip(UiText.T("موقوفة", "Paused"), ("#6B7680", "#ECEFF1")));
            DockPanel.SetDock(chips, Dock.Right);
            row.Children.Add(chips);
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = template.Title, FontSize = 15, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap });
            var names = string.Join(UiText.T("، ", ", "), template.Assignees.Select(x => x.Employee?.FullName).Where(x => !string.IsNullOrWhiteSpace(x)));
            var due = template.DueAfterDays == 0 ? UiText.T("تستحق في نفس اليوم", "Due the same day")
                : UiText.T($"تستحق بعد {template.DueAfterDays} يوم", $"Due after {template.DueAfterDays} day(s)");
            var items = template.Items.Count > 0 ? UiText.T($"{template.Items.Count} بنود فحص", $"{template.Items.Count} checklist item(s)") : null;
            text.Children.Add(new TextBlock
            {
                Text = string.Join("   ·   ", new[] { WorkUi.Recurrence(template), due, items }.Where(x => x != null)),
                FontSize = 12, Foreground = WorkUi.Paint("#2478D4"), Margin = new Thickness(0, 2, 0, 0)
            });
            text.Children.Add(new TextBlock { Text = names, FontSize = 12, Foreground = WorkUi.Paint("#5B6B7A"), TextWrapping = TextWrapping.Wrap });
            row.Children.Add(text);
            var open = new Button { Content = row, Margin = new Thickness(0, 0, 0, 8) };
            open.SetResourceReference(StyleProperty, "Work.CardButton");
            open.Click += async (_, _) => await WorkUi.RunUi(this, () => EditAsync(template));
            _list.Children.Add(open);
        }
    }

    private async Task EditAsync(WorkTaskTemplate? template)
    {
        var employees = await _shell.Load(() => _service.GetEmployeesAsync());
        var goals = _permissions.HasPermission("GoalsTasks.Goals", PermissionLevel.View)
            ? await _shell.Load(() => _service.GetGoalsAsync()) : Array.Empty<GoalProgress>();
        if (new RoutineEditorWindow(_routines, employees, goals, template) { Owner = this }.ShowDialog() == true)
            await LoadAsync();
    }
}
