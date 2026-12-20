using RaccoonWarehouse.Core.GoalsTasks;
using RaccoonWarehouse.Domain.GoalsTasks;
using RaccoonWarehouse.Helpers.Localization;
using System.Globalization;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Application.Service.Users;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.GoalsTasks;

public sealed class GoalEditorWindow : Window
{
    private readonly IGoalsTasksService service;
    private readonly IPermissionService permissions;
    private readonly IUserSession session;
    private readonly IReadOnlyList<EmployeeTaskLookup> employees;
    private readonly bool canEdit;
    private readonly WorkShell shell;

    public GoalEditorWindow(IGoalsTasksService service, IPermissionService permissions, IUserSession session,
        IReadOnlyList<EmployeeTaskLookup> employees, WorkGoal? goal, bool canEdit)
    {
        this.service = service;
        this.permissions = permissions;
        this.session = session;
        this.employees = employees;
        this.canEdit = canEdit;
        shell = new WorkShell(this, UiText.T("تفاصيل الهدف", "Goal details"), 900, 780);
        MinWidth = 620;
        if (goal == null) Edit(null);
        else Loaded += async (_, _) => await WorkUi.RunUi(this, () => OverviewAsync(goal.Id));
    }

    private void Reset(string title, string? subtitle)
    {
        shell.Body.Children.Clear();
        shell.Actions.Children.Clear();
        shell.Scroll.ScrollToTop();
        shell.Title.Text = title;
        shell.SetSubtitle(subtitle);
    }

    private void AddClose() =>
        shell.Action(UiText.T("إغلاق", "Close"), "Work.ActionGhostButton", () => { Close(); return Task.CompletedTask; });

    private static TextBlock Label(string text, double size, string color = "#1F2D3A", bool bold = false) => new()
    {
        Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        Foreground = WorkUi.Paint(color), Margin = new Thickness(0, 3, 0, 3)
    };

    // ---------------- Read view ----------------
    private async Task OverviewAsync(int id)
    {
        var goals = await shell.Load(() => service.GetGoalsAsync());
        var progress = goals.SingleOrDefault(x => x.Goal.Id == id) ?? throw new WorkValidationException("NotFound");
        var goal = progress.Goal;
        var team = permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.View);
        var visible = team || permissions.HasPermission("GoalsTasks.MyTasks", PermissionLevel.View);
        var tasks = visible ? (await shell.Load(() => service.GetTasksAsync(!team))).Where(t => t.GoalId == id).ToList() : new List<WorkTask>();

        var goalOverdue = !goal.IsArchived && progress.Percent < 100 && goal.DueDate?.Date < DateTime.Today;
        var period = goal.StartDate.HasValue && goal.DueDate.HasValue ? $"{WorkUi.Date(goal.StartDate)} — {WorkUi.Date(goal.DueDate)}"
            : goal.DueDate.HasValue ? WorkUi.Date(goal.DueDate) : null;
        Reset(goal.Title, string.Join("   ·   ", new[] { goal.OwnerEmployee?.FullName, period }
            .Where(x => !string.IsNullOrWhiteSpace(x))));

        var header = shell.Card();
        var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        chips.Children.Add(WorkUi.Chip(WorkUi.Priority(goal.Priority), WorkUi.PriorityColors(goal.Priority)));
        if (goalOverdue) chips.Children.Add(WorkUi.Chip(UiText.T("متأخر", "Overdue"), ("#C62828", "#FDE8E8")));
        if (WorkUi.Health(goal, progress.Percent) is { } health) chips.Children.Add(WorkUi.Chip(health.Label, health.Colors));
        chips.Children.Add(WorkUi.Chip(WorkUi.Measurement(goal.Measurement), ("#5B6B7A", "#EEF2F6")));
        if (goal.IsArchived) chips.Children.Add(WorkUi.Chip(UiText.T("مؤرشف", "Archived"), ("#6B7680", "#ECEFF1")));
        header.Children.Add(chips);
        if (!string.IsNullOrWhiteSpace(goal.Description)) header.Children.Add(Label(goal.Description, 15));
        var owners = goal.Owners.Select(x => x.Employee?.FullName).Prepend(goal.OwnerEmployee?.FullName)
            .Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToList();
        if (owners.Count > 0)
            header.Children.Add(Label(UiText.T("مالكو الهدف", "Goal owners") + "  ·  " + string.Join(UiText.T("، ", ", "), owners), 13, "#5B6B7A"));
        var metric = goal.Measurement == GoalMeasurement.SalesTarget
            ? UiText.T("المبيعات", "Sales") + $"  {goal.CurrentValue ?? 0:N2} / {goal.TargetValue:N2}  ·  "
              + (goal.MetricUserId.HasValue ? UiText.T("مبيعات المالك", "Owner's own sales") : UiText.T("مبيعات فرع المالك", "Owner's branch sales"))
            : goal.Measurement == GoalMeasurement.NumericTarget
            ? $"{goal.CurrentValue:0.##} / {goal.TargetValue:0.##}"
            : UiText.T($"{progress.CompletedTasks} من {progress.TotalTasks} مهام محتسبة مكتملة",
                $"{progress.CompletedTasks} of {progress.TotalTasks} counted tasks complete");
        var numbers = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var percent = Label($"{progress.Percent:0.#}%", 24, "#2478D4", true);
        percent.FontWeight = FontWeights.Bold;
        DockPanel.SetDock(percent, Dock.Left);
        numbers.Children.Add(percent);
        var metricText = Label(metric, 14, "#5B6B7A");
        metricText.VerticalAlignment = VerticalAlignment.Center;
        metricText.Margin = new Thickness(14, 0, 0, 0);
        numbers.Children.Add(metricText);
        header.Children.Add(numbers);
        var bar = new ProgressBar { Value = (double)progress.Percent };
        bar.SetResourceReference(StyleProperty, "Work.Progress");
        header.Children.Add(bar);
        if (!string.IsNullOrWhiteSpace(goal.SuccessCriteria))
        {
            header.Children.Add(Label(UiText.T("معايير النجاح", "Success criteria"), 13, "#5B6B7A", true));
            header.Children.Add(Label(goal.SuccessCriteria, 14));
        }

        if (canEdit) shell.Action(UiText.T("تعديل الهدف", "Edit goal"), "Work.ActionButton", () => { Edit(goal); return Task.CompletedTask; });
        AddClose();
        if (!visible) return;

        var list = shell.Card(UiText.T("المهام", "Tasks") + $"  ({tasks.Count})");
        if (tasks.Count == 0) list.Children.Add(Label(UiText.T("لا توجد مهام متاحة لهذا الهدف.", "No tasks available for this goal."), 14, "#8A9AA5"));
        var ids = tasks.Select(t => t.Id).ToHashSet();
        var children = tasks.ToLookup(t => t.ParentTaskId);
        foreach (var root in tasks.Where(t => t.ParentTaskId == null || !ids.Contains(t.ParentTaskId.Value)))
        {
            AddTask(root, false);
            foreach (var child in children[root.Id]) AddTask(child, true);
        }

        void AddTask(WorkTask task, bool child)
        {
            var row = new DockPanel();
            var chip = WorkUi.Chip(WorkUi.Status(task.Status), WorkUi.StatusColors(task.Status));
            chip.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(chip, Dock.Right);
            row.Children.Add(chip);
            var details = new StackPanel();
            details.Children.Add(Label(task.Title, 15, bold: true));
            var overdue = task.DueDate?.Date < DateTime.Today && task.Status is not (WorkStatus.Done or WorkStatus.Cancelled);
            var meta = string.Join("   ·   ", new[] { task.AssignedEmployee?.FullName, task.DueDate.HasValue ? WorkUi.Date(task.DueDate) : null,
                overdue ? UiText.T("متأخرة", "Overdue") : null }.Where(x => !string.IsNullOrWhiteSpace(x)));
            details.Children.Add(Label(meta, 12, overdue ? "#C62828" : "#5B6B7A"));
            row.Children.Add(details);
            var open = new Button { Content = row, Margin = new Thickness(child ? 24 : 0, 0, 0, 6) };
            open.SetResourceReference(StyleProperty, "Work.CardButton");
            open.Click += async (_, _) => await WorkUi.RunUi(this, async () =>
            {
                var loaded = await shell.Load(() => service.GetTaskAsync(task.Id));
                new TaskDetailsWindow(service, permissions, session, loaded, EditTaskAsync) { Owner = this }.ShowDialog();
                await OverviewAsync(id);
            });
            list.Children.Add(open);
        }
    }

    private async Task EditTaskAsync(WorkTask? task, WorkTask? parent)
    {
        var editor = new TaskEditorWindow(service, await service.GetEmployeesAsync(), await service.GetGoalsAsync(),
            await service.GetTasksAsync(false), task, parent) { Owner = OwnedWindows.OfType<TaskDetailsWindow>().FirstOrDefault() ?? (Window)this };
        editor.ShowDialog();
    }

    // ---------------- Edit view ----------------
    private void Edit(WorkGoal? goal)
    {
        Reset(goal == null ? UiText.T("إضافة هدف", "Add goal") : UiText.T("تعديل الهدف", "Edit goal"), goal?.Title);

        var basics = shell.Card(UiText.T("بيانات الهدف", "Goal details"));
        var title = WorkUi.DocField(basics, UiText.T("العنوان", "Title"), WorkUi.Text(goal?.Title, 200));
        var description = WorkUi.DocField(basics, UiText.T("الوصف", "Description"), WorkUi.Text(goal?.Description, 4000, true));
        var criteria = WorkUi.DocField(basics, UiText.T("معايير النجاح", "Success criteria"), WorkUi.Text(goal?.SuccessCriteria, 2000, true));

        var people = shell.Card(UiText.T("المالكون والموعد", "Owners and schedule"));
        var selectedOwnerIds = goal is null
            ? Array.Empty<int>()
            : goal.Owners.Select(x => x.EmployeeId).Append(goal.OwnerEmployeeId).Distinct().ToArray();
        var ownerOptions = employees.Select(x => new WorkUi.Option<int>(x.Id, x.Name)).ToList();
        if (goal is not null)
        {
            foreach (var id in selectedOwnerIds.Where(id => employees.All(x => x.Id != id)))
            {
                var name = id == goal.OwnerEmployeeId ? goal.OwnerEmployee?.FullName
                    : goal.Owners.FirstOrDefault(x => x.EmployeeId == id)?.Employee?.FullName;
                ownerOptions.Add(new WorkUi.Option<int>(id, name ?? $"#{id}"));
            }
        }
        var owners = WorkUi.CheckList(ownerOptions, selectedOwnerIds);
        WorkUi.DocField(people, UiText.T("مالكو الهدف", "Goal owners"), owners.Box);
        var pairs = WorkUi.Columns(people, 2);
        void Fit() => pairs.Columns = ActualWidth < 640 ? 1 : 2;
        pairs.SizeChanged += (_, _) => Fit();
        Fit();
        var start = WorkUi.DocField(WorkUi.Cell(pairs), UiText.T("تاريخ البداية", "Start date"), new DatePicker { SelectedDate = goal?.StartDate ?? (goal == null ? DateTime.Today : (DateTime?)null) });
        var due = WorkUi.DocField(WorkUi.Cell(pairs), UiText.T("تاريخ الاستحقاق", "Due date"), new DatePicker { SelectedDate = goal?.DueDate });
        var priority = WorkUi.DocField(WorkUi.Cell(pairs), UiText.T("الأولوية", "Priority"), WorkUi.Priorities(goal?.Priority ?? WorkPriority.Normal));

        var measure = shell.Card(UiText.T("القياس", "Measurement"));
        var measurement = WorkUi.DocField(measure, UiText.T("طريقة قياس الهدف", "Goal measurement"), WorkUi.Choices(new[]
        {
            new WorkUi.Option<GoalMeasurement>(GoalMeasurement.TaskCompletion, WorkUi.Measurement(GoalMeasurement.TaskCompletion)),
            new WorkUi.Option<GoalMeasurement>(GoalMeasurement.NumericTarget, WorkUi.Measurement(GoalMeasurement.NumericTarget)),
            new WorkUi.Option<GoalMeasurement>(GoalMeasurement.SalesTarget, WorkUi.Measurement(GoalMeasurement.SalesTarget))
        }, goal?.Measurement ?? GoalMeasurement.TaskCompletion));
        var salesScope = WorkUi.DocField(measure, UiText.T("ما الذي يُحتسب", "What is counted"), WorkUi.Choices(new[]
        {
            new WorkUi.Option<GoalSalesScope>(GoalSalesScope.Branch, UiText.T("مبيعات فرع مالك الهدف", "Sales of the goal owner's branch")),
            new WorkUi.Option<GoalSalesScope>(GoalSalesScope.Employee, UiText.T("مبيعات مالك الهدف نفسه (ككاشير)", "The goal owner's own sales (as cashier)"))
        }, goal?.MetricUserId.HasValue == true ? GoalSalesScope.Employee : GoalSalesScope.Branch));
        var salesHint = new TextBlock
        {
            Text = UiText.T("تُحسب تلقائياً من فواتير البيع ناقص المرتجعات بين تاريخ البداية والاستحقاق.", "Counted automatically from sales minus returns between the start and due dates."),
            FontSize = 12, Foreground = WorkUi.Paint("#5B6B7A"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0)
        };
        measure.Children.Add(salesHint);
        var numbers = WorkUi.Columns(measure, 2);
        var target = WorkUi.DocField(WorkUi.Cell(numbers), UiText.T("القيمة المستهدفة", "Target value"), WorkUi.Text(goal?.TargetValue?.ToString(CultureInfo.CurrentCulture), 24));
        var currentCell = WorkUi.Cell(numbers);
        var current = WorkUi.DocField(currentCell, UiText.T("القيمة الحالية", "Current value"), WorkUi.Text(goal?.CurrentValue?.ToString(CultureInfo.CurrentCulture), 24));
        var archived = WorkUi.DocField(measure, UiText.T("الأرشفة", "Archive"), new CheckBox { Content = UiText.T("مؤرشف", "Archived"), IsChecked = goal?.IsArchived ?? false });
        void UpdateMetric()
        {
            var mode = measurement.SelectedValue as GoalMeasurement?;
            numbers.Visibility = mode is GoalMeasurement.NumericTarget or GoalMeasurement.SalesTarget ? Visibility.Visible : Visibility.Collapsed;
            currentCell.Visibility = mode == GoalMeasurement.NumericTarget ? Visibility.Visible : Visibility.Collapsed;
            var sales = mode == GoalMeasurement.SalesTarget ? Visibility.Visible : Visibility.Collapsed;
            salesScope.Visibility = salesHint.Visibility = sales;
            ((FrameworkElement)measure.Children[measure.Children.IndexOf(salesScope) - 1]).Visibility = sales;
        }
        measurement.SelectionChanged += (_, _) => UpdateMetric(); UpdateMetric();

        if (canEdit) shell.Action(UiText.T("حفظ", "Save"), "Work.ActionButton", async () =>
        {
            decimal? ReadNumber(TextBox box)
            {
                if (string.IsNullOrWhiteSpace(box.Text)) return null;
                if (!decimal.TryParse(box.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var value)) throw new WorkValidationException("InvalidGoal");
                return value;
            }
            var mode = (GoalMeasurement)measurement.SelectedValue;
            var draft = new GoalDraft(goal?.Id ?? 0, goal?.Version ?? Guid.Empty, title.Text, description.Text, criteria.Text,
                owners.Read(), due.SelectedDate, (WorkPriority)priority.SelectedValue, mode,
                mode is GoalMeasurement.NumericTarget or GoalMeasurement.SalesTarget ? ReadNumber(target) : null,
                mode == GoalMeasurement.NumericTarget ? ReadNumber(current) : null, archived.IsChecked == true,
                start.SelectedDate, (GoalSalesScope)salesScope.SelectedValue);
            await shell.Load(() => service.SaveGoalAsync(draft));
            DialogResult = true;
        });
        // Cancel: back to the read view of an existing goal, or close a new one.
        shell.Action(UiText.T("إلغاء", "Cancel"), "Work.ActionGhostButton", async () =>
        {
            if (goal == null) Close();
            else await OverviewAsync(goal.Id);
        });
        title.Focus();
    }
}
