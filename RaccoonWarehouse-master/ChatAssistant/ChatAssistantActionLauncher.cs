using RaccoonWarehouse.Application.Service.ChatAssistant;
using RaccoonWarehouse.Navigation;
using RaccoonWarehouse.Navigation.Modules;
using System.Windows;

namespace RaccoonWarehouse.ChatAssistant;

// Opens the screen behind an answer's "Open screen" button. Shared by the docked panel and the window.
public sealed class ChatAssistantActionLauncher
{
    private readonly DashboardActionRegistry _dashboardActions;
    private readonly IWindowNavigationService _windowNavigation;
    private readonly ChatAssistantPermissionGuard _guard;

    public ChatAssistantActionLauncher(DashboardActionRegistry dashboardActions, IWindowNavigationService windowNavigation, ChatAssistantPermissionGuard guard)
    {
        _dashboardActions = dashboardActions;
        _windowNavigation = windowNavigation;
        _guard = guard;
    }

    public async Task OpenAsync(string? actionKey)
    {
        if (string.IsNullOrWhiteSpace(actionKey)) return;
        // Checked again on click: permissions may have changed since the answer was shown.
        if (!_guard.CanOpen(actionKey))
        {
            MessageBox.Show(Helpers.Localization.UiText.T("ليس لديك صلاحية لفتح هذه الشاشة.", "You do not have permission to open this screen."), Helpers.Localization.UiText.T("تنبيه", "Notice"));
            return;
        }
        try
        {
            if (_dashboardActions.CanHandle(actionKey))
            {
                await _dashboardActions.ExecuteAsync(actionKey, new DashboardActionContext
                {
                    OpenReportWindow = openAction => openAction(),
                    RefreshAccountingNavigationAsync = () => Task.CompletedTask
                });
            }
            else if (_windowNavigation.CanShow(actionKey))
            {
                _windowNavigation.Show(actionKey, WindowSizeType.LargeRectangle);
            }
            else
            {
                throw new InvalidOperationException($"No navigation target is registered for '{actionKey}'.");
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"{Helpers.Localization.UiText.T("تعذر فتح النافذة", "Could not open the window")}: {ex.Message}", Helpers.Localization.UiText.T("خطأ", "Error"));
        }
    }
}
