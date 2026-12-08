using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Core.GoalsTasks;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.GoalsTasks;
using RaccoonWarehouse.Helpers.Localization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RaccoonWarehouse.GoalsTasks;

public partial class GoalsTasksWindow : Window
{
    private readonly IGoalsTasksService _service;
    private readonly IPermissionService _permissions;
    private string _view = "GoalsTasks.MyTasks";
    private bool _loaded;
    private int? _selectedGoalId;
    private sealed record TaskRow(WorkTask Item)
    {
        public string Status => WorkUi.Status(Item.Status);
        public string Priority => WorkUi.Priority(Item.Priority);
        public bool Overdue => Item.DueDate?.Date < DateTime.Today && Item.Status is not (WorkStatus.Done or WorkStatus.Cancelled);
    }
    private sealed record GoalRow(GoalProgress Item)
    {
        public string Progress => $"{Item.Percent:0.#}%";
        public string Completed => $"{Item.CompletedTasks} / {Item.TotalTasks}";
    }
    private sealed record NoticeRow(TaskNotificationView Item)
    {
        public string Label => $"#{Item.TaskId} — {WorkUi.Message(Item.Message)} ({Item.CreatedDate.ToLocalTime():g})";
    }
    public GoalsTasksWindow(IGoalsTasksService service, IPermissionService permissions, IUserSession session)
    {
        _service = service; _permissions = permissions; InitializeComponent();
        var filters = new List<WorkUi.Option<WorkStatus?>> { new(null, UiText.T("كل الحالات", "All statuses")) };
        filters.AddRange(Enum.GetValues<WorkStatus>().Select(x => new WorkUi.Option<WorkStatus?>(x, WorkUi.Status(x))));
        StatusFilter.ItemsSource = filters; StatusFilter.SelectedIndex = 0;
        MyButton.Visibility = Allowed("GoalsTasks.MyTasks") ? Visibility.Visible : Visibility.Collapsed;
        TeamButton.Visibility = Allowed("GoalsTasks.TeamTasks") ? Visibility.Visible : Visibility.Collapsed;
        GoalsButton.Visibility = Allowed("GoalsTasks.Goals") ? Visibility.Visible : Visibility.Collapsed;
        EventHandler changed = (_, _) => Dispatcher.Invoke(Close);
        session.Changed += changed; Closed += (_, _) => session.Changed -= changed;
        Loaded += async (_, _) => { _loaded = true; await WorkUi.Run(this, RefreshAsync); };
    }
    private bool Allowed(string area, PermissionLevel level = PermissionLevel.View) => _permissions.HasPermission(area, level);
    public void SelectView(string view)
    {
        _view = view;
        if (_loaded) Dispatcher.BeginInvoke(async () => await WorkUi.Run(this, RefreshAsync));
    }
    private async Task RefreshAsync()
    {
        var goalsView = _view == "GoalsTasks.Goals";
        TasksGrid.Visibility = goalsView ? Visibility.Collapsed : Visibility.Visible;
        GoalsGrid.Visibility = goalsView ? Visibility.Visible : Visibility.Collapsed;
        Search.Visibility = StatusFilter.Visibility = GoalFilter.Visibility = EmployeeFilter.Visibility = goalsView ? Visibility.Collapsed : Visibility.Visible;
        GoalTasksButton.Visibility = goalsView && (Allowed("GoalsTasks.TeamTasks") || Allowed("GoalsTasks.MyTasks")) ? Visibility.Visible : Visibility.Collapsed;
        AddButton.Visibility = Allowed(goalsView ? "GoalsTasks.Goals" : "GoalsTasks.TeamTasks", PermissionLevel.Manage) ? Visibility.Visible : Visibility.Collapsed;
        SubtaskButton.Visibility = !goalsView && Allowed("GoalsTasks.TeamTasks", PermissionLevel.Manage) ? Visibility.Visible : Visibility.Collapsed;
        if (goalsView)
        {
            var goals = await _service.GetGoalsAsync();
            GoalsGrid.ItemsSource = goals.Select(x => new GoalRow(x)).ToList();
            Summary.Text = $"{UiText.T("الأهداف", "Goals")}: {goals.Count}";
        }
        else
        {
            var status = (StatusFilter.SelectedItem as WorkUi.Option<WorkStatus?>)?.Value;
            var tasks = await _service.GetTasksAsync(_view == "GoalsTasks.MyTasks", Search.Text, status);
            var goalId = _selectedGoalId ?? (GoalFilter.SelectedItem as WorkUi.Option<int?>)?.Value;
            _selectedGoalId = null;
            var employeeId = (EmployeeFilter.SelectedItem as WorkUi.Option<int?>)?.Value;
            var goalOptions = new List<WorkUi.Option<int?>> { new(null, UiText.T("كل الأهداف", "All goals")) };
            goalOptions.AddRange(tasks.Where(x => x.GoalId != null).GroupBy(x => x.GoalId).Select(g => new WorkUi.Option<int?>(g.Key, g.First().Goal?.Title ?? $"#{g.Key}")));
            if (goalId.HasValue && goalOptions.All(x => x.Value != goalId)) goalOptions.Add(new(goalId, $"#{goalId}"));
            GoalFilter.ItemsSource = goalOptions; GoalFilter.SelectedItem = goalOptions.FirstOrDefault(x => x.Value == goalId) ?? goalOptions[0];
            var employeeOptions = new List<WorkUi.Option<int?>> { new(null, UiText.T("كل الموظفين", "All employees")) };
            employeeOptions.AddRange(tasks.GroupBy(x => x.AssignedEmployeeId).Select(g => new WorkUi.Option<int?>(g.Key, g.First().AssignedEmployee?.FullName ?? $"#{g.Key}")));
            EmployeeFilter.ItemsSource = employeeOptions; EmployeeFilter.SelectedItem = employeeOptions.FirstOrDefault(x => x.Value == employeeId) ?? employeeOptions[0];
            employeeId = (EmployeeFilter.SelectedItem as WorkUi.Option<int?>)?.Value;
            if (goalId.HasValue) tasks = tasks.Where(x => x.GoalId == goalId).ToList();
            if (employeeId.HasValue) tasks = tasks.Where(x => x.AssignedEmployeeId == employeeId).ToList();
            TasksGrid.ItemsSource = tasks.Select(x => new TaskRow(x)).ToList();
            Summary.Text = $"{(_view == "GoalsTasks.MyTasks" ? UiText.T("مهامي", "My Tasks") : UiText.T("مهام الفريق", "Team Tasks"))}: {tasks.Count}   |   {UiText.T("متأخرة", "Overdue")}: {tasks.Count(x => x.DueDate?.Date < DateTime.Today && x.Status is not (WorkStatus.Done or WorkStatus.Cancelled))}";
        }
        if (Allowed("GoalsTasks.MyTasks") || Allowed("GoalsTasks.TeamTasks"))
            Notifications.ItemsSource = (await _service.GetNotificationsAsync()).Select(x => new NoticeRow(x)).ToList();
    }
    private async void View_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string view }) { _view = view; await WorkUi.Run(this, RefreshAsync); }
    }
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await WorkUi.Run(this, RefreshAsync);
    private async void Add_Click(object sender, RoutedEventArgs e) => await WorkUi.Run(this, async () =>
    {
        if (_view == "GoalsTasks.Goals")
        {
            var window = new GoalEditorWindow(_service, _permissions, await _service.GetEmployeesAsync(), null, true) { Owner = this }; window.ShowDialog();
        }
        else await EditTaskAsync(null, null);
        await RefreshAsync();
    });
    private async Task EditTaskAsync(WorkTask? task, WorkTask? parent)
    {
        var employees = await _service.GetEmployeesAsync();
        var goals = Allowed("GoalsTasks.Goals") ? await _service.GetGoalsAsync() : Array.Empty<GoalProgress>();
        var tasks = await _service.GetTasksAsync(false);
        new TaskEditorWindow(_service, employees, goals, tasks, task, parent) { Owner = this }.ShowDialog();
    }
    private async void Open_Click(object sender, RoutedEventArgs e) => await WorkUi.Run(this, OpenAsync);
    private async void Grid_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Ignore headers and empty space.
        if (ItemsControl.ContainerFromElement((ItemsControl)sender, e.OriginalSource as DependencyObject) is DataGridRow)
            await WorkUi.Run(this, OpenAsync);
    }
    private async Task OpenAsync()
    {
        if (_view == "GoalsTasks.Goals" && GoalsGrid.SelectedItem is GoalRow goal)
        {
            var canEdit = Allowed("GoalsTasks.Goals", PermissionLevel.Manage);
            var employees = canEdit ? await _service.GetEmployeesAsync() : new[] { new EmployeeTaskLookup(goal.Item.Goal.OwnerEmployeeId, goal.Item.Goal.OwnerEmployee?.FullName ?? "") };
            new GoalEditorWindow(_service, _permissions, employees, goal.Item.Goal, canEdit) { Owner = this }.ShowDialog();
        }
        else if (TasksGrid.SelectedItem is TaskRow selected)
        {
            var task = await _service.GetTaskAsync(selected.Item.Id);
            new TaskDetailsWindow(_service, _permissions, task, EditTaskAsync) { Owner = this }.ShowDialog();
        }
        await RefreshAsync();
    }
    private async void Subtask_Click(object sender, RoutedEventArgs e) => await WorkUi.Run(this, async () =>
    {
        if (TasksGrid.SelectedItem is TaskRow selected) { await EditTaskAsync(null, await _service.GetTaskAsync(selected.Item.Id)); await RefreshAsync(); }
    });
    private async void GoalTasks_Click(object sender, RoutedEventArgs e) => await WorkUi.Run(this, async () =>
    {
        if (GoalsGrid.SelectedItem is not GoalRow goal) return;
        _selectedGoalId = goal.Item.Goal.Id;
        _view = Allowed("GoalsTasks.TeamTasks") ? "GoalsTasks.TeamTasks" : "GoalsTasks.MyTasks";
        Search.Clear(); StatusFilter.SelectedIndex = 0; EmployeeFilter.SelectedIndex = 0;
        await RefreshAsync();
    });
    private async void Notification_Click(object sender, RoutedEventArgs e) => await WorkUi.Run(this, async () =>
    {
        if (Notifications.SelectedItem is not NoticeRow notice) return;
        var task = await _service.GetTaskAsync(notice.Item.TaskId);
        new TaskDetailsWindow(_service, _permissions, task, EditTaskAsync) { Owner = this }.ShowDialog();
        await _service.MarkNotificationReadAsync(notice.Item.Id); await RefreshAsync();
    });
}
