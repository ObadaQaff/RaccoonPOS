using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.GoalsTasks;
using RaccoonWarehouse.Domain.Notifications;
using RaccoonWarehouse.Domain.Permissions;

namespace RaccoonWarehouse.Application.Service.GoalsTasks;

// Notifications of the goal owners: new goal, 50%, 100%, behind the plan and ended before it was reached.
public sealed partial class GoalsTasksService
{
    private static readonly TimeSpan GoalAlertsInterval = TimeSpan.FromMinutes(30);
    private static DateTime _goalAlertsCheckedAt = DateTime.MinValue;

    public async Task EnsureGoalAlertsAsync(CancellationToken ct = default)
    {
        if (DateTime.UtcNow - _goalAlertsCheckedAt < GoalAlertsInterval || !session.IsLoggedIn || !modules.IsEnabled(Area)) return;
        if (!await DailyLock.WaitAsync(0, ct)) return;
        try { await GoalAlertsAsync(DateTime.Today, ct); }
        catch (Exception) when (!ct.IsCancellationRequested) { }
        finally { DailyLock.Release(); }
    }

    // A goal that has just moved is checked at the next minute, not after half an hour.
    private static void GoalMoved() => _goalAlertsCheckedAt = DateTime.MinValue;

    private async Task GoalAlertsAsync(DateTime today, CancellationToken ct)
    {
        _goalAlertsCheckedAt = DateTime.UtcNow;
        using var scope = scopes.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        // Goals that ended long ago stay silent, so they do not all arrive on the first day.
        var oldest = today.AddDays(-7);
        var goals = await db.Set<WorkGoal>().AsNoTracking().Where(x => !x.IsArchived && (x.DueDate == null || x.DueDate >= oldest)).ToListAsync(ct);
        if (goals.Count == 0) return;
        var alerts = (await ProgressAsync(db, goals, ct))
            .SelectMany(x => GoalAlertRules.For(x.Goal, x.Percent, today).Select(a => (x.Goal, a.Message, a.Key))).ToList();
        if (alerts.Count == 0) return;

        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        await LockRemindersAsync(db, ct);
        var ids = alerts.Select(x => x.Goal.Id).Distinct().ToList();
        var sent = await db.Set<UserNotification>().AsNoTracking().Where(x => x.Category == NotificationCategories.Goals && ids.Contains(x.EntityId))
            .Select(x => new { x.RecipientUserId, x.EntityId, x.EventKey, x.Message, x.CreatedDate }).ToListAsync(ct);
        var owners = await GoalOwnersAsync(db, ids, ct);
        var behindSince = today.AddDays(1 - GoalAlertRules.BehindEveryDays).ToUniversalTime();
        foreach (var (goal, message, key) in alerts)
            foreach (var userId in owners[goal.Id])
            {
                if (sent.Any(x => x.RecipientUserId == userId && (x.EventKey == key
                    || (message == "GoalBehind" && x.Message == message && x.EntityId == goal.Id && x.CreatedDate >= behindSince)))) continue;
                AddGoalNotice(db, goal, userId, message, key);
            }
        await Commit(db, ct);
        if (transaction != null) await transaction.CommitAsync(ct);
    }

    private static void AddGoalNotice(ApplicationDbContext db, WorkGoal goal, int userId, string message, string key) => db.Set<UserNotification>().Add(new()
    {
        RecipientUserId = userId, Category = NotificationCategories.Goals, Message = message, Title = goal.Title, EntityId = goal.Id, EventKey = key,
        CreatedDate = DateTime.UtcNow, UpdatedDate = DateTime.UtcNow
    });

    // Active owners with an account whose permission group opens the goals screen.
    private static async Task<ILookup<int, int>> GoalOwnersAsync(ApplicationDbContext db, IReadOnlyCollection<int> goalIds, CancellationToken ct)
    {
        var main = await db.Set<WorkGoal>().Where(x => goalIds.Contains(x.Id) && x.OwnerEmployee!.Status == EmployeeStatus.Active && x.OwnerEmployee.UserId != null)
            .Select(x => new { GoalId = x.Id, UserId = x.OwnerEmployee!.UserId!.Value }).ToListAsync(ct);
        var others = await db.Set<WorkGoalOwner>().Where(x => goalIds.Contains(x.GoalId) && x.Employee!.Status == EmployeeStatus.Active && x.Employee.UserId != null)
            .Select(x => new { x.GoalId, UserId = x.Employee!.UserId!.Value }).ToListAsync(ct);
        var owners = main.Concat(others).Distinct().ToList();
        var userIds = owners.Select(x => x.UserId).Distinct().ToList();
        var allowed = await db.Set<UserPermissionGroup>().Where(x => userIds.Contains(x.UserId) && x.PermissionGroup!.IsActive
                && x.PermissionGroup.Permissions.Any(p => p.AreaKey == "GoalsTasks" && p.Level >= PermissionLevel.View)
                && x.PermissionGroup.Permissions.Any(p => p.AreaKey == "GoalsTasks.Goals" && p.Level >= PermissionLevel.View))
            .Select(x => x.UserId).Distinct().ToListAsync(ct);
        return owners.Where(x => allowed.Contains(x.UserId)).ToLookup(x => x.GoalId, x => x.UserId);
    }
}
