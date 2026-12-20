using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Core.GoalsTasks;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.GoalsTasks;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace RaccoonWarehouse.GoalsTasks;

public partial class TasksWindow : Window
{
    private readonly IGoalsTasksService _service;
    private readonly IPermissionService _permissions;
    private readonly IUserSession _session;
    private readonly IWorkRoutineService _routines;
    private bool _listMode;
    private string _view = "GoalsTasks.MyTasks";
    private TaskViewScope _myTaskScope = TaskViewScope.MyAssigned;
    private int? _goalId;
    private bool _loaded;
    private bool _refreshing;
    private int _loading;
    // "Latest updates" strip: local per-user state, a one-minute silent refresh, and the newest entry shown.
    private readonly WorkFeedPreferences _feedPrefs;
    private readonly DispatcherTimer _feedTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private bool _feedLoading;
    private int _feedNewest;
    private int _feedUnread;

    // Database calls go through these: the loading line shows at once, the shared loading window if slow.
    private async Task<T> Load<T>(Func<Task<T>> work)
    {
        if (++_loading == 1) LoadingBar.Visibility = Visibility.Visible;
        try { return await WorkUi.Busy(this, work); }
        finally { if (--_loading == 0) LoadingBar.Visibility = Visibility.Hidden; }
    }
    private async Task Save(Func<Task> work)
    {
        if (++_loading == 1) LoadingBar.Visibility = Visibility.Visible;
        try { await WorkUi.BusyAction(this, work); }
        finally { if (--_loading == 0) LoadingBar.Visibility = Visibility.Hidden; }
    }

    private async void CounterPlus_Click(object sender, RoutedEventArgs e) => await AdjustCounterAsync(sender, 1);
    private async void CounterMinus_Click(object sender, RoutedEventArgs e) => await AdjustCounterAsync(sender, -1);
    private async void CounterEdit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: WorkTask task } || task.Goal == null) return;
        var value = WorkUi.ReadCounterValue(this, task.Goal.CurrentValue ?? 0);
        if (!value.HasValue) return;
        await WorkUi.RunUi(this, async () =>
        {
            await Save(() => _service.SetGoalCounterAsync(task.Id, task.Goal.Version, value.Value));
            await RefreshAsync();
        });
    }
    private async Task AdjustCounterAsync(object sender, int delta)
    {
        if (sender is not Button { Tag: WorkTask task } || task.Goal == null) return;
        await WorkUi.RunUi(this, async () =>
        {
            await Save(() => _service.AdjustGoalCounterAsync(task.Id, task.Goal.Version, delta));
            await RefreshAsync();
        });
    }

    // UserId / Manager / CanOperate decide the quick button; the service checks the move again.
    private sealed record TaskRow(WorkTask Item, int? UserId = null, bool Manager = false, bool CanOperate = false)
    {
        public bool Open => Item.Status is not (WorkStatus.Done or WorkStatus.Cancelled);
        public bool DueSoon => Open && !Overdue && Item.DueDate.HasValue && Item.DueDate.Value.Date <= DateTime.Today.AddDays(2);
        public Visibility DueSoonVisibility => DueSoon ? Visibility.Visible : Visibility.Collapsed;
        public string DueSoonLabel => UiText.T("قريب الموعد", "Due soon");
        public Visibility RoutineVisibility => Item.TemplateId.HasValue ? Visibility.Visible : Visibility.Collapsed;
        public string RoutineLabel => UiText.T("متكررة", "Recurring");
        public WorkStatus? NextStatus
        {
            get
            {
                var assignee = UserId.HasValue && Item.AssignedEmployee?.UserId == UserId;
                var reviewer = UserId.HasValue && Item.ReviewerEmployee?.UserId == UserId;
                if (Item.Status == WorkStatus.PendingReview) return Manager || (reviewer && CanOperate) ? WorkStatus.Done : null;
                if (!Open || !(Manager || (assignee && CanOperate))) return null;
                return Item.Status switch
                {
                    WorkStatus.ToDo or WorkStatus.Blocked => WorkStatus.InProgress,
                    WorkStatus.InProgress => Item.ReviewerEmployeeId.HasValue ? WorkStatus.PendingReview : WorkStatus.Done,
                    _ => null
                };
            }
        }
        public string QuickLabel => (Item.Status, NextStatus) switch
        {
            (WorkStatus.ToDo, _) => UiText.T("بدء", "Start"),
            (WorkStatus.Blocked, _) => UiText.T("استئناف", "Resume"),
            (_, WorkStatus.PendingReview) => UiText.T("إرسال للمراجعة", "Submit for review"),
            (WorkStatus.PendingReview, _) => UiText.T("اعتماد", "Approve"),
            _ => UiText.T("إنهاء", "Complete")
        };
        public Visibility QuickVisibility => NextStatus.HasValue ? Visibility.Visible : Visibility.Collapsed;
        public string Status => WorkUi.Status(Item.Status);
        public string Priority => WorkUi.Priority(Item.Priority);
        public Brush PriorityBrush => Item.Priority switch
        {
            WorkPriority.Urgent => Brush("#C62828"),
            WorkPriority.High => Brush("#9A6B00"),
            WorkPriority.Low => Brush("#5B6B7A"),
            _ => Brush("#2478D4")
        };
        public Brush PriorityBackground => Item.Priority switch
        {
            WorkPriority.Urgent => Brush("#FDE8E8"),
            WorkPriority.High => Brush("#FFF4DB"),
            WorkPriority.Low => Brush("#EEF2F6"),
            _ => Brush("#E6F0FC")
        };
        public string GoalTitle => Item.Goal?.Title ?? UiText.T("بدون هدف", "No goal");
        public Visibility CounterVisibility => Item.IsGoalCounter && Item.Goal != null ? Visibility.Visible : Visibility.Collapsed;
        public string CounterText => $"{Item.Goal?.CurrentValue:0.##} / {Item.Goal?.TargetValue:0.##}";
        public string Assignee => Item.AssignedEmployee?.FullName ?? UiText.T("غير مسندة", "Unassigned");
        public bool Overdue => Item.DueDate?.Date < DateTime.Today && Item.Status is not (WorkStatus.Done or WorkStatus.Cancelled);
        public Visibility OverdueVisibility => Overdue ? Visibility.Visible : Visibility.Collapsed;
        public string OverdueLabel => UiText.T("متأخرة", "Overdue");
        public Visibility CancelledVisibility => Item.Status == WorkStatus.Cancelled ? Visibility.Visible : Visibility.Collapsed;
        public string DueText => Item.DueDate.HasValue
            ? Item.DueDate.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
            : UiText.T("بدون موعد", "No due date");
        public Brush StatusBrush => Overdue ? Brush("#C62828") : Item.Status switch
        {
            WorkStatus.ToDo => Brush("#2478D4"),
            WorkStatus.InProgress => Brush("#9A6B00"),
            WorkStatus.Blocked => Brush("#C62828"),
            WorkStatus.PendingReview => Brush("#6A45C2"),
            WorkStatus.Done => Brush("#1E8A4C"),
            _ => Brush("#6B7680")
        };
        private static Brush Brush(string value) => (Brush)new BrushConverter().ConvertFromString(value)!;
    }

    private sealed record NoticeRow(TaskNotificationView Item)
    {
        public string Label => $"#{Item.TaskId} — {WorkUi.Message(Item.Message)} ({Item.CreatedDate.ToLocalTime().ToString("dd/MM/yyyy hh:mm tt", System.Globalization.CultureInfo.InvariantCulture)})";
    }

    private sealed record TeamMemberRow(string Name, string Summary, double Percent, string ProgressText);

    public TasksWindow(IGoalsTasksService service, IPermissionService permissions, IUserSession session, IWorkRoutineService routines)
    {
        _service = service;
        _routines = routines;
        _permissions = permissions;
        _session = session;
        InitializeComponent();
        _feedPrefs = WorkFeedPreferences.Load(session.CurrentUserId);
        ApplyText();
        ApplyFeedVisibility();
        _feedTimer.Tick += async (_, _) => await LoadFeedAsync();
        Closed += (_, _) =>
        {
            _feedTimer.Stop();
            if (!_feedPrefs.Hidden) _feedPrefs.MarkSeen(_feedNewest);
        };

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

        BuildGridColumns();
        session.Changed += (_, _) => Dispatcher.Invoke(Close);
        SizeChanged += (_, _) => ApplyTeamSummaryLayout();
        Loaded += async (_, _) => { _loaded = true; await WorkUi.RunUi(this, RefreshAsync); _feedTimer.Start(); };
    }

    private void ApplyText()
    {
        GoalsButton.Content = UiText.T("الأهداف", "Goals");
        SetActivityButtonText();
        FeedTitle.Text = UiText.T("آخر التحديثات", "Latest updates");
        FeedHideButton.Content = UiText.T("إخفاء", "Hide");
        FeedAllButton.Content = UiText.T("عرض كل التحديثات", "Show all updates");
        FeedEmpty.Text = UiText.T("لا توجد تحديثات خلال آخر 7 أيام.", "No updates in the last 7 days.");
        RoutinesButton.Content = UiText.T("المهام المتكررة", "Recurring tasks");
        PerformanceButton.Content = UiText.T("تقرير الأداء", "Performance");
        ViewModeLabel.Text = UiText.T("طريقة العرض", "View as");
        BoardModeButton.Content = UiText.T("لوحة", "Board");
        ListModeButton.Content = UiText.T("قائمة", "List");
        TitleText.Text = UiText.T("لوحة المهام", "Task board");
        SubtitleText.Text = UiText.T("تابع العمل حسب الحالة والأولوية والموعد.", "Track work by status, priority, and due date.");
        DemoButton.Content = UiText.T("بيانات تجريبية", "Demo data");
        AddButton.Content = UiText.T("إضافة مهمة", "Add task");
        MyTasksButton.Content = UiText.T("مهامي", "My tasks");
        TeamTasksButton.Content = UiText.T("متابعة الفريق", "Team follow-up");
        RoleLabel.Text = UiText.T("نوع المتابعة", "View");
        AssignedTasksButton.Content = UiText.T("المهام المسندة إليّ", "Assigned to me");
        ReviewTasksButton.Content = UiText.T("المهام التي أراجعها", "Tasks I review");
        RefreshButton.Content = UiText.T("تحديث", "Refresh");
        SearchLabel.Text = UiText.T("بحث بعنوان المهمة", "Search by task title");
        StatusLabel.Text = UiText.T("الحالة", "Status");
        PriorityLabel.Text = UiText.T("الأولوية", "Priority");
        GoalLabel.Text = UiText.T("الهدف", "Goal");
        EmployeeLabel.Text = UiText.T("الموظف", "Employee");
        Search.ToolTip = UiText.T("بحث بعنوان المهمة", "Search by task title");
        SearchButton.Content = UiText.T("بحث", "Search");
        NotificationsButtonText.Text = UiText.T("التنبيهات", "Notifications");
        NotificationsTitle.Text = UiText.T("التنبيهات", "Notifications");
        NotificationsEmpty.Text = UiText.T("لا توجد تنبيهات جديدة", "No new notifications");
        ToDoHeader.Text = UiText.T("للعمل", "To do");
        InProgressHeader.Text = UiText.T("قيد التنفيذ", "In progress");
        BlockedHeader.Text = UiText.T("متوقفة بعائق", "Blocked");
        ReviewHeader.Text = UiText.T("بانتظار المراجعة", "Pending review");
        DoneHeader.Text = UiText.T("مكتملة", "Done");
        foreach (var empty in new[] { ToDoEmpty, InProgressEmpty, BlockedEmpty, ReviewEmpty, DoneEmpty })
            empty.Text = UiText.T("لا توجد مهام", "No tasks");
        TotalMetricLabel.Text = UiText.T("إجمالي المهام", "Total tasks");
        InProgressMetricLabel.Text = UiText.T("قيد التنفيذ", "In progress");
        ReviewMetricLabel.Text = UiText.T("بانتظار المراجعة", "Pending review");
        DoneMetricLabel.Text = UiText.T("مكتملة", "Completed");
        OverdueMetricLabel.Text = UiText.T("متأخرة", "Overdue");
        TeamSummaryTitle.Text = UiText.T("ملخص متابعة الفريق", "Team follow-up summary");
        GoalsButton.Visibility = _permissions.HasPermission("GoalsTasks.Goals", PermissionLevel.View) ? Visibility.Visible : Visibility.Collapsed;
        MyTasksButton.Visibility = _permissions.HasPermission("GoalsTasks.MyTasks", PermissionLevel.View) ? Visibility.Visible : Visibility.Collapsed;
        TeamTasksButton.Visibility = _permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.View) ? Visibility.Visible : Visibility.Collapsed;
        AddButton.Visibility = _permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.Manage) ? Visibility.Visible : Visibility.Collapsed;
        RoutinesButton.Visibility = AddButton.Visibility;
        PerformanceButton.Visibility = TeamTasksButton.Visibility;
    }

    private void BuildGridColumns()
    {
        foreach (var (header, path, width) in new[]
        {
            ("#", "Item.Id", 70.0), (UiText.T("المهمة", "Task"), "Item.Title", 0.0), (UiText.T("الحالة", "Status"), "Status", 140.0),
            (UiText.T("الأولوية", "Priority"), "Priority", 110.0), (UiText.T("الموظف", "Employee"), "Assignee", 180.0),
            (UiText.T("الهدف", "Goal"), "GoalTitle", 200.0), (UiText.T("الموعد", "Due date"), "DueText", 120.0)
        })
            TaskGrid.Columns.Add(new DataGridTextColumn
            {
                Header = header, Binding = new System.Windows.Data.Binding(path),
                Width = width == 0 ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(width)
            });
    }

    public void ShowForGoal(int goalId)
    {
        _goalId = goalId;
        _view = _permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.View) ? "GoalsTasks.TeamTasks" : "GoalsTasks.MyTasks";
        if (_loaded) Dispatcher.BeginInvoke(async () => await WorkUi.RunUi(this, RefreshAsync));
    }

    public void ShowForView(string view)
    {
        _view = view is "GoalsTasks.TeamTasks" or "GoalsTasks.MyTasks" ? view : "GoalsTasks.MyTasks";
        _goalId = null;
        if (_loaded) Dispatcher.BeginInvoke(async () => await WorkUi.RunUi(this, RefreshAsync));
    }

    private async Task RefreshAsync()
    {
        // Filling the filter lists raises SelectionChanged; the flag stops that from starting another refresh.
        _refreshing = true;
        try { await RefreshCoreAsync(); }
        finally { _refreshing = false; }
        await LoadFeedAsync();
    }

    // ---------------- Latest updates strip ----------------
    // Silent: no loading window, and a failed refresh keeps the last rows (the next tick tries again).
    private async Task LoadFeedAsync()
    {
        if (_feedLoading) return;
        _feedLoading = true;
        try
        {
            var items = await _service.GetActivityAsync(DateTime.Today.AddDays(-7), ActivityFilter.All, null, null, 15);
            var seen = _feedPrefs.LastSeenEntryId;
            FeedList.Children.Clear();
            foreach (var item in items)
            {
                var id = item.TaskId;
                FeedList.Children.Add(WorkUi.FeedRow(item, item.EntryId > seen, true, () => OpenTaskByIdAsync(id), this));
            }
            FeedEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            _feedNewest = items.Count == 0 ? _feedNewest : Math.Max(_feedNewest, items[0].EntryId);
            _feedUnread = items.Count(x => x.EntryId > seen);
            SetActivityButtonText();
        }
        catch (Exception)
        {
            // Ignored on purpose: the strip is a convenience view.
        }
        finally { _feedLoading = false; }
    }

    private void SetActivityButtonText() => ActivityButton.Content = _feedUnread > 0
        ? UiText.T($"آخر التحديثات ({_feedUnread})", $"Latest updates ({_feedUnread})")
        : UiText.T("آخر التحديثات", "Latest updates");

    private void ApplyFeedVisibility()
    {
        var hidden = _feedPrefs.Hidden;
        FeedPanel.Visibility = hidden ? Visibility.Collapsed : Visibility.Visible;
        FeedColumn.Width = hidden ? new GridLength(0) : new GridLength(300);
    }

    // Hiding counts as having seen the current updates.
    private void FeedHide_Click(object sender, RoutedEventArgs e)
    {
        _feedPrefs.MarkSeen(_feedNewest);
        _feedPrefs.SetHidden(true);
        _feedUnread = 0;
        SetActivityButtonText();
        ApplyFeedVisibility();
    }

    private void FeedAll_Click(object sender, RoutedEventArgs e) =>
        new ActivityWindow(_service, _permissions, OpenTaskByIdAsync) { Owner = this }.Show();

    private async Task OpenTaskByIdAsync(int id)
    {
        var task = await Load(() => _service.GetTaskAsync(id));
        new TaskDetailsWindow(_service, _permissions, _session, task, EditTaskAsync) { Owner = this }.ShowDialog();
        await RefreshAsync();
    }

    private async Task RefreshCoreAsync()
    {
        var status = (StatusFilter.SelectedItem as WorkUi.Option<WorkStatus?>)?.Value;
        var priority = (PriorityFilter.SelectedItem as WorkUi.Option<WorkPriority?>)?.Value;
        var selectedGoal = (GoalFilter.SelectedItem as WorkUi.Option<int?>)?.Value ?? _goalId;
        var selectedEmployee = (EmployeeFilter.SelectedItem as WorkUi.Option<int?>)?.Value;
        var search = Search.Text;
        var isTeamView = _view == "GoalsTasks.TeamTasks";
        TeamTasksButton.IsChecked = isTeamView;
        MyTasksButton.IsChecked = !isTeamView;
        AssignedTasksButton.IsChecked = _myTaskScope != TaskViewScope.MyReview;
        ReviewTasksButton.IsChecked = _myTaskScope == TaskViewScope.MyReview;

        IReadOnlyList<WorkTask> tasks;
        if (isTeamView)
        {
            MyTaskRolesPanel.Visibility = Visibility.Collapsed;
            tasks = await Load(() => _service.GetTasksAsync(TaskViewScope.Team, search, status));
        }
        else
        {
            MyTaskRolesPanel.Visibility = Visibility.Visible;
            var assignedTasks = await Load(() => _service.GetTasksAsync(TaskViewScope.MyAssigned, search, status));
            var reviewTasks = await Load(() => _service.GetTasksAsync(TaskViewScope.MyReview, search, status));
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

        var manager = _permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.Manage);
        var canOperate = _permissions.HasPermission("GoalsTasks.MyTasks", PermissionLevel.Manage);
        var rows = tasks.Select(x => new TaskRow(x, _session.CurrentUserId, manager, canOperate)).ToList();
        TaskGrid.ItemsSource = rows;
        TaskGrid.Visibility = _listMode ? Visibility.Visible : Visibility.Collapsed;
        BoardGrid.Visibility = _listMode ? Visibility.Collapsed : Visibility.Visible;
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
        SetColumn(ToDoList, ToDoCount, ToDoEmpty, rows.Where(x => x.Item.Status == WorkStatus.ToDo));
        SetColumn(InProgressList, InProgressCount, InProgressEmpty, rows.Where(x => x.Item.Status == WorkStatus.InProgress));
        SetColumn(BlockedList, BlockedCount, BlockedEmpty, rows.Where(x => x.Item.Status == WorkStatus.Blocked));
        SetColumn(ReviewList, ReviewCount, ReviewEmpty, rows.Where(x => x.Item.Status == WorkStatus.PendingReview));
        // Cancelled tasks stay visible at the end of the last column, marked with a grey badge.
        SetColumn(DoneList, DoneCount, DoneEmpty, rows.Where(x => x.Item.Status is WorkStatus.Done or WorkStatus.Cancelled)
            .OrderBy(x => x.Item.Status == WorkStatus.Cancelled));

        TotalTasksCount.Text = rows.Count.ToString();
        InProgressTasksCount.Text = rows.Count(x => x.Item.Status == WorkStatus.InProgress).ToString();
        ReviewTasksCount.Text = rows.Count(x => x.Item.Status == WorkStatus.PendingReview).ToString();
        DoneTasksCount.Text = rows.Count(x => x.Item.Status == WorkStatus.Done).ToString();
        OverdueTasksCount.Text = rows.Count(x => x.Overdue).ToString();

        if (_permissions.HasPermission("GoalsTasks.MyTasks", PermissionLevel.View) || _permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.View))
        {
            var notices = (await Load(() => _service.GetNotificationsAsync())).Select(x => new NoticeRow(x)).ToList();
            Notifications.ItemsSource = notices;
            NotificationsCount.Text = notices.Count.ToString();
            NotificationsBadge.Visibility = notices.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            NotificationsEmpty.Visibility = notices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            NotificationsButton.Visibility = Visibility.Collapsed;
        }
    }

    private static void SetColumn(ListBox list, TextBlock count, TextBlock empty, IEnumerable<TaskRow> rows)
    {
        var items = rows.ToList();
        list.ItemsSource = items;
        count.Text = items.Count.ToString();
        empty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyTeamSummaryLayout()
    {
        if (_view == "GoalsTasks.TeamTasks" && TeamSummaryExpander.Visibility == Visibility.Visible)
            TeamSummaryExpander.IsExpanded = ActualWidth >= 1250;
    }

    private async void View_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string view }) { _view = view; _goalId = null; _myTaskScope = TaskViewScope.MyAssigned; await WorkUi.RunUi(this, RefreshAsync); }
    }

    private async void MyTaskRole_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: "Review" }) _myTaskScope = TaskViewScope.MyReview;
        else _myTaskScope = TaskViewScope.MyAssigned;
        await WorkUi.RunUi(this, RefreshAsync);
    }

    private async void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loaded && !_refreshing) await WorkUi.RunUi(this, RefreshAsync);
    }

    private async void Search_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await WorkUi.RunUi(this, RefreshAsync);
    }

    private async void Demo_Click(object sender, RoutedEventArgs e) => await WorkUi.RunUi(this, async () =>
    {
        var added = await Load(() => _service.AddDemoDataAsync(UiText.IsEnglish));
        await RefreshAsync();
        MessageBox.Show(this, added ? UiText.T("تمت إضافة خمسة أهداف و25 مهمة لهذا الفرع.", "Added five goals and 25 tasks to this branch.") : UiText.T("بيانات العرض موجودة في هذا الفرع.", "This branch already has demo data."), UiText.T("بيانات تجريبية", "Demo data"), MessageBoxButton.OK, MessageBoxImage.Information);
    });

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await WorkUi.RunUi(this, RefreshAsync);

    private void Goals_Click(object sender, RoutedEventArgs e)
    {
        if (!_permissions.HasPermission("GoalsTasks.Goals", PermissionLevel.View)) return;
        WindowManager.Show<GoalsWindow>(WindowSizeType.LargeRectangle);
    }

    private async void Add_Click(object sender, RoutedEventArgs e) => await WorkUi.RunUi(this, async () =>
    {
        if (!_permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.Manage)) return;
        var employees = await Load(() => _service.GetEmployeesAsync());
        var goals = _permissions.HasPermission("GoalsTasks.Goals", PermissionLevel.View) ? await Load(() => _service.GetGoalsAsync()) : Array.Empty<GoalProgress>();
        var tasks = await Load(() => _service.GetTasksAsync(false));
        new TaskEditorWindow(_service, employees, goals, tasks, null, null) { Owner = this }.ShowDialog();
        await RefreshAsync();
    });

    private async void OpenCard_Click(object sender, RoutedEventArgs e)
    {
        // Clicks on the counter buttons inside the card bubble up to the card: ignore those.
        if (!ReferenceEquals(e.OriginalSource, sender)) return;
        if (sender is Button { Tag: TaskRow row }) await WorkUi.RunUi(this, () => OpenAsync(row));
    }

    private async void Quick_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: TaskRow row } || row.NextStatus is not WorkStatus next) return;
        await WorkUi.RunUi(this, async () =>
        {
            await Save(() => _service.ChangeStatusAsync(row.Item.Id, row.Item.Version, next));
            await RefreshAsync();
        });
    }

    private void Mode_Click(object sender, RoutedEventArgs e)
    {
        _listMode = sender is FrameworkElement { Tag: "List" };
        TaskGrid.Visibility = _listMode ? Visibility.Visible : Visibility.Collapsed;
        BoardGrid.Visibility = _listMode ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void TaskGrid_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (TaskGrid.SelectedItem is TaskRow row) await WorkUi.RunUi(this, () => OpenAsync(row));
    }

    // Non-modal so it can stay open beside the board; opening a task from it uses the same details window.
    // The header button shows the strip when hidden; when the strip is already open it opens the full window.
    private void Activity_Click(object sender, RoutedEventArgs e)
    {
        if (_feedPrefs.Hidden)
        {
            _feedPrefs.SetHidden(false);
            ApplyFeedVisibility();
            return;
        }
        FeedAll_Click(sender, e);
    }

    private async void Routines_Click(object sender, RoutedEventArgs e) => await WorkUi.RunUi(this, async () =>
    {
        if (!_permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.Manage)) return;
        new RoutinesWindow(_service, _routines, _permissions) { Owner = this }.ShowDialog();
        await RefreshAsync();
    });

    private void Performance_Click(object sender, RoutedEventArgs e)
    {
        if (!_permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.View)) return;
        new TaskPerformanceWindow(_routines) { Owner = this }.ShowDialog();
    }

    private void NotificationsButton_Click(object sender, RoutedEventArgs e) => NotificationsPopup.IsOpen = true;

    private async void NotificationItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: NoticeRow notice }) return;
        NotificationsPopup.IsOpen = false;
        await WorkUi.RunUi(this, async () =>
        {
            var task = await Load(() => _service.GetTaskAsync(notice.Item.TaskId));
            new TaskDetailsWindow(_service, _permissions, _session, task, EditTaskAsync) { Owner = this }.ShowDialog();
            await Save(() => _service.MarkNotificationReadAsync(notice.Item.Id));
            await RefreshAsync();
        });
    }

    private async Task OpenAsync(TaskRow selected)
    {
        var task = await Load(() => _service.GetTaskAsync(selected.Item.Id));
        new TaskDetailsWindow(_service, _permissions, _session, task, EditTaskAsync) { Owner = this }.ShowDialog();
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
