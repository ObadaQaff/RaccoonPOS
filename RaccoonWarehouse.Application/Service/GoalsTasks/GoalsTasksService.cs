using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Core.GoalsTasks;
using RaccoonWarehouse.Core.Modules;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Employees;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.GoalsTasks;
using RaccoonWarehouse.Domain.Users;

namespace RaccoonWarehouse.Application.Service.GoalsTasks;

public sealed class GoalsTasksService(IServiceScopeFactory scopes, IPermissionService permissions,
    IUserSession session, IModuleStateStore modules) : IGoalsTasksService
{
    private const string Area = "GoalsTasks";
    private sealed record Actor(int UserId, int? EmployeeId, int? BranchId, bool Global);
    private void Require(string area, PermissionLevel level)
    {
        if (!modules.IsEnabled(Area) || !session.IsLoggedIn || !permissions.HasPermission(Area, PermissionLevel.View)
            || !permissions.HasPermission(area, level)) throw new WorkValidationException("AccessDenied");
    }
    private bool Has(string area, PermissionLevel level) => permissions.HasPermission(area, level);
    private async Task<Actor> GetActor(ApplicationDbContext db, CancellationToken ct)
    {
        Require(Area, PermissionLevel.View);
        var user = session.CurrentUserId ?? throw new WorkValidationException("AccessDenied");
        var employee = await db.Employees.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == user && x.Status == EmployeeStatus.Active, ct);
        var global = Has(Area, PermissionLevel.Admin);
        if (employee == null && !global) throw new WorkValidationException("EmployeeAccountRequired");
        return new(user, employee?.Id, employee?.PrimaryBranchId, global);
    }
    private static IQueryable<WorkTask> Tasks(ApplicationDbContext db) => db.Set<WorkTask>()
        .Include(x => x.AssignedEmployee).Include(x => x.ReviewerEmployee).Include(x => x.Goal).ThenInclude(x => x!.OwnerEmployee);
    private IQueryable<WorkTask> VisibleTasks(ApplicationDbContext db, Actor actor)
    {
        var q = Tasks(db);
        if (Has("GoalsTasks.TeamTasks", PermissionLevel.View))
            return actor.Global ? q : q.Where(x => x.AssignedEmployee!.PrimaryBranchId == actor.BranchId);
        Require("GoalsTasks.MyTasks", PermissionLevel.View);
        return q.Where(x => x.AssignedEmployeeId == actor.EmployeeId || x.ReviewerEmployeeId == actor.EmployeeId);
    }
    private async Task<WorkTask> AccessibleTask(ApplicationDbContext db, Actor actor, int id, CancellationToken ct) =>
        await VisibleTasks(db, actor).SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new WorkValidationException("NotFound");
    private static void MatchVersion(Guid stored, Guid expected)
    {
        if (stored != expected) throw new WorkValidationException("ChangedElsewhere");
    }
    private static void ValidateText(string title, string? description)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 200 || description?.Length > 4000)
            throw new WorkValidationException("InvalidText");
    }
    private static async Task Commit(ApplicationDbContext db, CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new WorkValidationException("ChangedElsewhere"); }
    }
    private static void Touch(WorkTask task) { task.Version = Guid.NewGuid(); task.UpdatedDate = DateTime.UtcNow; }
    private static void Touch(WorkGoal goal) { goal.Version = Guid.NewGuid(); goal.UpdatedDate = DateTime.UtcNow; }
    private async Task<Employee> CheckEmployee(ApplicationDbContext db, Actor actor, int id, CancellationToken ct)
    {
        var employee = await db.Employees.SingleOrDefaultAsync(x => x.Id == id && x.Status == EmployeeStatus.Active, ct);
        if (employee == null || (!actor.Global && employee.PrimaryBranchId != actor.BranchId))
            throw new WorkValidationException("EmployeeOutsideTeam");
        return employee;
    }
    private static void Activity(ApplicationDbContext db, WorkTask task, Actor actor, string text) => db.Set<WorkTaskEntry>().Add(new()
    {
        Task = task, AuthorUserId = actor.UserId, Kind = WorkEntryKind.Activity, Text = text,
        CreatedDate = DateTime.UtcNow, UpdatedDate = DateTime.UtcNow
    });
    private static async Task Notify(ApplicationDbContext db, WorkTask task, int? employeeId, string key, CancellationToken ct)
    {
        if (!employeeId.HasValue) return;
        var userId = await db.Employees.Where(x => x.Id == employeeId).Select(x => x.UserId).SingleOrDefaultAsync(ct);
        if (userId.HasValue) db.Set<WorkTaskNotification>().Add(new()
        {
            Task = task, RecipientUserId = userId.Value, Message = key,
            CreatedDate = DateTime.UtcNow, UpdatedDate = DateTime.UtcNow
        });
    }
    public async Task<bool> AddDemoDataAsync(bool english, CancellationToken ct = default)
    {
        Require("GoalsTasks.Goals", PermissionLevel.Manage);
        Require("GoalsTasks.TeamTasks", PermissionLevel.Manage);
        Require("Employees.EmployeeProfiles", PermissionLevel.Manage);
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var actor = await GetActor(db, ct);
        var branchId = actor.BranchId ?? await db.Branches.Where(x => x.IsActive)
            .OrderBy(x => x.Id).Select(x => (int?)x.Id).FirstOrDefaultAsync(ct)
            ?? throw new WorkValidationException("EmployeeOutsideTeam");
        var marker = $"GoalsTasks.Demo.v1.Branch.{branchId}";
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        if (db.Database.IsSqlServer())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"DECLARE @rc int; EXEC @rc = sys.sp_getapplock @Resource={marker}, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=15000; IF @rc < 0 THROW 51000, 'Demo lock unavailable', 1;", ct);
        }
        if (await db.AppSettings.AnyAsync(x => x.Key == marker, ct))
            return false;

        var current = actor.EmployeeId.HasValue ? await db.Employees.SingleAsync(x => x.Id == actor.EmployeeId, ct) : null;
        GoalsTasksDemoData.Add(db, branchId, current, actor.UserId, english);
        db.AppSettings.Add(new() { Key = marker, Value = "1", CreatedDate = DateTime.UtcNow, UpdatedDate = DateTime.UtcNow });
        await Commit(db, ct);
        if (transaction != null) await transaction.CommitAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<EmployeeTaskLookup>> GetEmployeesAsync(CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var actor = await GetActor(db, ct);
        if (!Has("GoalsTasks.Goals", PermissionLevel.Manage)) Require("GoalsTasks.TeamTasks", PermissionLevel.View);
        return await db.Employees.AsNoTracking().Where(x => x.Status == EmployeeStatus.Active && (actor.Global || x.PrimaryBranchId == actor.BranchId))
            .OrderBy(x => x.FullName).Select(x => new EmployeeTaskLookup(x.Id, x.FullName)).ToListAsync(ct);
    }
    public async Task<IReadOnlyList<WorkTask>> GetTasksAsync(bool mine, string? search = null, WorkStatus? status = null, CancellationToken ct = default)
        => await GetTasksAsync(mine ? TaskViewScope.MyAll : TaskViewScope.Team, search, status, ct);

    public async Task<IReadOnlyList<WorkTask>> GetTasksAsync(TaskViewScope viewScope, string? search = null, WorkStatus? status = null, CancellationToken ct = default)
    {
        using var serviceScope = scopes.CreateScope(); var db = serviceScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var actor = await GetActor(db, ct);
        Require(viewScope == TaskViewScope.Team ? "GoalsTasks.TeamTasks" : "GoalsTasks.MyTasks", PermissionLevel.View);
        var q = VisibleTasks(db, actor).AsNoTracking();
        if (viewScope == TaskViewScope.MyAssigned) q = q.Where(x => x.AssignedEmployeeId == actor.EmployeeId);
        if (viewScope == TaskViewScope.MyReview) q = q.Where(x => x.ReviewerEmployeeId == actor.EmployeeId);
        if (viewScope == TaskViewScope.MyAll) q = q.Where(x => x.AssignedEmployeeId == actor.EmployeeId || x.ReviewerEmployeeId == actor.EmployeeId);
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(x => x.Title.Contains(search));
        if (status.HasValue) q = q.Where(x => x.Status == status.Value);
        return await q.OrderBy(x => x.Status == WorkStatus.Done || x.Status == WorkStatus.Cancelled)
            .ThenByDescending(x => x.Priority).ThenBy(x => x.DueDate == null).ThenBy(x => x.DueDate).ThenByDescending(x => x.Id).ToListAsync(ct);
    }
    public async Task<WorkTask> GetTaskAsync(int id, CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var actor = await GetActor(db, ct); return await AccessibleTask(db, actor, id, ct);
    }
    public async Task<IReadOnlyList<GoalProgress>> GetGoalsAsync(CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var actor = await GetActor(db, ct); Require("GoalsTasks.Goals", PermissionLevel.View);
        var q = db.Set<WorkGoal>().AsNoTracking().Include(x => x.OwnerEmployee).AsQueryable();
        if (!actor.Global) q = q.Where(x => x.OwnerEmployee!.PrimaryBranchId == actor.BranchId);
        if (!Has("GoalsTasks.TeamTasks", PermissionLevel.View))
            q = q.Where(x => x.OwnerEmployeeId == actor.EmployeeId || db.Set<WorkTask>().Any(t => t.GoalId == x.Id && (t.AssignedEmployeeId == actor.EmployeeId || t.ReviewerEmployeeId == actor.EmployeeId)));
        var goals = await q.OrderBy(x => x.IsArchived).ThenBy(x => x.DueDate).ToListAsync(ct);
        var ids = goals.Select(x => x.Id).ToList();
        // Count leaf tasks only, so a parent and its subtasks are not counted twice.
        var counts = await db.Set<WorkTask>().Where(x => x.GoalId != null && ids.Contains(x.GoalId.Value)
            && x.Status != WorkStatus.Cancelled && (x.ParentTaskId == null || x.ParentTask!.Status != WorkStatus.Cancelled)
            && !db.Set<WorkTask>().Any(c => c.ParentTaskId == x.Id && c.Status != WorkStatus.Cancelled))
            .GroupBy(x => x.GoalId!.Value).Select(g => new { Id = g.Key, Total = g.Count(), Done = g.Count(x => x.Status == WorkStatus.Done) }).ToListAsync(ct);
        return goals.Select(g =>
        {
            var c = counts.SingleOrDefault(x => x.Id == g.Id);
            var percent = g.Measurement == GoalMeasurement.NumericTarget
                ? (g.TargetValue > 0 ? Math.Clamp((g.CurrentValue ?? 0) / g.TargetValue.Value * 100, 0, 100) : 0)
                : (c?.Total > 0 ? 100m * c.Done / c.Total : 0);
            return new GoalProgress(g, c?.Done ?? 0, c?.Total ?? 0, Math.Round(percent, 1));
        }).ToList();
    }
    public async Task<int> SaveGoalAsync(GoalDraft draft, CancellationToken ct = default)
    {
        Require("GoalsTasks.Goals", PermissionLevel.Manage);
        ValidateText(draft.Title, draft.Description);
        if (draft.SuccessCriteria?.Length > 2000 || !Enum.IsDefined(draft.Priority) || !Enum.IsDefined(draft.Measurement)
            || (draft.Measurement == GoalMeasurement.NumericTarget && (draft.TargetValue is null or <= 0 || draft.CurrentValue is null or < 0))
            || draft.TargetValue > 999999999999m || draft.CurrentValue > 999999999999m) throw new WorkValidationException("InvalidGoal");
        using var scope = scopes.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var actor = await GetActor(db, ct); await CheckEmployee(db, actor, draft.OwnerEmployeeId, ct);
        var goal = draft.Id == 0 ? new WorkGoal { CreatedDate = DateTime.UtcNow } :
            await db.Set<WorkGoal>().Include(x => x.OwnerEmployee).SingleOrDefaultAsync(x => x.Id == draft.Id, ct) ?? throw new WorkValidationException("NotFound");
        if (draft.Id != 0)
        {
            if (!actor.Global && goal.OwnerEmployee!.PrimaryBranchId != actor.BranchId) throw new WorkValidationException("AccessDenied");
            MatchVersion(goal.Version, draft.Version);
            if (goal.OwnerEmployeeId != draft.OwnerEmployeeId && await db.Set<WorkTask>().AnyAsync(x => x.GoalId == goal.Id, ct))
                throw new WorkValidationException("GoalOwnerLocked");
            if (draft.IsArchived && await db.Set<WorkTask>().AnyAsync(x => x.GoalId == goal.Id && x.Status != WorkStatus.Done && x.Status != WorkStatus.Cancelled, ct))
                throw new WorkValidationException("OpenTasks");
        }
        goal.Title = draft.Title.Trim(); goal.Description = draft.Description; goal.SuccessCriteria = draft.SuccessCriteria;
        goal.OwnerEmployeeId = draft.OwnerEmployeeId; goal.DueDate = draft.DueDate?.Date; goal.Priority = draft.Priority;
        goal.Measurement = draft.Measurement; goal.TargetValue = draft.Measurement == GoalMeasurement.NumericTarget ? draft.TargetValue : null;
        goal.CurrentValue = draft.Measurement == GoalMeasurement.NumericTarget ? draft.CurrentValue : null; goal.IsArchived = draft.IsArchived; Touch(goal);
        if (draft.Id == 0) db.Add(goal);
        await Commit(db, ct); return goal.Id;
    }
    public async Task<int> SaveTaskAsync(WorkTaskDraft draft, CancellationToken ct = default)
    {
        Require("GoalsTasks.TeamTasks", PermissionLevel.Manage); ValidateText(draft.Title, draft.Description);
        if (!Enum.IsDefined(draft.Priority)) throw new WorkValidationException("InvalidText");
        using var scope = scopes.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var actor = await GetActor(db, ct); await CheckEmployee(db, actor, draft.AssignedEmployeeId, ct);
        if (draft.ReviewerEmployeeId.HasValue) await CheckEmployee(db, actor, draft.ReviewerEmployeeId.Value, ct);
        if (draft.ReviewerEmployeeId == draft.AssignedEmployeeId) throw new WorkValidationException("SelfReview");
        var task = draft.Id == 0 ? new WorkTask { CreatedDate = DateTime.UtcNow } : await AccessibleTask(db, actor, draft.Id, ct);
        if (draft.Id != 0)
        {
            MatchVersion(task.Version, draft.Version);
            if (task.GoalId != draft.GoalId || task.ParentTaskId != draft.ParentTaskId) throw new WorkValidationException("HierarchyLocked");
            if (task.Status is WorkStatus.Done or WorkStatus.Cancelled or WorkStatus.PendingReview) throw new WorkValidationException("ReopenFirst");
        }
        WorkGoal? goal = null;
        if (draft.GoalId.HasValue)
        {
            goal = await db.Set<WorkGoal>().Include(x => x.OwnerEmployee).SingleOrDefaultAsync(x => x.Id == draft.GoalId, ct);
            if (goal == null || goal.IsArchived || (!actor.Global && goal.OwnerEmployee!.PrimaryBranchId != actor.BranchId)) throw new WorkValidationException("InvalidGoal");
            Touch(goal);
        }
        if (draft.ParentTaskId.HasValue)
        {
            var parent = await AccessibleTask(db, actor, draft.ParentTaskId.Value, ct);
            if (parent.Id == draft.Id || parent.ParentTaskId != null || parent.GoalId != draft.GoalId
                || parent.Status is WorkStatus.Done or WorkStatus.Cancelled or WorkStatus.PendingReview) throw new WorkValidationException("InvalidParent");
            Touch(parent);
        }
        var previousAssignee = task.AssignedEmployeeId;
        task.Title = draft.Title.Trim(); task.Description = draft.Description; task.GoalId = draft.GoalId; task.ParentTaskId = draft.ParentTaskId;
        task.AssignedEmployeeId = draft.AssignedEmployeeId; task.ReviewerEmployeeId = draft.ReviewerEmployeeId;
        task.DueDate = draft.DueDate?.Date; task.Priority = draft.Priority; Touch(task);
        if (draft.Id == 0) db.Add(task);
        Activity(db, task, actor, draft.Id == 0 ? "TaskCreated" : "TaskUpdated");
        if (previousAssignee != task.AssignedEmployeeId) await Notify(db, task, task.AssignedEmployeeId, "TaskAssigned", ct);
        await Commit(db, ct); return task.Id;
    }
    public async Task ChangeStatusAsync(int id, Guid version, WorkStatus status, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(status)) throw new WorkValidationException("InvalidStatus");
        using var scope = scopes.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var actor = await GetActor(db, ct); var task = await AccessibleTask(db, actor, id, ct); MatchVersion(task.Version, version);
        var manager = Has("GoalsTasks.TeamTasks", PermissionLevel.Manage);
        var assignee = task.AssignedEmployeeId == actor.EmployeeId;
        var reviewer = task.ReviewerEmployeeId == actor.EmployeeId;
        if (!manager && !(assignee && Has("GoalsTasks.MyTasks", PermissionLevel.Manage)) &&
            !(reviewer && task.Status == WorkStatus.PendingReview && Has("GoalsTasks.MyTasks", PermissionLevel.Manage))) throw new WorkValidationException("AccessDenied");
        if (status == task.Status) return;
        if ((status == WorkStatus.Cancelled || task.Status is WorkStatus.Done or WorkStatus.Cancelled) && !manager) throw new WorkValidationException("AccessDenied");
        if (task.GoalId.HasValue)
        {
            if (task.Goal!.IsArchived) throw new WorkValidationException("InvalidGoal");
            Touch(task.Goal);
        }
        if (task.ParentTaskId.HasValue)
        {
            var parent = await db.Set<WorkTask>().SingleAsync(x => x.Id == task.ParentTaskId, ct);
            if (parent.Status is WorkStatus.Done or WorkStatus.Cancelled or WorkStatus.PendingReview) throw new WorkValidationException("ReopenParent");
            Touch(parent);
        }
        if (status is WorkStatus.Done or WorkStatus.PendingReview or WorkStatus.Cancelled)
        {
            if (await db.Set<WorkTask>().AnyAsync(x => x.ParentTaskId == id && x.Status != WorkStatus.Done && x.Status != WorkStatus.Cancelled, ct)) throw new WorkValidationException("OpenSubtasks");
        }
        if (status == WorkStatus.PendingReview && (!task.ReviewerEmployeeId.HasValue || (!assignee && !manager))) throw new WorkValidationException("InvalidReview");
        if (task.Status == WorkStatus.PendingReview)
        {
            if (!reviewer && !Has("GoalsTasks.TeamTasks", PermissionLevel.Admin)) throw new WorkValidationException("ReviewRequired");
            if (assignee || status is not (WorkStatus.Done or WorkStatus.InProgress or WorkStatus.Cancelled)) throw new WorkValidationException("InvalidReview");
        }
        else if (status == WorkStatus.Done && task.ReviewerEmployeeId.HasValue) throw new WorkValidationException("ReviewRequired");
        // A reviewer may approve/return submitted work, but cannot operate someone else's task otherwise.
        if (!manager && !assignee && task.Status != WorkStatus.PendingReview) throw new WorkValidationException("AccessDenied");
        var previous = task.Status; task.Status = status; Touch(task);
        Activity(db, task, actor, $"Status:{previous}:{status}");
        await Notify(db, task, status == WorkStatus.PendingReview ? task.ReviewerEmployeeId : task.AssignedEmployeeId, "TaskStatusChanged", ct);
        await Commit(db, ct);
    }
    public async Task<IReadOnlyList<TaskEntryView>> GetEntriesAsync(int taskId, CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var actor = await GetActor(db, ct); await AccessibleTask(db, actor, taskId, ct);
        return await db.Set<WorkTaskEntry>().AsNoTracking().Where(x => x.TaskId == taskId).OrderByDescending(x => x.Id)
            .Select(x => new TaskEntryView(x.Id, x.AuthorUserId,
                db.Set<User>().Where(u => u.Id == x.AuthorUserId).Select(u => u.Name).FirstOrDefault(),
                x.Kind, x.Text, x.FileName, x.CreatedDate)).ToListAsync(ct);
    }
    public async Task AddEntryAsync(int taskId, string text, string? fileName = null, byte[]? fileContent = null, CancellationToken ct = default)
    {
        if (text.Length > 4000 || (string.IsNullOrWhiteSpace(text) && fileContent == null)
            || (fileContent != null && (fileContent.Length == 0 || fileContent.Length > 5 * 1024 * 1024 || string.IsNullOrWhiteSpace(fileName) || fileName.Length > 255))
            || (fileContent == null && fileName != null)) throw new WorkValidationException("InvalidEntry");
        using var scope = scopes.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var actor = await GetActor(db, ct); var task = await AccessibleTask(db, actor, taskId, ct);
        if (!Has("GoalsTasks.TeamTasks", PermissionLevel.Manage))
        {
            Require("GoalsTasks.MyTasks", PermissionLevel.Manage);
            if (task.AssignedEmployeeId != actor.EmployeeId && task.ReviewerEmployeeId != actor.EmployeeId) throw new WorkValidationException("AccessDenied");
        }
        db.Add(new WorkTaskEntry { TaskId = taskId, AuthorUserId = actor.UserId,
            Kind = fileContent == null ? WorkEntryKind.Comment : WorkEntryKind.Attachment,
            Text = text.Trim(), FileName = fileName == null ? null : Path.GetFileName(fileName.Replace('\\', '/')),
            FileContent = fileContent, CreatedDate = DateTime.UtcNow, UpdatedDate = DateTime.UtcNow });
        await Commit(db, ct);
    }
    public async Task<byte[]> GetAttachmentAsync(int entryId, CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var actor = await GetActor(db, ct);
        var entry = await db.Set<WorkTaskEntry>().SingleOrDefaultAsync(x => x.Id == entryId, ct) ?? throw new WorkValidationException("NotFound");
        await AccessibleTask(db, actor, entry.TaskId, ct);
        return entry.FileContent ?? throw new WorkValidationException("NotFound");
    }
    public async Task<IReadOnlyList<TaskNotificationView>> GetNotificationsAsync(CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var actor = await GetActor(db, ct); var visible = VisibleTasks(db, actor);
        return await db.Set<WorkTaskNotification>().AsNoTracking().Where(x => x.RecipientUserId == actor.UserId && !x.IsRead && visible.Any(t => t.Id == x.TaskId))
            .OrderByDescending(x => x.Id).Select(x => new TaskNotificationView(x.Id, x.TaskId, x.Message, x.CreatedDate)).ToListAsync(ct);
    }
    public async Task MarkNotificationReadAsync(int id, CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var actor = await GetActor(db, ct);
        var notice = await db.Set<WorkTaskNotification>().SingleOrDefaultAsync(x => x.Id == id && x.RecipientUserId == actor.UserId, ct) ?? throw new WorkValidationException("NotFound");
        notice.IsRead = true; notice.UpdatedDate = DateTime.UtcNow; await Commit(db, ct);
    }
}
