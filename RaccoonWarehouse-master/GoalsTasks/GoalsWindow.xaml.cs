using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Core.GoalsTasks;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.GoalsTasks;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.GoalsTasks;

public partial class GoalsWindow : Window
{
    private readonly IGoalsTasksService _service;
    private readonly IPermissionService _permissions;
    private bool _loaded;

    private sealed record GoalFilter(bool? Archived, string Label);
    private sealed record GoalCard(WorkGoal Goal, int CompletedTasks, int TotalTasks, decimal Percent)
    {
        public string Title => Goal.Title;
        public string Description => string.IsNullOrWhiteSpace(Goal.Description) ? UiText.T("لا يوجد وصف", "No description") : Goal.Description;
        public string Priority => WorkUi.Priority(Goal.Priority);
        public string Progress => $"{Percent:0.#}%";
        public string Completed => $"{CompletedTasks} / {TotalTasks}";
        public string DueDate => Goal.DueDate.HasValue ? UiText.T($"الاستحقاق: {Goal.DueDate.Value:d}", $"Due: {Goal.DueDate.Value:d}") : UiText.T("بدون موعد", "No due date");
    }

    public GoalsWindow(IGoalsTasksService service, IPermissionService permissions, IUserSession session)
    {
        _service = service;
        _permissions = permissions;
        InitializeComponent();
        WorkUi.ForwardMouseWheel(GoalsCards, GoalsScrollViewer);
        DemoButton.Visibility = permissions.HasPermission("GoalsTasks.Goals", PermissionLevel.Manage)
            && permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.Manage)
            && permissions.HasPermission("Employees.EmployeeProfiles", PermissionLevel.Manage)
            ? Visibility.Visible : Visibility.Collapsed;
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
        Loaded += async (_, _) => { _loaded = true; await WorkUi.Run(this, RefreshAsync); };
    }

    private bool CanManage => _permissions.HasPermission("GoalsTasks.Goals", PermissionLevel.Manage);

    private async Task RefreshAsync()
    {
        var filter = ArchiveFilter.SelectedItem as GoalFilter;
        var goals = await _service.GetGoalsAsync();
        var cards = goals
            .Where(x => !filter.Archived.HasValue || x.Goal.IsArchived == filter.Archived.Value)
            .Where(x => string.IsNullOrWhiteSpace(Search.Text) || x.Goal.Title.Contains(Search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase))
            .Select(x => new GoalCard(x.Goal, x.CompletedTasks, x.TotalTasks, x.Percent))
            .ToList();
        GoalsCards.ItemsSource = cards;
    }

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        if (!CanManage) return;
        await WorkUi.Run(this, async () =>
        {
            var employees = await _service.GetEmployeesAsync();
            new GoalEditorWindow(_service, _permissions, employees, null, true) { Owner = this }.ShowDialog();
            await RefreshAsync();
        });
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

    private async void Open_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: GoalCard card }) return;
        await OpenGoalAsync(card);
    }

    private async void Tasks_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: GoalCard card }) return;
        WindowManager.Show<TasksWindow>(WindowSizeType.LargeRectangle, window => window.ShowForGoal(card.Goal.Id));
    }

    private async Task OpenGoalAsync(GoalCard card)
    {
        await WorkUi.Run(this, async () =>
        {
            var canEdit = CanManage;
            var employees = canEdit
                ? await _service.GetEmployeesAsync()
                : new[] { new EmployeeTaskLookup(card.Goal.OwnerEmployeeId, card.Goal.OwnerEmployee?.FullName ?? "") };
            new GoalEditorWindow(_service, _permissions, employees, card.Goal, canEdit) { Owner = this }.ShowDialog();
            await RefreshAsync();
        });
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await WorkUi.Run(this, RefreshAsync);
    private async void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loaded) await WorkUi.Run(this, RefreshAsync);
    }
    private async void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loaded) await WorkUi.Run(this, RefreshAsync);
    }
}
