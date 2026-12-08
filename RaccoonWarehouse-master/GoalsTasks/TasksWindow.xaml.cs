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

public partial class TasksWindow : Window
{
    private readonly IGoalsTasksService _service;
    private readonly IPermissionService _permissions;
    private string _view = "GoalsTasks.MyTasks";
    private int? _goalId;
    private bool _loaded;

    private sealed record TaskRow(WorkTask Item)
    {
        public string Status => WorkUi.Status(Item.Status);
        public string Priority => WorkUi.Priority(Item.Priority);
        public bool Overdue => Item.DueDate?.Date < DateTime.Today && Item.Status is not (WorkStatus.Done or WorkStatus.Cancelled);
    }
    private sealed record NoticeRow(TaskNotificationView Item)
    {
        public string Label => $"#{Item.TaskId} — {WorkUi.Message(Item.Message)} ({Item.CreatedDate.ToLocalTime():g})";
    }

    public TasksWindow(IGoalsTasksService service, IPermissionService permissions, IUserSession session)
    {
        _service = service;
        _permissions = permissions;
        InitializeComponent();
        DemoButton.Visibility = permissions.HasPermission("GoalsTasks.Goals", PermissionLevel.Manage)
            && permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.Manage)
            && permissions.HasPermission("Employees.EmployeeProfiles", PermissionLevel.Manage)
            ? Visibility.Visible : Visibility.Collapsed;
        var statuses = new List<WorkUi.Option<WorkStatus?>> { new(null, UiText.T("كل الحالات", "All statuses")) };
        statuses.AddRange(Enum.GetValues<WorkStatus>().Select(x => new WorkUi.Option<WorkStatus?>(x, WorkUi.Status(x))));
        StatusFilter.ItemsSource = statuses;
        StatusFilter.SelectedIndex = 0;
        session.Changed += (_, _) => Dispatcher.Invoke(Close);
        Loaded += async (_, _) => { _loaded = true; await WorkUi.Run(this, RefreshAsync); };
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
        IReadOnlyList<WorkTask> tasks = await _service.GetTasksAsync(_view == "GoalsTasks.MyTasks", Search.Text, status);
        var goalOptions = new List<WorkUi.Option<int?>> { new(null, UiText.T("كل الأهداف", "All goals")) };
        goalOptions.AddRange(tasks.Where(x => x.GoalId != null).GroupBy(x => x.GoalId).Select(g => new WorkUi.Option<int?>(g.Key, g.First().Goal?.Title ?? $"#{g.Key}")));
        if (_goalId.HasValue && goalOptions.All(x => x.Value != _goalId)) goalOptions.Add(new(_goalId, $"#{_goalId}"));
        GoalFilter.ItemsSource = goalOptions;
        GoalFilter.SelectedItem = goalOptions.FirstOrDefault(x => x.Value == _goalId) ?? goalOptions[0];
        var employeeOptions = new List<WorkUi.Option<int?>> { new(null, UiText.T("كل الموظفين", "All employees")) };
        employeeOptions.AddRange(tasks.GroupBy(x => x.AssignedEmployeeId).Select(g => new WorkUi.Option<int?>(g.Key, g.First().AssignedEmployee?.FullName ?? $"#{g.Key}")));
        EmployeeFilter.ItemsSource = employeeOptions;
        EmployeeFilter.SelectedIndex = 0;
        var selectedGoal = (GoalFilter.SelectedItem as WorkUi.Option<int?>)?.Value;
        var selectedEmployee = (EmployeeFilter.SelectedItem as WorkUi.Option<int?>)?.Value;
        if (selectedGoal.HasValue) tasks = tasks.Where(x => x.GoalId == selectedGoal).ToList();
        if (selectedEmployee.HasValue) tasks = tasks.Where(x => x.AssignedEmployeeId == selectedEmployee).ToList();
        TasksGrid.ItemsSource = tasks.Select(x => new TaskRow(x)).ToList();
        Summary.Text = $"{(_view == "GoalsTasks.MyTasks" ? UiText.T("مهامي", "My Tasks") : UiText.T("مهام الفريق", "Team Tasks"))}: {tasks.Count}   |   {UiText.T("متأخرة", "Overdue")}: {tasks.Count(x => x.DueDate?.Date < DateTime.Today && x.Status is not (WorkStatus.Done or WorkStatus.Cancelled))}";
        if (_permissions.HasPermission("GoalsTasks.MyTasks", PermissionLevel.View) || _permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.View))
            Notifications.ItemsSource = (await _service.GetNotificationsAsync()).Select(x => new NoticeRow(x)).ToList();
    }

    private async void View_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string view }) { _view = view; _goalId = null; await WorkUi.Run(this, RefreshAsync); }
    }
    private async void Demo_Click(object sender, RoutedEventArgs e) => await WorkUi.Run(this, async () =>
    {
        var added = await _service.AddDemoDataAsync(UiText.IsEnglish);
        await RefreshAsync();
        MessageBox.Show(this, added
            ? UiText.T("تمت إضافة خمسة أهداف و25 مهمة لهذا الفرع.", "Added five goals and 25 tasks to this branch.")
            : UiText.T("بيانات العرض موجودة في هذا الفرع.", "This branch already has demo data."),
            UiText.T("بيانات تجريبية", "Demo data"), MessageBoxButton.OK, MessageBoxImage.Information);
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
    private async void Grid_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement((ItemsControl)sender, e.OriginalSource as DependencyObject) is DataGridRow)
            await OpenAsync();
    }
    private async void Notification_Click(object sender, RoutedEventArgs e) => await WorkUi.Run(this, async () =>
    {
        if (Notifications.SelectedItem is not NoticeRow notice) return;
        var task = await _service.GetTaskAsync(notice.Item.TaskId);
        new TaskDetailsWindow(_service, _permissions, task, EditTaskAsync) { Owner = this }.ShowDialog();
        await _service.MarkNotificationReadAsync(notice.Item.Id);
        await RefreshAsync();
    });
    private async Task OpenAsync()
    {
        if (TasksGrid.SelectedItem is not TaskRow selected) return;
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
