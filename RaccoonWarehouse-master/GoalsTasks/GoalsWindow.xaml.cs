using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Core.GoalsTasks;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.GoalsTasks;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;

namespace RaccoonWarehouse.GoalsTasks;

public partial class GoalsWindow : Window
{
    private readonly IGoalsTasksService _service;
    private readonly IPermissionService _permissions;
    private readonly IUserSession _session;
    private bool _loaded;
    private int _loading;
    // Loaded once; search and the archive filter work on this list without going back to the database.
    private IReadOnlyList<GoalProgress> _goals = Array.Empty<GoalProgress>();

    private sealed record GoalFilter(bool? Archived, string Label);
    private sealed record GoalCard(WorkGoal Goal, int CompletedTasks, int TotalTasks, decimal Percent, bool CanAddTask)
    {
        public Visibility AddTaskVisibility => CanAddTask && !Goal.IsArchived ? Visibility.Visible : Visibility.Collapsed;
        public string AddTaskLabel => UiText.T("+ مهمة", "+ Task");
        public string TasksLabel => UiText.T("عرض المهام", "View tasks");
        public string Title => Goal.Title;
        public string Description => string.IsNullOrWhiteSpace(Goal.Description) ? UiText.T("لا يوجد وصف", "No description") : Goal.Description;
        public string Priority => WorkUi.Priority(Goal.Priority);
        public Brush PriorityBrush => Goal.Priority switch
        {
            WorkPriority.Urgent => Brush("#C62828"),
            WorkPriority.High => Brush("#9A6B00"),
            WorkPriority.Low => Brush("#5B6B7A"),
            _ => Brush("#2478D4")
        };
        public Brush PriorityBackground => Goal.Priority switch
        {
            WorkPriority.Urgent => Brush("#FDE8E8"),
            WorkPriority.High => Brush("#FFF4DB"),
            WorkPriority.Low => Brush("#EEF2F6"),
            _ => Brush("#E6F0FC")
        };
        private static Brush Brush(string value) => (Brush)new BrushConverter().ConvertFromString(value)!;
        public string Progress => $"{Percent:0.#}%";
        public string Completed => $"{CompletedTasks} / {TotalTasks}";
        public bool IsNumeric => Goal.Measurement is GoalMeasurement.NumericTarget or GoalMeasurement.SalesTarget;
        public string MetricLabel => Goal.Measurement == GoalMeasurement.SalesTarget ? UiText.T("المبيعات / المستهدف", "Sales / target")
            : IsNumeric ? UiText.T("الحالي / المستهدف", "Current / target") : UiText.T("المهام المكتملة", "Completed tasks");
        private (string Label, (string Text, string Background) Colors)? HealthInfo => WorkUi.Health(Goal, Percent);
        public Visibility HealthVisibility => HealthInfo.HasValue ? Visibility.Visible : Visibility.Collapsed;
        public string HealthLabel => HealthInfo?.Label ?? "";
        public Brush HealthBrush => Brush(HealthInfo?.Colors.Text ?? "#5B6B7A");
        public Brush HealthBackground => Brush(HealthInfo?.Colors.Background ?? "#EEF2F6");
        public string Metric => IsNumeric ? $"{Goal.CurrentValue ?? 0:0.##} / {Goal.TargetValue ?? 0:0.##}" : Completed;
        public string Owner => Goal.OwnerEmployee?.FullName ?? "";
        public bool Overdue => !Goal.IsArchived && Percent < 100 && Goal.DueDate?.Date < DateTime.Today;
        public Visibility OverdueVisibility => Overdue ? Visibility.Visible : Visibility.Collapsed;
        public string OverdueLabel => UiText.T("متأخر", "Overdue");
        public Visibility ArchivedVisibility => Goal.IsArchived ? Visibility.Visible : Visibility.Collapsed;
        public string ArchivedLabel => UiText.T("مؤرشف", "Archived");
        public Brush DueBrush => Overdue ? Brush("#C62828") : Brush("#5B6B7A");
        public string DueDate => Goal.DueDate.HasValue
            ? Goal.DueDate.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
            : UiText.T("بدون موعد", "No due date");
    }

    public GoalsWindow(IGoalsTasksService service, IPermissionService permissions, IUserSession session)
    {
        _service = service;
        _permissions = permissions;
        _session = session;
        InitializeComponent();
        ApplyText();
        WorkUi.ForwardMouseWheel(GoalsCards, GoalsScrollViewer);
        DemoButton.Visibility = permissions.HasPermission("GoalsTasks.Goals", PermissionLevel.Manage)
            && permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.Manage)
            && permissions.HasPermission("Employees.EmployeeProfiles", PermissionLevel.Manage)
            ? Visibility.Visible : Visibility.Collapsed;
        AddButton.Visibility = CanManage ? Visibility.Visible : Visibility.Collapsed;
        ArchiveFilter.ItemsSource = new[]
        {
            new GoalFilter(null, UiText.T("كل الأهداف", "All goals")),
            new GoalFilter(false, UiText.T("الأهداف النشطة", "Active goals")),
            new GoalFilter(true, UiText.T("الأهداف المؤرشفة", "Archived goals"))
        };
        ArchiveFilter.SelectedIndex = 1;
        EventHandler changed = (_, _) => Dispatcher.Invoke(Close);
        session.Changed += changed;
        Closed += (_, _) => session.Changed -= changed;
        Loaded += async (_, _) => { _loaded = true; await WorkUi.RunUi(this, RefreshAsync); };
    }

    private bool CanManage => _permissions.HasPermission("GoalsTasks.Goals", PermissionLevel.Manage);

    private void ApplyText()
    {
        TitleText.Text = UiText.T("الأهداف", "Goals");
        SubtitleText.Text = UiText.T("تابع التقدم والمهام المرتبطة بكل هدف", "Track progress and the tasks linked to each goal");
        RefreshButton.Content = UiText.T("تحديث", "Refresh");
        AddButton.Content = UiText.T("إضافة هدف", "Add goal");
        DemoButton.Content = UiText.T("إضافة بيانات تجريبية", "Add demo data");
        SearchLabel.Text = UiText.T("بحث بعنوان الهدف", "Search by goal title");
        Search.ToolTip = UiText.T("بحث بعنوان الهدف", "Search by goal title");
        ArchiveLabel.Text = UiText.T("عرض", "Show");
        GoalsCountLabel.Text = UiText.T("عدد الأهداف", "Goals");
        AverageProgressLabel.Text = UiText.T("متوسط التقدم", "Average progress");
        CompletedGoalsLabel.Text = UiText.T("أهداف مكتملة", "Completed goals");
        OverdueGoalsLabel.Text = UiText.T("أهداف متأخرة", "Overdue goals");
        GoalsEmpty.Text = UiText.T("لا توجد أهداف مطابقة", "No matching goals");
    }

    // Database calls go through these: the loading line shows at once, the shared loading window if slow.
    private async Task<T> Load<T>(Func<Task<T>> work)
    {
        if (++_loading == 1) LoadingBar.Visibility = Visibility.Visible;
        try { return await WorkUi.Busy(this, work); }
        finally { if (--_loading == 0) LoadingBar.Visibility = Visibility.Hidden; }
    }

    private async Task RefreshAsync()
    {
        _goals = await Load(() => _service.GetGoalsAsync());
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var filter = ArchiveFilter.SelectedItem as GoalFilter;
        var search = Search.Text.Trim();
        var canAddTask = _permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.Manage);
        var cards = _goals
            .Where(x => filter?.Archived is not bool archived || x.Goal.IsArchived == archived)
            .Where(x => search.Length == 0 || x.Goal.Title.Contains(search, StringComparison.CurrentCultureIgnoreCase))
            .Select(x => new GoalCard(x.Goal, x.CompletedTasks, x.TotalTasks, x.Percent, canAddTask))
            .ToList();
        GoalsCards.ItemsSource = cards;
        GoalsEmpty.Visibility = cards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        GoalsCountValue.Text = cards.Count.ToString();
        AverageProgressValue.Text = cards.Count == 0 ? "0%" : $"{cards.Average(x => x.Percent):0.#}%";
        CompletedGoalsValue.Text = cards.Count(x => x.Percent >= 100).ToString();
        OverdueGoalsValue.Text = cards.Count(x => x.Overdue).ToString();
    }

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        if (!CanManage) return;
        await WorkUi.RunUi(this, async () =>
        {
            var employees = await Load(() => _service.GetEmployeesAsync());
            new GoalEditorWindow(_service, _permissions, _session, employees, null, true) { Owner = this }.ShowDialog();
            await RefreshAsync();
        });
    }

    private async void Demo_Click(object sender, RoutedEventArgs e) => await WorkUi.RunUi(this, async () =>
    {
        var added = await Load(() => _service.AddDemoDataAsync(UiText.IsEnglish));
        await RefreshAsync();
        MessageBox.Show(this, added
            ? UiText.T("تمت إضافة خمسة أهداف و25 مهمة لهذا الفرع.", "Added five goals and 25 tasks to this branch.")
            : UiText.T("بيانات العرض موجودة في هذا الفرع.", "This branch already has demo data."),
            UiText.T("بيانات تجريبية", "Demo data"), MessageBoxButton.OK, MessageBoxImage.Information);
    });

    private async void Open_Click(object sender, RoutedEventArgs e)
    {
        // Clicks on the buttons inside the card bubble up to the card: ignore those.
        if (!ReferenceEquals(e.OriginalSource, sender)) return;
        if (sender is not Button { Tag: GoalCard card }) return;
        await OpenGoalAsync(card);
    }

    private void Tasks_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: GoalCard card }) return;
        WindowManager.Show<TasksWindow>(WindowSizeType.LargeRectangle, window => window.ShowForGoal(card.Goal.Id));
    }

    private async void AddTask_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: GoalCard card } || card.Goal.IsArchived ||
            !_permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.Manage)) return;
        await WorkUi.RunUi(this, async () =>
        {
            var goals = await Load(() => _service.GetGoalsAsync());
            var currentGoal = goals.FirstOrDefault(x => x.Goal.Id == card.Goal.Id);
            if (currentGoal == null || currentGoal.Goal.IsArchived) throw new WorkValidationException("InvalidGoal");
            var employees = await Load(() => _service.GetEmployeesAsync());
            var tasks = await Load(() => _service.GetTasksAsync(TaskViewScope.Team));
            new TaskEditorWindow(_service, employees, goals, tasks, null, null, currentGoal.Goal.Id) { Owner = this }.ShowDialog();
            await RefreshAsync();
        });
    }

    private async Task OpenGoalAsync(GoalCard card)
    {
        await WorkUi.RunUi(this, async () =>
        {
            var canEdit = CanManage;
            var employees = canEdit
                ? await Load(() => _service.GetEmployeesAsync())
                : new[] { new EmployeeTaskLookup(card.Goal.OwnerEmployeeId, card.Goal.OwnerEmployee?.FullName ?? "") };
            new GoalEditorWindow(_service, _permissions, _session, employees, card.Goal, canEdit) { Owner = this }.ShowDialog();
            await RefreshAsync();
        });
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await WorkUi.RunUi(this, RefreshAsync);
    private void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loaded) ApplyFilter();
    }
    private void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loaded) ApplyFilter();
    }
}
