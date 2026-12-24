using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Checks;
using RaccoonWarehouse.Application.Service.Notifications;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Notifications;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using RaccoonWarehouse.Notifications;

namespace RaccoonWarehouse
{
    /// <summary>Check reminders: sidebar badge (hourly refresh) and one notification per user per day,
    /// using the days and time chosen in the accounting settings.</summary>
    public partial class Dashboard
    {
        private const string ChecksPermissionArea = "Accounting.FinancialTransactions";

        // Since this sign-in; earlier ones are in NotificationHistory.
        private DateTime? _checkReminderShownOn;

        // The daily reminder in the bell: one row per day that belongs to no single check (EntityId 0).
        private const string ChecksDueMessage = "ChecksDue";
        private IReadOnlyList<int> _checkReminderIds = Array.Empty<int>();

        private static readonly TimeSpan CheckRemindersInterval = TimeSpan.FromHours(1);
        private readonly DispatcherTimer _checkRemindersTimer = new() { Interval = CheckRemindersInterval };
        private readonly ICheckReminderService _checkReminders =
            ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<ICheckReminderService>();
        private bool _checkRemindersStarted;
        private bool _checkRemindersLoading;

        private async Task StartCheckRemindersAsync()
        {
            if (_checkRemindersStarted)
                return;

            _checkRemindersStarted = true;
            _checkRemindersTimer.Tick += CheckReminders_Refresh;
            ChecksDashboard.ChecksChanged += CheckReminders_Refresh;
            _checkReminders.SettingsChanged += CheckReminders_Refresh;
            _checkRemindersTimer.Start();
            await RefreshCheckRemindersAsync();
        }

        private void StopCheckReminders()
        {
            _checkRemindersTimer.Stop();
            _checkRemindersTimer.Tick -= CheckReminders_Refresh;
            ChecksDashboard.ChecksChanged -= CheckReminders_Refresh;
            _checkReminders.SettingsChanged -= CheckReminders_Refresh;
        }

        private async void CheckReminders_Refresh(object? sender, EventArgs e) => await RefreshCheckRemindersAsync();

        private async Task RefreshCheckRemindersAsync()
        {
            if (_checkRemindersLoading)
                return;

            _checkRemindersLoading = true;
            var nextRefresh = CheckRemindersInterval;
            try
            {
                var services = ((App)System.Windows.Application.Current).ServiceProvider;
                var user = _userSession.CurrentUser;
                if (user == null
                    || !services.GetRequiredService<IPermissionService>().HasPermission(ChecksPermissionArea, PermissionLevel.View))
                {
                    UpdateChecksBadge(0);
                    return;
                }

                var today = DateTime.Today;
                var summary = await _checkReminders.GetSummaryAsync(today);
                UpdateChecksBadge(summary.CheckIds.Count);
                _checkReminderIds = summary.CheckIds;
                var userNotices = services.GetRequiredService<IUserNotificationService>();
                if (summary.CheckIds.Count == 0)
                    await userNotices.MarkReadAsync(NotificationCategories.Checks, 0);

                // Once a day, or at every sign-in when the notification settings ask for it.
                var historyKey = NotificationHistory.Key(services, "Checks", user.Id);
                var day = today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                if (summary.CheckIds.Count == 0
                    || _checkReminderShownOn == today
                    || (!NotificationPreferences.Current.RepeatOnSignIn && NotificationHistory.Get(historyKey) == day))
                    return;

                // Before the chosen time only the badge shows; come back exactly when the time arrives.
                if (summary.Settings.ShowAt is TimeSpan showAt && DateTime.Now < today + showAt)
                {
                    var wait = today + showAt - DateTime.Now + TimeSpan.FromSeconds(1);
                    if (wait < nextRefresh)
                        nextRefresh = wait;
                    return;
                }

                await userNotices.AddOwnAsync(NotificationCategories.Checks, ChecksDueMessage,
                    summary.CheckIds.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), 0, $"checks:{day}");
                var delivered = await _notificationService.PublishAsync(new AppNotificationDto
                {
                    Title = UiText.T("شيكات تحتاج متابعة", "Checks need attention"),
                    Message = BuildCheckReminderText(summary),
                    Category = "ChecksDue",
                    Severity = summary.IssuedOverdue.Count + summary.IssuedToday.Count > 0
                        ? NotificationSeverity.Error
                        : NotificationSeverity.Warning,
                    RecipientUserId = user.Id,
                    OnClick = () => OpenNotice(NotificationCategories.Checks, ChecksDueMessage, 0)
                });

                if (delivered)
                {
                    _checkReminderShownOn = today;
                    NotificationHistory.Set(historyKey, day);
                }
            }
            catch (Exception ex)
            {
                // A reminder must never interrupt the work; the next refresh tries again.
                System.Diagnostics.Trace.TraceWarning($"Check reminders failed: {ex.Message}");
            }
            finally
            {
                _checkRemindersLoading = false;
                _checkRemindersTimer.Interval = nextRefresh;
            }
        }

        private void UpdateChecksBadge(int count)
        {
            ChecksBadgeText.Text = count > 99 ? "99+" : count.ToString();
            ChecksBadgeBorder.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private static string BuildCheckReminderText(CheckReminderSummary summary)
        {
            var lines = new List<string>();
            void Add(CheckReminderTotal total, string arabic, string english)
            {
                if (total.Count > 0)
                    lines.Add($"{UiText.T(arabic, english)}: {total.Count} ({total.Amount:N3})");
            }

            Add(summary.IssuedOverdue, "صادرة تجاوزت الاستحقاق", "Issued, past due");
            Add(summary.IssuedToday, "صادرة تستحق اليوم", "Issued, due today");
            Add(summary.IssuedSoon,
                $"صادرة تستحق خلال {CheckHelpTexts.Days(summary.Settings.IssuedDays)}",
                $"Issued, due within {CheckHelpTexts.Days(summary.Settings.IssuedDays)}");
            Add(summary.ReceivedOverdue, "واردة تأخر إيداعها", "Received, deposit overdue");
            Add(summary.ReceivedToday, "واردة للإيداع اليوم", "Received, deposit today");
            Add(summary.ReceivedSoon,
                $"واردة للإيداع خلال {CheckHelpTexts.Days(summary.Settings.ReceivedDays)}",
                $"Received, deposit within {CheckHelpTexts.Days(summary.Settings.ReceivedDays)}");
            Add(summary.LateDeposits,
                $"مودعة منذ {CheckHelpTexts.Days(summary.Settings.LateDepositDays)} أو أكثر دون تصفية",
                $"Deposited {CheckHelpTexts.Days(summary.Settings.LateDepositDays)} ago or more, not cleared");
            return string.Join(Environment.NewLine, lines);
        }
    }
}
