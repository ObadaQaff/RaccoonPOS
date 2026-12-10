using RaccoonWarehouse.Core.GoalsTasks;
using RaccoonWarehouse.Domain.GoalsTasks;
using RaccoonWarehouse.Helpers.Localization;
using System.Globalization;
using System.Windows.Media;
using System.Windows.Controls.Primitives;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Core.Permissions;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.GoalsTasks;

public sealed class GoalEditorWindow : Window
{
    private readonly IGoalsTasksService service;
    private readonly IPermissionService permissions;
    private readonly IReadOnlyList<EmployeeTaskLookup> employees;
    private readonly bool canEdit;
    private readonly StackPanel body = new() { Margin = new Thickness(22, 16, 22, 20) };
    private readonly WrapPanel actions = new() { Margin = new Thickness(18, 0, 18, 10) };
    private readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

    public GoalEditorWindow(IGoalsTasksService service, IPermissionService permissions,
        IReadOnlyList<EmployeeTaskLookup> employees, WorkGoal? goal, bool canEdit)
    {
        this.service = service;
        this.permissions = permissions;
        this.employees = employees;
        this.canEdit = canEdit;
        WorkUi.Prepare(this, UiText.T("تفاصيل الهدف", "Goal details"), Math.Min(820, SystemParameters.WorkArea.Width));
        Height = Math.Min(720, SystemParameters.WorkArea.Height);
        var frame = new DockPanel();
        var footer = new Border { Child = actions, BorderThickness = new Thickness(0, 1, 0, 0) };
        footer.SetResourceReference(Border.BorderBrushProperty, "AppBorderBrush");
        footer.SetResourceReference(Border.BackgroundProperty, "AppSurfaceBrush");
        DockPanel.SetDock(footer, Dock.Bottom);
        frame.Children.Add(footer);
        scroll.Content = body;
        WorkUi.ForwardMouseWheel(body, scroll);
        frame.Children.Add(scroll);
        Content = frame;
        if (goal == null) Edit(null);
        else Loaded += async (_, _) => await WorkUi.Run(this, () => OverviewAsync(goal.Id));
    }

    private void Reset()
    {
        body.Children.Clear();
        actions.Children.Clear();
        scroll.ScrollToTop();
        var close = WorkUi.Button(actions, UiText.T("إغلاق", "Close"), () => { Close(); return Task.CompletedTask; }, this);
        close.SetResourceReference(StyleProperty, "AppSecondaryButtonStyle");
    }

    private static TextBlock Label(string text, double size, string brush = "AppTextBrush", bool bold = false)
    {
        var block = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(0, 3, 0, 3) };
        block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return block;
    }

    private StackPanel Surface()
    {
        var panel = new StackPanel();
        var border = new Border { CornerRadius = new CornerRadius(18), Padding = new Thickness(20, 16, 20, 18),
            Margin = new Thickness(0, 0, 0, 12), Child = panel, BorderThickness = new Thickness(1) };
        border.SetResourceReference(Border.BackgroundProperty, "AppSurfaceBrush");
        border.SetResourceReference(Border.BorderBrushProperty, "AppBorderBrush");
        body.Children.Add(border);
        return panel;
    }

    private async Task OverviewAsync(int id)
    {
        var goals = await service.GetGoalsAsync();
        var progress = goals.SingleOrDefault(x => x.Goal.Id == id) ?? throw new WorkValidationException("NotFound");
        var goal = progress.Goal;
        var team = permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.View);
        var visible = team || permissions.HasPermission("GoalsTasks.MyTasks", PermissionLevel.View);
        var tasks = visible ? (await service.GetTasksAsync(!team)).Where(t => t.GoalId == id).ToList() : new List<WorkTask>();
        Reset();
        var header = Surface();
        header.Children.Add(Label(goal.Title, 27, bold: true));
        header.Children.Add(Label(string.Join("   ·   ", new[] { goal.OwnerEmployee?.FullName, WorkUi.Priority(goal.Priority),
            goal.DueDate?.ToString("d"), goal.IsArchived ? UiText.T("مؤرشف", "Archived") : null }
            .Where(x => !string.IsNullOrWhiteSpace(x))), 14, "AppMutedTextBrush"));
        if (!string.IsNullOrWhiteSpace(goal.Description)) header.Children.Add(Label(goal.Description, 15));
        var metric = goal.Measurement == GoalMeasurement.NumericTarget
            ? $"{goal.CurrentValue:0.##} / {goal.TargetValue:0.##}"
            : UiText.T($"{progress.CompletedTasks} من {progress.TotalTasks} مهام محتسبة مكتملة",
                $"{progress.CompletedTasks} of {progress.TotalTasks} counted tasks complete");
        header.Children.Add(Label($"{progress.Percent:0.#}%   ·   {metric}", 17, "AppPrimaryDarkBrush", true));
        var bar = new ProgressBar { Value = (double)progress.Percent, Height = 8, Margin = new Thickness(0, 4, 0, 6) };
        bar.SetResourceReference(ProgressBar.ForegroundProperty, "AppPrimaryBrush");
        header.Children.Add(bar);
        if (!string.IsNullOrWhiteSpace(goal.SuccessCriteria))
            header.Children.Add(Label(UiText.T("معايير النجاح", "Success criteria") + "  ·  " + goal.SuccessCriteria, 14));
        if (canEdit) WorkUi.Button(actions, UiText.T("تعديل الهدف", "Edit goal"), () => { Edit(goal); return Task.CompletedTask; }, this);
        if (!visible) return;
        var list = Surface();
        list.Children.Add(Label(UiText.T("المهام", "Tasks") + $"  ({tasks.Count})", 19, bold: true));
        if (tasks.Count == 0) list.Children.Add(Label(UiText.T("لا توجد مهام متاحة لهذا الهدف.", "No tasks available for this goal."), 14, "AppMutedTextBrush"));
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
            var color = task.Status switch
            {
                WorkStatus.Done => "#18734B", WorkStatus.PendingReview => "#805200",
                WorkStatus.Blocked => "#A32E39", WorkStatus.InProgress => "#096985", _ => "#536679"
            };
            var status = Label(WorkUi.Status(task.Status), 13, bold: true);
            status.Foreground = new BrushConverter().ConvertFromString(color) as Brush;
            var pill = new Border { Child = status, CornerRadius = new CornerRadius(12), Padding = new Thickness(9, 0, 9, 0),
                Margin = new Thickness(6), VerticalAlignment = VerticalAlignment.Center };
            pill.SetResourceReference(Border.BackgroundProperty, "AppPanelSoftBrush");
            DockPanel.SetDock(pill, Dock.Right);
            row.Children.Add(pill);
            var details = new StackPanel { Margin = new Thickness(child ? 20 : 0, 0, 0, 0) };
            details.Children.Add(Label(task.Title, 16, bold: true));
            var overdue = task.DueDate?.Date < DateTime.Today && task.Status is not (WorkStatus.Done or WorkStatus.Cancelled);
            var meta = string.Join("   ·   ", new[] { task.AssignedEmployee?.FullName, task.DueDate?.ToString("d"),
                overdue ? UiText.T("متأخرة", "Overdue") : null }.Where(x => !string.IsNullOrWhiteSpace(x)));
            details.Children.Add(Label(meta, 13, "AppMutedTextBrush"));
            row.Children.Add(details);
            var open = new Button { Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(8, 5, 8, 5), Background = Brushes.Transparent,
                BorderThickness = new Thickness(0, 0, 0, 1) };
            open.SetResourceReference(Control.BorderBrushProperty, "AppBorderBrush");
            open.Click += async (_, _) => await WorkUi.Run(this, async () =>
            {
                var detail = new TaskDetailsWindow(service, permissions, await service.GetTaskAsync(task.Id), EditTaskAsync) { Owner = this };
                detail.ShowDialog();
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

    private void Edit(WorkGoal? goal)
    {
        Reset();
        var panel = Surface();
        panel.Children.Add(Label(goal?.Title ?? UiText.T("إضافة هدف", "Add goal"), 24, bold: true));
        var title = WorkUi.Field(panel, UiText.T("العنوان", "Title"), WorkUi.Text(goal?.Title, 200));
        var description = WorkUi.Field(panel, UiText.T("الوصف", "Description"), WorkUi.Text(goal?.Description, 4000, true));
        var criteria = WorkUi.Field(panel, UiText.T("معايير النجاح", "Success criteria"), WorkUi.Text(goal?.SuccessCriteria, 2000, true));
        var pairs = new UniformGrid { Columns = 2 };
        panel.Children.Add(pairs);
        void Fit() => pairs.Columns = ActualWidth < 585 ? 1 : 2;
        pairs.SizeChanged += (_, _) => Fit();
        StackPanel Cell()
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
            pairs.Children.Add(cell);
            return cell;
        }
        var owner = WorkUi.Field(Cell(), UiText.T("مالك الهدف", "Goal owner"), WorkUi.Choices(employees.Select(x => new WorkUi.Option<int>(x.Id, x.Name)), goal?.OwnerEmployeeId ?? 0));
        var due = WorkUi.Field(Cell(), UiText.T("تاريخ الاستحقاق", "Due date"), new DatePicker { SelectedDate = goal?.DueDate });
        var priority = WorkUi.Field(Cell(), UiText.T("الأولوية", "Priority"), WorkUi.Priorities(goal?.Priority ?? WorkPriority.Normal));
        var measurement = WorkUi.Field(Cell(), UiText.T("طريقة قياس الهدف", "Goal measurement"), WorkUi.Choices(new[]
        {
            new WorkUi.Option<GoalMeasurement>(GoalMeasurement.TaskCompletion, UiText.T("اكتمال المهام", "Task completion")),
            new WorkUi.Option<GoalMeasurement>(GoalMeasurement.NumericTarget, UiText.T("قيمة مستهدفة", "Numeric target"))
        }, goal?.Measurement ?? GoalMeasurement.TaskCompletion));
        var numbers = new UniformGrid { Columns = 2 };
        panel.Children.Add(numbers);
        var targetCell = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        var currentCell = new StackPanel();
        numbers.Children.Add(targetCell);
        numbers.Children.Add(currentCell);
        var target = WorkUi.Field(targetCell, UiText.T("القيمة المستهدفة", "Target value"), WorkUi.Text(goal?.TargetValue?.ToString(CultureInfo.CurrentCulture), 24));
        var current = WorkUi.Field(currentCell, UiText.T("القيمة الحالية", "Current value"), WorkUi.Text(goal?.CurrentValue?.ToString(CultureInfo.CurrentCulture), 24));
        var archived = WorkUi.Field(panel, UiText.T("الأرشفة", "Archive"), new CheckBox { Content = UiText.T("مؤرشف", "Archived"), IsChecked = goal?.IsArchived ?? false });
        void UpdateMetric() => numbers.Visibility = measurement.SelectedValue is GoalMeasurement.NumericTarget ? Visibility.Visible : Visibility.Collapsed;
        measurement.SelectionChanged += (_, _) => UpdateMetric(); UpdateMetric();
        description.MinHeight = criteria.MinHeight = 66;
        foreach (var control in new[] { title, description, criteria, target, current })
            control.SetResourceReference(StyleProperty, "AppTextBoxStyle");
        if (canEdit) WorkUi.Button(actions, UiText.T("حفظ", "Save"), async () =>
        {
            decimal? ReadNumber(TextBox box)
            {
                if (string.IsNullOrWhiteSpace(box.Text)) return null;
                if (!decimal.TryParse(box.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var value)) throw new WorkValidationException("InvalidGoal");
                return value;
            }
            var mode = (GoalMeasurement)measurement.SelectedValue;
            await service.SaveGoalAsync(new(goal?.Id ?? 0, goal?.Version ?? Guid.Empty, title.Text, description.Text, criteria.Text,
                owner.SelectedValue is int id ? id : 0, due.SelectedDate, (WorkPriority)priority.SelectedValue, mode,
                mode == GoalMeasurement.NumericTarget ? ReadNumber(target) : null,
                mode == GoalMeasurement.NumericTarget ? ReadNumber(current) : null, archived.IsChecked == true));
            DialogResult = true;
        }, this);
    }
}
