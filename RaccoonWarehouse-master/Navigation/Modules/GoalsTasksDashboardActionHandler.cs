using RaccoonWarehouse.Core.Modules;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.GoalsTasks;
using RaccoonWarehouse.Helpers.Localization;
using System.Windows;

namespace RaccoonWarehouse.Navigation.Modules;

public sealed class GoalsTasksDashboardActionHandler(IModuleStateStore modules, IPermissionService permissions) : IDashboardActionHandler
{
    public bool CanHandle(string key) => key is "GoalsTasks.Goals" or "GoalsTasks.TeamTasks" or "GoalsTasks.MyTasks" or "Settings.GoalsTasks";
    public Task ExecuteAsync(string key, DashboardActionContext context)
    {
        if (key == "Settings.GoalsTasks")
        {
            if (!permissions.HasPermission("Settings.ModuleManagement", PermissionLevel.Admin)) throw new UnauthorizedAccessException();
            WindowManager.ShowDialog<GoalsTasksSettingsWindow>(WindowSizeType.SmallSquare);
            return context.RefreshEmployeesNavigationAsync();
        }
        if (!modules.IsEnabled(GoalsTasksDashboardModule.Key) || !permissions.HasPermission(key, PermissionLevel.View))
        {
            MessageBox.Show(UiText.T("تم رفض الوصول.", "Access was denied."));
            return Task.CompletedTask;
        }
        if (key == "GoalsTasks.Goals")
            WindowManager.Show<GoalsWindow>(WindowSizeType.LargeRectangle);
        else
            WindowManager.Show<TasksWindow>(WindowSizeType.LargeRectangle, window => window.ShowForView(key));
        return Task.CompletedTask;
    }
}
