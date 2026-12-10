using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Core.GoalsTasks;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.GoalsTasks;
using RaccoonWarehouse.Helpers.Localization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RaccoonWarehouse.GoalsTasks;

public partial class TasksWindow : Window
{
    private readonly IGoalsTasksService _service;
    private readonly IPermissionService _permissions;
    private string _view = "GoalsTasks.MyTasks";
    private TaskViewScope _myTaskScope = TaskViewScope.MyAssigned;
    private int? _goalId;
    private bool _loaded;

    private sealed record TaskRow(WorkTask Item)
    {
        public string Status => WorkUi.Status(Item.Status);
        public string Priority => WorkUi.Priority(Item.Priority);
        public string GoalTitle => Item.Goal?.Title ?? UiText.T("بدون هدف", "No goal");
        public string Assignee => Item.AssignedEmployee?.FullName ?? UiText.T("غير مسندة", "Unassigned");
        public bool Overdue => Item.DueDate?.Date < DateTime.Today && Item.Status is not (WorkStatus.Done or WorkStatus.Cancelled);
        public string DueText => Item.DueDate.HasValue
            ? UiText.T("الاستحقاق: {0}", "Due: {0}").Replace("{0}", Item.DueDate.Value.ToShortDateString())
            : UiText.T("بدون موعد", "No due date");
        public Brush DueBrush => Overdue ? Brushes.Firebrick : Brushes.SlateGray;
    }

    private sealed record NoticeRow(TaskNotificationView Item)
    {
        public string Label => $"#{Item.TaskId} — {WorkUi.Message(Item.Message)} ({Item.CreatedDate.ToLocalTime():g})";
    }

    private sealed record TeamMemberRow(string Name, string Summary, double Percent, string ProgressText);

    public TasksWindow(IGoalsTasksService service, IPermissionService permissions, IUserSession session)
    {
        _service = service;
        _permissions = permissions;
        InitializeComponent();
        ApplyText();

        DemoButton.Visibility = permissions.HasPermission("GoalsTasks.Goals", PermissionLevel.Manage)
            && permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.Manage)
            && permissions.HasPermission("Employees.EmployeeProfiles", PermissionLevel.Manage)
            ? Visibility.Visible : Visibility.Collapsed;

        StatusFilter.ItemsSource = new[] { new WorkUi.Option<WorkStatus?>(null, UiText.T("كل الحالات", "All statuses")) }
            .Concat(Enum.GetValues<WorkStatus>().Select(x => new WorkUi.Option<WorkStatus?>(x, WorkUi.Status(x)))).ToList();
        PriorityFilter.ItemsSource = new[] { new WorkUi.Option<WorkPriority?>(null, UiText.T("كل الأولويات", "All priorities")) }
            .Concat(Enum.GetValues<WorkPriority>().Select(x => new WorkUi.Option<WorkPriority?>(x, WorkUi.Priority(x)))).ToList();
        StatusFilter.SelectedIndex = 0;
        PriorityFilter.SelectedIndex = 0;

        session.Changed += (_, _) => Dispatcher.Invoke(Close);
        SizeChanged += (_, _) => ApplyTeamSummaryLayout();
        Loaded += async (_, _) => { _loaded = true; await WorkUi.Run(this, RefreshAsync); };
    }

    private void ApplyText()
    {
        TitleText.Text = UiText.T("لوحة المهام", "Task board");
        SubtitleText.Text = UiText.T("تابع العمل حسب الحالة والأولوية والموعد.", "Track work by status, priority, and due date.");
        DemoButton.Content = UiText.T("بيانات تجريبية", "Demo data");
        AddButton.Content = UiText.T("إضافة مهمة", "Add task");
        MyTasksButton.Content = UiText.T("مهامي", "My tasks");
        TeamTasksButton.Content = UiText.T("متابعة الفريق", "Team follow-up");
        RoleLabel.Text = UiText.T("نوع المتابعة:", "View:");
        AssignedTasksButton.Content = UiText.T("المهام المسندة إليّ", "Assigned to me");
        ReviewTasksButton.Content = UiText.T("المهام التي أراجعها", "Tasks I review");
        RefreshButton.Content = UiText.T("تحديث", "Refresh");
        Search.ToolTip = UiText.T("بحث بعنوان المهمة", "Search by task title");
        SearchButton.Content = UiText.T("بحث", "Search");
        OpenNotificationButton.Content = UiText.T("فتح التنبيه المحدد", "Open selected notification");
        NotificationsExpander.Header = UiText.T("التنبيهات", "Notifications");
        ToDoHeader.Text = UiText.T("للعمل", "To do");
        InProgressHeader.Text = UiText.T("قيد التنفيذ", "In progress");
        ReviewHeader.Text = UiText.T("بانتظار المراجعة", "Pending review");
        DoneHeader.Text = UiText.T("مكتملة", "Done");
        TotalMetricLabel.Text = UiText.T("إجمالي المهام", "Total tasks");
        InProgressMetricLabel.Text = UiText.T("قيد التنفيذ", "In progress");
        ReviewMetricLabel.Text = UiText.T("بانتظار المراجعة", "Pending review");
        DoneMetricLabel.Text = UiText.T("مكتملة", "Completed");
        OverdueMetricLabel.Text = UiText.T("متأخرة", "Overdue");
        TeamSummaryTitle.Text = UiText.T("ملخص متابعة الفريق", "Team follow-up summary");
        MyTasksButton.Visibility = _permissions.HasPermission("GoalsTasks.MyTasks", PermissionLevel.View) ? Visibility.Visible : Visibility.Collapsed;
        TeamTasksButton.Visibility = _permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.View) ? Visibility.Visible : Visibility.Collapsed;
    }

    public void ShowForGoal(int goalId)
    {
        _goalId = goalId;
        _view = _permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.View) ? "GoalsTasks.TeamTasks" : "GoalsTasks.MyTasks";
        if (_loaded) Dispatcher.BeginInvoke(async () => await WorkUi.Run(this, RefreshAsync));
    }

    public void ShowForView(string view)
    {
        _view = view is "GoalsTasks.TeamTasks" or "GoalsTasks.MyTasks" ? view : "GoalsTasks.MyTasks";
        _goalId = null;
        if (_loaded) Dispatcher.BeginInvoke(async () => await WorkUi.Run(this, RefreshAsync));
    }

    private async Task RefreshAsync()
    {
        var status = (StatusFilter.SelectedItem as WorkUi.Option<WorkStatus?>)?.Value;
        var priority = (PriorityFilter.SelectedItem as WorkUi.Option<WorkPriority?>)?.Value;
        var selectedGoal = (GoalFilter.SelectedItem as WorkUi.Option<int?>)?.Value ?? _goalId;
        var selectedEmployee = (EmployeeFilter.SelectedItem as WorkUi.Option<int?>)?.Value;

        IReadOnlyList<WorkTask> tasks;
        if (_view == "GoalsTasks.TeamTasks")
        {
            MyTaskRolesPanel.Visibility = Visibility.Collapsed;
            tasks = await _service.GetTasksAsync(TaskViewScope.Team, Search.Text, status);
        }
        else
        {
            MyTaskRolesPanel.Visibility = Visibility.Visible;
            var assignedTasks = await _service.GetTasksAsync(TaskViewScope.MyAssigned, Search.Text, status);
            var reviewTasks = await _service.GetTasksAsync(TaskViewScope.MyReview, Search.Text, status);
            AssignedTasksButton.Content = UiText.T("المهام المسندة إليّ ({0})", "Assigned to me ({0})").Replace("{0}", assignedTasks.Count.ToString());
            ReviewTasksButton.Content = UiText.T("المهام التي أراجعها ({0})", "Tasks I review ({0})").Replace("{0}", reviewTasks.Count.ToString());
            tasks = _myTaskScope == TaskViewScope.MyReview ? reviewTasks : assignedTasks;
        }

        var goalOptions = new List<WorkUi.Option<int?>> { new(null, UiText.T("كل الأهداف", "All goals")) };
        goalOptions.AddRange(tasks.Where(x => x.GoalId.HasValue).GroupBy(x => x.GoalId).Select(g => new WorkUi.Option<int?>(g.Key, g.First().Goal?.Title ?? $"#{g.Key}")));
        if (selectedGoal.HasValue && goalOptions.All(x => x.Value != selectedGoal)) goalOptions.Add(new(selectedGoal, $"#{selectedGoal}"));
        GoalFilter.ItemsSource = goalOptions;
        GoalFilter.SelectedItem = goalOptions.FirstOrDefault(x => x.Value == selectedGoal) ?? goalOptions[0];

        var employeeOptions = new List<WorkUi.Option<int?>> { new(null, UiText.T("كل الموظفين", "All employees")) };
        employeeOptions.AddRange(tasks.GroupBy(x => x.AssignedEmployeeId).Select(g => new WorkUi.Option<int?>(g.Key, g.First().AssignedEmployee?.FullName ?? $"#{g.Key}")));
        EmployeeFilter.ItemsSource = employeeOptions;
        EmployeeFilter.SelectedItem = employeeOptions.FirstOrDefault(x => x.Value == selectedEmployee) ?? employeeOptions[0];

        selectedGoal = (GoalFilter.SelectedItem as WorkUi.Option<int?>)?.Value;
        selectedEmployee = (EmployeeFilter.SelectedItem as WorkUi.Option<int?>)?.Value;
        if (selectedGoal.HasValue) tasks = tasks.Where(x => x.GoalId == selectedGoal).ToList();
        if (selectedEmployee.HasValue) tasks = tasks.Where(x => x.AssignedEmployeeId == selectedEmployee).ToList();
        if (priority.HasValue) tasks = tasks.Where(x => x.Priority == priority).ToList();

        var rows = tasks.Select(x => new TaskRow(x)).ToList();
        var isTeamView = _view == "GoalsTasks.TeamTasks";
        TeamSummaryExpander.Visibility = isTeamView ? Visibility.Visible : Visibility.Collapsed;
        if (isTeamView)
        {
            var teamRows = tasks.Where(x => x.Status != WorkStatus.Cancelled)
                .GroupBy(x => x.AssignedEmployee?.FullName ?? UiText.T("غير مسند", "Unassigned"))
                .Select(group =>
                {
                    var items = group.ToList();
                    var completed = items.Count(x => x.Status == WorkStatus.Done);
                    var percent = items.Count == 0 ? 0 : completed * 100d / items.Count;
                    var overdue = items.Count(x => x.DueDate?.Date < DateTime.Today && x.Status != WorkStatus.Done);
                    return new TeamMemberRow(
                        group.Key,
                        UiText.T("{0} مهام | متأخرة: {1}", "{0} tasks | Overdue: {1}")
                            .Replace("{0}", items.Count.ToString()).Replace("{1}", overdue.ToString()),
                        percent,
                        UiText.T("{0}% مكتمل", "{0}% complete").Replace("{0}", percent.ToString("0.#")));
                })
                .OrderByDescending(x => x.Percent)
                .ThenBy(x => x.Name)
                .ToList();
            TeamSummaryList.ItemsSource = teamRows;
            TeamSummaryMeta.Text = UiText.T("{0} موظفين · {1} مهمة", "{0} employees · {1} tasks")
                .Replace("{0}", teamRows.Count.ToString()).Replace("{1}", tasks.Count(x => x.Status != WorkStatus.Cancelled).ToString());
            ApplyTeamSummaryLayout();
        }
        SetColumn(ToDoList, ToDoCount, rows.Where(x => x.Item.Status == WorkStatus.ToDo));
        SetColumn(InProgressList, InProgressCount, rows.Where(x => x.Item.Status == WorkStatus.InProgress));
        SetColumn(ReviewList, ReviewCount, rows.Where(x => x.Item.Status == WorkStatus.PendingReview));
        SetColumn(DoneList, DoneCount, rows.Where(x => x.Item.Status is WorkStatus.Done or WorkStatus.Cancelled));

        TotalTasksCount.Text = rows.Count.ToString();
        InProgressTasksCount.Text = rows.Count(x => x.Item.Status == WorkStatus.InProgress).ToString();
        ReviewTasksCount.Text = rows.Count(x => x.Item.Status == WorkStatus.PendingReview).ToString();
        DoneTasksCount.Text = rows.Count(x => x.Item.Status is WorkStatus.Done or WorkStatus.Cancelled).ToString();
        OverdueTasksCount.Text = rows.Count(x => x.Overdue).ToString();

        if (_permissions.HasPermission("GoalsTasks.MyTasks", PermissionLevel.View) || _permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.View))
            Notifications.ItemsSource = (await _service.GetNotificationsAsync()).Select(x => new NoticeRow(x)).ToList();
    }

    private static void SetColumn(ListBox list, TextBlock count, IEnumerable<TaskRow> rows)
    {
        var items = rows.ToList();
        list.ItemsSource = items;
        count.Text = items.Count.ToString();
    }

    private void ApplyTeamSummaryLayout()
    {
        if (_view == "GoalsTasks.TeamTasks" && TeamSummaryExpander.Visibility == Visibility.Visible)
            TeamSummaryExpander.IsExpanded = ActualWidth >= 1250;
    }

    private void TaskList_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        BoardScrollViewer.ScrollToVerticalOffset(BoardScrollViewer.VerticalOffset - e.Delta);
        e.Handled = true;
    }

    private async void View_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string view }) { _view = view; _goalId = null; _myTaskScope = TaskViewScope.MyAssigned; await WorkUi.Run(this, RefreshAsync); }
    }

    private async void MyTaskRole_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: "Review" }) _myTaskScope = TaskViewScope.MyReview;
        else _myTaskScope = TaskViewScope.MyAssigned;
        await WorkUi.Run(this, RefreshAsync);
    }

    private async void Demo_Click(object sender, RoutedEventArgs e) => await WorkUi.Run(this, async () =>
    {
        var added = await _service.AddDemoDataAsync(UiText.IsEnglish);
        await RefreshAsync();
        MessageBox.Show(this, added ? UiText.T("تمت إضافة خمسة أهداف و25 مهمة لهذا الفرع.", "Added five goals and 25 tasks to this branch.") : UiText.T("بيانات العرض موجودة في هذا الفرع.", "This branch already has demo data."), UiText.T("بيانات تجريبية", "Demo data"), MessageBoxButton.OK, MessageBoxImage.Information);
    });

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await WorkUi.Run(this, RefreshAsync);

    private async void Add_Click(object sender, RoutedEventArgs e) => await WorkUi.Run(this, async () =>
    {
        if (!_permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.Manage)) return;
        var employees = await _service.GetEmployeesAsync();
        var goals = _permissions.HasPermission("GoalsTasks.Goals", PermissionLevel.View) ? await _service.GetGoalsAsync() : Array.Empty<GoalProgress>();
        var tasks = await _service.GetTasksAsync(false);
        new TaskEditorWindow(_service, employees, goals, tasks, null, null) { Owner = this }.ShowDialog();
        await RefreshAsync();
    });

    private async void OpenCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: TaskRow row }) await WorkUi.Run(this, () => OpenAsync(row));
    }

    private async void Notification_Click(object sender, RoutedEventArgs e) => await WorkUi.Run(this, async () =>
    {
        if (Notifications.SelectedItem is not NoticeRow notice) return;
        var task = await _service.GetTaskAsync(notice.Item.TaskId);
        new TaskDetailsWindow(_service, _permissions, task, EditTaskAsync) { Owner = this }.ShowDialog();
        await _service.MarkNotificationReadAsync(notice.Item.Id);
        await RefreshAsync();
    });

    private async Task OpenAsync(TaskRow selected)
    {
        var task = await _service.GetTaskAsync(selected.Item.Id);
        new TaskDetailsWindow(_service, _permissions, task, EditTaskAsync) { Owner = this }.ShowDialog();
        await RefreshAsync();
    }

    private async Task EditTaskAsync(WorkTask? task, WorkTask? parent)
    {
        var employees = await _service.GetEmployeesAsync();
        var goals = _permissions.HasPermission("GoalsTasks.Goals", PermissionLevel.View) ? await _service.GetGoalsAsync() : Array.Empty<GoalProgress>();
        var tasks = await _service.GetTasksAsync(false);
        new TaskEditorWindow(_service, employees, goals, tasks, task, parent) { Owner = this }.ShowDialog();
    }
}
