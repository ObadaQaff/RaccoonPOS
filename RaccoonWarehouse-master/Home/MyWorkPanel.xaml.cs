using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Core.Modules;
using RaccoonWarehouse.Core.GoalsTasks;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.GoalsTasks;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.GoalsTasks;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse;

public partial class MyWorkPanel : UserControl
{
    private sealed record FocusItem(string Title, string StatusText, string DueText);
    private readonly IGoalsTasksService _service;
    private readonly IPermissionService _permissions;
    private bool _loaded;
    private readonly ManagerWorkspacePanel? _managerWorkspace;

    public MyWorkPanel(IGoalsTasksService service, IPermissionService permissions, IUserSession session, IModuleStateStore modules, Microsoft.Extensions.DependencyInjection.IServiceScopeFactory scopes)
    {
        _service = service;
        _permissions = permissions;
        InitializeComponent();
        if (session.CurrentRole is UserRole.Manager or UserRole.Admin)
        {
            _managerWorkspace = new ManagerWorkspacePanel(service, permissions, modules, session, scopes);
            Content = _managerWorkspace;
        }
        else ApplyText();
        Loaded += async (_, _) =>
        {
            if (_loaded) return;
            _loaded = true;
            await RefreshAsync();
        };
    }

    private void ApplyText()
    {
        TitleText.Text = UiText.T("مساحة عملي", "My Work");
        SubtitleText.Text = UiText.T("ملخص سريع للمهام والتنبيهات الخاصة بك.", "A quick summary of your tasks and notifications.");
        RefreshButton.Content = UiText.T("تحديث", "Refresh");
        LoadingText.Text = UiText.T("جارٍ تحميل المهام...", "Loading work items...");
        OverdueLabel.Text = UiText.T("مهام متأخرة", "Overdue tasks");
        TodayLabel.Text = UiText.T("تستحق اليوم", "Due today");
        InProgressLabel.Text = UiText.T("قيد التنفيذ", "In progress");
        NotificationsLabel.Text = UiText.T("تنبيهات غير مقروءة", "Unread notifications");
        ActionsTitle.Text = UiText.T("إجراءات سريعة", "Quick actions");
        TasksActionButton.Content = UiText.T("فتح مهامي", "Open my tasks");
        GoalsActionButton.Content = UiText.T("فتح الأهداف", "Open goals");
        EmptyText.Text = UiText.T("لا توجد مهام أو تنبيهات تحتاج إلى انتباهك حالياً.", "There are no tasks or notifications requiring your attention.");
        RetryButton.Content = UiText.T("إعادة المحاولة", "Retry");
        ProgressTitle.Text = UiText.T("تقدم المهام", "Task progress");
        FocusTitle.Text = UiText.T("تركيزي اليوم", "Today’s focus");
    }

    public async Task RefreshAsync()
    {
        if (_managerWorkspace != null)
        {
            await _managerWorkspace.RefreshAsync();
            return;
        }
        if (!_permissions.HasPermission("GoalsTasks.MyTasks", PermissionLevel.View))
        {
            ContentPanel.Visibility = Visibility.Visible;
            EmptyPanel.Visibility = Visibility.Visible;
            OverdueCount.Text = TodayCount.Text = InProgressCount.Text = NotificationsCount.Text = "—";
            EmptyText.Text = UiText.T("لا تملك صلاحية عرض المهام.", "You do not have permission to view tasks.");
            return;
        }

        LoadingPanel.Visibility = Visibility.Visible;
        ContentPanel.Visibility = Visibility.Collapsed;
        ErrorPanel.Visibility = Visibility.Collapsed;

        try
        {
            var tasks = await _service.GetTasksAsync(true);
            var notifications = await _service.GetNotificationsAsync();
            var openTasks = tasks.Where(x => x.Status is not (WorkStatus.Done or WorkStatus.Cancelled)).ToList();
            var measurableTasks = tasks.Where(x => x.Status != WorkStatus.Cancelled).ToList();
            var completedTasks = measurableTasks.Count(x => x.Status == WorkStatus.Done);
            var completion = measurableTasks.Count == 0 ? 0 : completedTasks * 100d / measurableTasks.Count;
            CompletionBar.Value = completion;
            CompletionText.Text = UiText.T("{0}% مكتمل", "{0}% complete").Replace("{0}", completion.ToString("0.#"));

            OverdueCount.Text = openTasks.Count(x => x.DueDate?.Date < DateTime.Today).ToString();
            TodayCount.Text = openTasks.Count(x => x.DueDate?.Date == DateTime.Today).ToString();
            InProgressCount.Text = openTasks.Count(x => x.Status == WorkStatus.InProgress).ToString();
            NotificationsCount.Text = notifications.Count.ToString();

            FocusList.ItemsSource = openTasks
                .OrderBy(x => x.DueDate.HasValue ? (x.DueDate.Value.Date < DateTime.Today ? 0 : 1) : 2)
                .ThenBy(x => x.DueDate)
                .ThenByDescending(x => x.Priority)
                .Take(5)
                .Select(x => new FocusItem(
                    x.Title,
                    WorkUi.Status(x.Status),
                    x.DueDate.HasValue
                        ? UiText.T("الاستحقاق: {0}", "Due: {0}").Replace("{0}", x.DueDate.Value.ToShortDateString())
                        : UiText.T("بدون موعد", "No due date")))
                .ToList();

            EmptyPanel.Visibility = openTasks.Count == 0 && notifications.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ContentPanel.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            ErrorText.Text = UiText.T("تعذر تحميل ملخص المهام. حاول مرة أخرى.", "Could not load the task summary. Please try again.");
            ErrorPanel.Visibility = Visibility.Visible;
            System.Diagnostics.Debug.WriteLine(ex);
        }
        finally
        {
            LoadingPanel.Visibility = Visibility.Collapsed;
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private void OpenTasks_Click(object sender, RoutedEventArgs e)
    {
        if (_permissions.HasPermission("GoalsTasks.MyTasks", PermissionLevel.View))
            WindowManager.Show<TasksWindow>(WindowSizeType.LargeRectangle, window => window.ShowForView("GoalsTasks.MyTasks"));
    }

    private void OpenGoals_Click(object sender, RoutedEventArgs e)
    {
        if (_permissions.HasPermission("GoalsTasks.Goals", PermissionLevel.View))
            WindowManager.Show<GoalsWindow>(WindowSizeType.LargeRectangle);
    }
}
