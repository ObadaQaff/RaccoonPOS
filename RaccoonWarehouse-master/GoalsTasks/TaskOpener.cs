using RaccoonWarehouse.Application.Service.Notifications;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Core.GoalsTasks;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.GoalsTasks;
using RaccoonWarehouse.Domain.Notifications;
using System.Windows;

namespace RaccoonWarehouse.GoalsTasks;

/// <summary>Opens a task or a goal from a notification, from any screen.</summary>
internal static class TaskOpener
{
    // The notifications of a task are read once its details were opened.
    public static async Task OpenNotifiedAsync(Window owner, IGoalsTasksService service, IPermissionService permissions, IUserSession session, int taskId)
    {
        var task = await WorkUi.Busy(owner, () => service.GetTaskAsync(taskId));
        new TaskDetailsWindow(service, permissions, session, task, (edited, parent) => EditAsync(owner, service, permissions, edited, parent)) { Owner = owner }.ShowDialog();
        await WorkUi.BusyAction(owner, () => service.MarkNotificationsReadAsync(taskId));
    }

    // Read first: a goal that is no longer there must not stay in the bell.
    public static async Task OpenNotifiedGoalAsync(Window owner, IGoalsTasksService service, IPermissionService permissions, IUserSession session,
        IUserNotificationService notifications, int goalId)
    {
        await WorkUi.BusyAction(owner, () => notifications.MarkReadAsync(NotificationCategories.Goals, goalId));
        var goal = (await WorkUi.Busy(owner, () => service.GetGoalsAsync())).FirstOrDefault(x => x.Goal.Id == goalId)?.Goal
            ?? throw new WorkValidationException("NotFound");
        var canEdit = permissions.HasPermission("GoalsTasks.Goals", PermissionLevel.Manage);
        var employees = canEdit
            ? await WorkUi.Busy(owner, () => service.GetEmployeesAsync())
            : new[] { new EmployeeTaskLookup(goal.OwnerEmployeeId, goal.OwnerEmployee?.FullName ?? "") };
        new GoalEditorWindow(service, permissions, session, employees, goal, canEdit) { Owner = owner }.ShowDialog();
    }

    public static async Task EditAsync(Window owner, IGoalsTasksService service, IPermissionService permissions, WorkTask? task, WorkTask? parent)
    {
        var employees = await service.GetEmployeesAsync();
        var goals = permissions.HasPermission("GoalsTasks.Goals", PermissionLevel.View) ? await service.GetGoalsAsync() : Array.Empty<GoalProgress>();
        var tasks = await service.GetTasksAsync(false);
        new TaskEditorWindow(service, employees, goals, tasks, task, parent) { Owner = owner }.ShowDialog();
    }
}
