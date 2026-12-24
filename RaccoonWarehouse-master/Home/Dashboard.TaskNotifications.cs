using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Notifications;
using RaccoonWarehouse.Core.GoalsTasks;
using RaccoonWarehouse.Core.Modules;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.GoalsTasks;
using RaccoonWarehouse.Domain.Notifications;
using RaccoonWarehouse.GoalsTasks;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using RaccoonWarehouse.Notifications;

namespace RaccoonWarehouse
{
    /// <summary>Stored notifications (tasks, goals, purchasing, checks): the bell with the unread ones and a pop-up for the new ones, checked every minute.</summary>
    public partial class Dashboard
    {
        // Recurring tasks and due reminders are not created (and not sent to phones) in the middle of the night.
        private const int DailyRemindersFromHour = 8;

        // Newest notification shown since this sign-in; earlier ones are in NotificationHistory.
        private int _taskNoticesShown;
        private int _userNoticesShown;

        private static readonly TimeSpan DocumentNoticesInterval = TimeSpan.FromMinutes(2);
        private DateTime _documentNoticesCheckedAt;

        // The current user's tasks can be read: the permission is there and the account has an employee record.
        private bool _followsTasks;

        private readonly DispatcherTimer _taskNoticesTimer = new() { Interval = TimeSpan.FromMinutes(1) };
        private IServiceScope? _taskNoticesScope;
        private bool _taskNoticesLoading;

        private async Task StartTaskNotificationsAsync()
        {
            if (_taskNoticesScope != null)
                return;

            _taskNoticesScope = ((App)System.Windows.Application.Current).ServiceProvider.CreateScope();
            TaskBellButton.ToolTip = UiText.T("الإشعارات", "Notifications");
            TaskNoticesTitle.Text = UiText.T("الإشعارات", "Notifications");
            TaskNoticesReadAll.Content = UiText.T("تحديد الكل كمقروء", "Mark all as read");
            TaskNoticesEmpty.Text = UiText.T("لا توجد إشعارات غير مقروءة.", "There are no unread notifications.");
            _taskNoticesTimer.Tick += TaskNotices_Refresh;
            _taskNoticesTimer.Start();
            await RefreshTaskNotificationsAsync();
        }

        private void StopTaskNotifications()
        {
            _taskNoticesTimer.Stop();
            _taskNoticesTimer.Tick -= TaskNotices_Refresh;
            _taskNoticesScope?.Dispose();
        }

        private async void TaskNotices_Refresh(object? sender, EventArgs e) => await RefreshTaskNotificationsAsync();

        private async Task RefreshTaskNotificationsAsync()
        {
            if (_taskNoticesLoading || _taskNoticesScope == null)
                return;

            _taskNoticesLoading = true;
            try
            {
                var services = _taskNoticesScope.ServiceProvider;
                var permissions = services.GetRequiredService<IPermissionService>();
                var userNotices = services.GetRequiredService<IUserNotificationService>();
                var worksWithTasks = services.GetRequiredService<IModuleStateStore>().IsEnabled("GoalsTasks")
                    && permissions.HasPermission("GoalsTasks", PermissionLevel.View)
                    && (permissions.HasPermission("GoalsTasks.MyTasks", PermissionLevel.View) || permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.View));
                if (_userSession.CurrentUserId is not int userId || !(worksWithTasks || userNotices.CanFollow))
                {
                    TaskBellButton.Visibility = Visibility.Collapsed;
                    return;
                }

                if (DateTime.Now.Hour >= DailyRemindersFromHour)
                {
                    var routines = services.GetRequiredService<IWorkRoutineService>();
                    await routines.EnsureDailyAsync();
                    await routines.EnsureGoalAlertsAsync();
                }

                var tasks = worksWithTasks ? await LoadTaskNoticesAsync(services) : null;
                _followsTasks = tasks != null;
                if (tasks == null && !userNotices.CanFollow)
                {
                    // This user has no employee record and follows nothing else.
                    TaskBellButton.Visibility = Visibility.Collapsed;
                    _taskNoticesTimer.Stop();
                    return;
                }
                if (DateTime.UtcNow - _documentNoticesCheckedAt >= DocumentNoticesInterval)
                {
                    _documentNoticesCheckedAt = DateTime.UtcNow;
                    await services.GetRequiredService<IDocumentNotificationService>().SyncAsync(includeChecks: !UsesEmployeeWorkspace);
                }
                // The employee workspace does not have the checks screen.
                var others = (await userNotices.GetUnreadAsync())
                    .Where(x => !UsesEmployeeWorkspace || x.Category != NotificationCategories.Checks)
                    .Select(x => new BellNotice(x.Category, x.Id, x.EntityId, x.Message,
                        x.Message == ChecksDueMessage ? UiText.T("عدد الشيكات: {0}", "Checks: {0}").Replace("{0}", x.Title) : x.Title, x.CreatedDate)).ToList();
                if (_userSession.CurrentUserId != userId)
                    return;

                ShowTaskNotices((tasks ?? new()).Concat(others).OrderByDescending(x => x.CreatedDate).ToList());
                var fresh = TakeFresh(NotificationHistory.Key(services, "Tasks", userId), tasks ?? new(), ref _taskNoticesShown);
                fresh.AddRange(TakeFresh(NotificationHistory.Key(services, "Shared", userId), others, ref _userNoticesShown));
                // The daily check reminder has its own pop-up.
                fresh.RemoveAll(x => x.Message == ChecksDueMessage || !(x.Category is TasksCategory or NotificationCategories.Goals
                    ? NotificationPreferences.Current.TaskAlerts
                    : NotificationPreferences.Current.DocumentAlerts));
                if (fresh.Count > 0)
                    await PublishTaskNoticesAsync(userId, fresh);
            }
            catch (Exception ex)
            {
                // A notification must never interrupt the work; the next minute tries again.
                System.Diagnostics.Trace.TraceWarning($"Task notifications failed: {ex.Message}");
            }
            finally
            {
                _taskNoticesLoading = false;
            }
        }

        // Null when this user has no employee record.
        private static async Task<List<BellNotice>?> LoadTaskNoticesAsync(IServiceProvider services)
        {
            try
            {
                return (await services.GetRequiredService<IGoalsTasksService>().GetNotificationsAsync())
                    .Select(x => new BellNotice(TasksCategory, x.Id, x.TaskId, x.Message, x.TaskTitle, x.CreatedDate)).ToList();
            }
            catch (WorkValidationException)
            {
                return null;
            }
        }

        // Unread ones pop up again at every sign-in only when the notification settings ask for it; the bell always lists them.
        // The notices of one table, newest first.
        private static List<BellNotice> TakeFresh(string historyKey, List<BellNotice> notices, ref int shownNow)
        {
            var shown = shownNow;
            if (!NotificationPreferences.Current.RepeatOnSignIn && int.TryParse(NotificationHistory.Get(historyKey), out var earlier))
                shown = Math.Max(shown, earlier);
            var fresh = notices.Where(x => x.Id > shown).ToList();
            if (fresh.Count == 0)
                return fresh;

            shownNow = fresh[0].Id;
            NotificationHistory.Set(historyKey, shownNow.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return fresh;
        }

        // Several at once (after signing in, for example) come as one pop-up that opens the bell.
        private Task PublishTaskNoticesAsync(int userId, IReadOnlyList<BellNotice> fresh)
        {
            var single = fresh.Count == 1 ? fresh[0] : null;
            return _notificationService.PublishAsync(new AppNotificationDto
            {
                Title = single != null ? WorkUi.Message(single.Message) : UiText.T("الإشعارات", "Notifications"),
                Message = single != null
                    ? single.Title
                    : UiText.T("إشعارات غير مقروءة: {0}", "Unread notifications: {0}").Replace("{0}", CountText(fresh.Count)),
                Category = TasksCategory,
                Severity = single?.Message switch
                {
                    "TaskOverdue" or "TaskLate" or "TaskBlocked" or "TaskDueToday" or "GoalBehind" or "GoalEnded"
                        or "PurchaseRequestRejected" or "PurchaseOrderRejected" or "PurchaseOrderCancelled" or "GoodsReceivedIssues" or "CheckBounced" => NotificationSeverity.Warning,
                    "TaskApproved" or "TaskCompleted" or "GoalAchieved" or "PurchaseRequestApproved" or "PurchaseOrderApproved" or "GoodsReceived" => NotificationSeverity.Success,
                    _ => NotificationSeverity.Info
                },
                RecipientUserId = userId,
                AutoClose = true,
                OnClick = single != null ? () => OpenNotice(single.Category, single.Message, single.EntityId) : OpenTaskBell
            });
        }

        private void ShowTaskNotices(IReadOnlyList<BellNotice> notices)
        {
            TaskBellButton.Visibility = Visibility.Visible;
            TaskBellCount.Text = CountText(notices.Count);
            TaskBellBadge.Visibility = notices.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            TaskNoticesReadAll.Visibility = TaskBellBadge.Visibility;
            TaskNoticesEmpty.Visibility = notices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            TaskNoticesList.ItemsSource = notices.Take(30).Select(x => new TaskNoticeRow(x.Category, x.Message, x.EntityId, WorkUi.Message(x.Message), x.Title,
                x.CreatedDate.ToLocalTime().ToString("dd/MM/yyyy hh:mm tt", System.Globalization.CultureInfo.InvariantCulture))).ToList();
        }

        private static string CountText(int count) => count > 99 ? "99+" : count.ToString();

        private void TaskBell_Click(object sender, RoutedEventArgs e) => TaskNoticesPopup.IsOpen = true;

        private void OpenTaskBell()
        {
            if (WindowState == WindowState.Minimized)
                SystemCommands.RestoreWindow(this);
            Activate();
            TaskNoticesPopup.IsOpen = true;
        }

        private void TaskNotice_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: TaskNoticeRow row })
                return;

            TaskNoticesPopup.IsOpen = false;
            OpenNotice(row.Category, row.Message, row.EntityId);
        }

        private async void OpenNotice(string category, string message, int entityId)
        {
            if (_taskNoticesScope == null)
                return;

            // Over the screen the user is working in, not behind it.
            var owner = System.Windows.Application.Current.Windows.OfType<Window>()
                .FirstOrDefault(x => x.IsActive && x is not NotificationToastWindow) ?? this;
            if (owner.WindowState == WindowState.Minimized)
                SystemCommands.RestoreWindow(owner);

            var services = _taskNoticesScope.ServiceProvider;
            var service = services.GetRequiredService<IGoalsTasksService>();
            var permissions = services.GetRequiredService<IPermissionService>();
            var userNotices = services.GetRequiredService<IUserNotificationService>();
            await WorkUi.RunUi(owner, () => category switch
            {
                TasksCategory => TaskOpener.OpenNotifiedAsync(owner, service, permissions, _userSession, entityId),
                NotificationCategories.Goals => TaskOpener.OpenNotifiedGoalAsync(owner, service, permissions, _userSession, userNotices, entityId),
                _ => OpenDocumentNoticeAsync(owner, userNotices, category, message, entityId)
            });
            await RefreshTaskNotificationsAsync();
        }

        private async Task OpenDocumentNoticeAsync(Window owner, IUserNotificationService userNotices, string category, string message, int entityId)
        {
            await WorkUi.BusyAction(owner, () => userNotices.MarkReadAsync(category, entityId));
            switch (category)
            {
                case NotificationCategories.PurchaseRequests when message == DocumentNotificationService.RequestSubmitted:
                    WindowManager.ShowDialog<PurchaseRequests.PurchaseRequestApprovalWindow>(WindowSizeType.LargeRectangle, window => window.InitializeForApproval(entityId));
                    break;
                case NotificationCategories.PurchaseRequests:
                    WindowManager.ShowDialog<PurchaseRequests.PurchaseRequestDetailsWindow>(WindowSizeType.LargeRectangle, window => window.Initialize(entityId));
                    break;
                case NotificationCategories.PurchaseOrders:
                    WindowManager.Show<PurchaseOrders.PurchaseOrdersWindow>(WindowSizeType.LargeRectangle, window => window.SelectOrder(entityId));
                    break;
                case NotificationCategories.Checks:
                    var checkIds = message == ChecksDueMessage ? _checkReminderIds : new[] { entityId };
                    WindowManager.Show<ChecksDashboard>(WindowSizeType.LargeRectangle, window => window.ShowOnly(checkIds));
                    break;
            }
        }

        private async void TaskNoticesReadAll_Click(object sender, RoutedEventArgs e)
        {
            if (_taskNoticesScope == null)
                return;

            TaskNoticesPopup.IsOpen = false;
            var services = _taskNoticesScope.ServiceProvider;
            await WorkUi.RunUi(this, () => WorkUi.BusyAction(this, async () =>
            {
                if (_followsTasks)
                    await services.GetRequiredService<IGoalsTasksService>().MarkNotificationsReadAsync(null);
                await services.GetRequiredService<IUserNotificationService>().MarkReadAsync();
            }));
            await RefreshTaskNotificationsAsync();
        }

        private const string TasksCategory = "Tasks";

        // One unread notification from either table; Id is unique inside its own table only.
        private sealed record BellNotice(string Category, int Id, int EntityId, string Message, string Title, DateTime CreatedDate);
        private sealed record TaskNoticeRow(string Category, string Message, int EntityId, string Title, string Detail, string Time);
    }
}
