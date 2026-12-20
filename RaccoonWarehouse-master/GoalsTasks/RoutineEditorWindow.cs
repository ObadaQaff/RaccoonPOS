using RaccoonWarehouse.Core.GoalsTasks;
using RaccoonWarehouse.Domain.GoalsTasks;
using RaccoonWarehouse.Helpers.Localization;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.GoalsTasks;

public sealed class RoutineEditorWindow : Window
{
    public RoutineEditorWindow(IWorkRoutineService routines, IReadOnlyList<EmployeeTaskLookup> employees, IReadOnlyList<GoalProgress> goals,
        WorkTaskTemplate? template)
    {
        var shell = new WorkShell(this, template == null ? UiText.T("إضافة مهمة متكررة", "Add recurring task") : UiText.T("تعديل مهمة متكررة", "Edit recurring task"), 860, 820);
        MinWidth = 620;
        if (template != null) shell.SetSubtitle(template.Title);

        // ---- Task ----
        var basics = shell.Card(UiText.T("بيانات المهمة", "Task details"));
        var title = WorkUi.DocField(basics, UiText.T("العنوان", "Title"), WorkUi.Text(template?.Title, 200));
        var description = WorkUi.DocField(basics, UiText.T("الوصف", "Description"), WorkUi.Text(template?.Description, 4000, true));
        var pairs = WorkUi.Columns(basics, 2);
        void Fit() => pairs.Columns = ActualWidth < 640 ? 1 : 2;
        SizeChanged += (_, _) => Fit();
        var priority = WorkUi.DocField(WorkUi.Cell(pairs), UiText.T("الأولوية", "Priority"), WorkUi.Priorities(template?.Priority ?? WorkPriority.Normal));
        var goalOptions = new List<WorkUi.Option<int?>> { new(null, UiText.T("بدون هدف", "No goal")) };
        goalOptions.AddRange(goals.Where(x => !x.Goal.IsArchived).Select(x => new WorkUi.Option<int?>(x.Goal.Id, x.Goal.Title)));
        if (template?.GoalId is int goalId && goalOptions.All(x => x.Value != goalId)) goalOptions.Add(new(goalId, template.Goal?.Title ?? $"#{goalId}"));
        var goal = WorkUi.DocField(WorkUi.Cell(pairs), UiText.T("الهدف", "Goal"), WorkUi.Choices(goalOptions, template?.GoalId));

        // ---- People ----
        var people = shell.Card(UiText.T("الموظفون", "Employees"));
        var selected = template?.Assignees.Select(x => x.EmployeeId).ToArray() ?? Array.Empty<int>();
        var options = employees.Select(x => new WorkUi.Option<int>(x.Id, x.Name)).ToList();
        foreach (var missing in template?.Assignees.Where(a => employees.All(e => e.Id != a.EmployeeId)) ?? Enumerable.Empty<WorkTaskTemplateAssignee>())
            options.Add(new(missing.EmployeeId, missing.Employee?.FullName ?? $"#{missing.EmployeeId}"));
        var assignees = WorkUi.CheckList(options, selected);
        WorkUi.DocField(people, UiText.T("مهمة منفصلة لكل موظف محدد", "One task for each selected employee"), assignees.Box);
        var reviewers = new List<WorkUi.Option<int?>> { new(null, UiText.T("بدون مراجعة", "No review required")) };
        reviewers.AddRange(employees.Select(x => new WorkUi.Option<int?>(x.Id, x.Name)));
        var reviewer = WorkUi.DocField(people, UiText.T("المراجع", "Reviewer"), WorkUi.Choices(reviewers, template?.ReviewerEmployeeId));

        // ---- Schedule ----
        var schedule = shell.Card(UiText.T("التكرار", "Schedule"));
        var recurrence = WorkUi.DocField(schedule, UiText.T("يتكرر", "Repeats"), WorkUi.Choices(new[]
        {
            new WorkUi.Option<WorkRecurrence>(WorkRecurrence.Daily, UiText.T("يومياً", "Daily")),
            new WorkUi.Option<WorkRecurrence>(WorkRecurrence.Weekly, UiText.T("أسبوعياً", "Weekly")),
            new WorkUi.Option<WorkRecurrence>(WorkRecurrence.Monthly, UiText.T("شهرياً", "Monthly"))
        }, template?.Recurrence ?? WorkRecurrence.Daily));
        var daysPanel = new WrapPanel();
        var dayBoxes = WorkUi.WeekOrder.Select(day =>
        {
            var box = new CheckBox { Content = WorkUi.DayName(day), Tag = day, Margin = new Thickness(0, 4, 18, 4),
                IsChecked = template != null && (template.WeekDays & (1 << (int)day)) != 0 };
            daysPanel.Children.Add(box);
            return box;
        }).ToList();
        var daysLabel = UiText.T("الأيام (لليومي: اتركها فارغة لكل الأيام)", "Days (daily: leave empty for every day)");
        WorkUi.DocField(schedule, daysLabel, daysPanel);
        var dayOfMonth = WorkUi.DocField(schedule, UiText.T("يوم الشهر (1-31؛ في الأشهر الأقصر آخر يوم)", "Day of month (1-31; last day in shorter months)"),
            WorkUi.Text(template?.DayOfMonth?.ToString() ?? "1", 2));
        var times = WorkUi.Columns(schedule, 3);
        var dueAfter = WorkUi.DocField(WorkUi.Cell(times), UiText.T("تستحق بعد (أيام)", "Due after (days)"), WorkUi.Text((template?.DueAfterDays ?? 0).ToString(), 3));
        var start = WorkUi.DocField(WorkUi.Cell(times), UiText.T("تبدأ من", "Starts on"), new DatePicker { SelectedDate = template?.StartDate ?? DateTime.Today });
        var end = WorkUi.DocField(WorkUi.Cell(times), UiText.T("تنتهي في (اختياري)", "Ends on (optional)"), new DatePicker { SelectedDate = template?.EndDate });
        var active = WorkUi.DocField(schedule, UiText.T("الحالة", "Status"), new CheckBox { Content = UiText.T("مفعّلة", "Active"), IsChecked = template?.IsActive ?? true });
        void UpdateSchedule()
        {
            var mode = recurrence.SelectedValue as WorkRecurrence? ?? WorkRecurrence.Daily;
            var monthly = mode == WorkRecurrence.Monthly;
            SetField(daysPanel, !monthly);
            SetField(dayOfMonth, monthly);
        }
        void SetField(FrameworkElement control, bool visible)
        {
            control.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            var index = schedule.Children.IndexOf(control);
            if (index > 0) ((FrameworkElement)schedule.Children[index - 1]).Visibility = control.Visibility;
        }
        recurrence.SelectionChanged += (_, _) => UpdateSchedule();
        UpdateSchedule();

        // ---- Checklist ----
        var checks = shell.Card(UiText.T("قائمة الفحص", "Checklist"));
        var items = WorkUi.DocField(checks, UiText.T("بند في كل سطر (اختياري). تُنسخ لكل مهمة تُنشأ.", "One item per line (optional). Copied into every created task."),
            WorkUi.Text(string.Join(Environment.NewLine, template?.Items.OrderBy(x => x.SortOrder).Select(x => x.Text) ?? Enumerable.Empty<string>()), 15000, true));

        // ---- Actions ----
        shell.Action(UiText.T("حفظ", "Save"), "Work.ActionButton", async () =>
        {
            static int ReadInt(TextBox box, int min, int max) =>
                int.TryParse(box.Text.Trim(), out var value) && value >= min && value <= max ? value : throw new WorkValidationException("InvalidTemplate");
            var mode = (WorkRecurrence)recurrence.SelectedValue;
            var weekDays = dayBoxes.Where(x => x.IsChecked == true).Aggregate(0, (mask, box) => mask | (1 << (int)(DayOfWeek)box.Tag));
            var draft = new WorkTemplateDraft(template?.Id ?? 0, title.Text, description.Text, goal.SelectedValue as int?, assignees.Read(),
                reviewer.SelectedValue as int?, (WorkPriority)priority.SelectedValue, mode, mode == WorkRecurrence.Monthly ? 0 : weekDays,
                mode == WorkRecurrence.Monthly ? ReadInt(dayOfMonth, 1, 31) : null, ReadInt(dueAfter, 0, 365),
                start.SelectedDate ?? DateTime.Today, end.SelectedDate, active.IsChecked == true,
                items.Text.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList());
            await shell.Load(() => routines.SaveTemplateAsync(draft));
            DialogResult = true;
        });
        shell.Action(UiText.T("إلغاء", "Cancel"), "Work.ActionGhostButton", () => { Close(); return Task.CompletedTask; });
        Loaded += (_, _) => { Fit(); title.Focus(); };
    }
}
