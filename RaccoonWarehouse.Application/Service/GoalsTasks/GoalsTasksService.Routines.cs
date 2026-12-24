using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Employees;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.GoalsTasks;
using RaccoonWarehouse.Domain.Invoices;
using RaccoonWarehouse.Domain.Users;

namespace RaccoonWarehouse.Application.Service.GoalsTasks;

// Phase 3/4 additions: subtasks, checklists, sales goals, recurring tasks, reminders and the performance report.
public sealed partial class GoalsTasksService
{
    private const int MaxChecklistItems = 50;
    private static readonly SemaphoreSlim DailyLock = new(1, 1);
    private static DateTime _dailyDoneFor = DateTime.MinValue;

    // ---------------- Helpers ----------------
    private static Task<bool> HasOpenChecklist(ApplicationDbContext db, int taskId, CancellationToken ct) =>
        db.Set<WorkTaskChecklistItem>().AnyAsync(x => x.TaskId == taskId && !x.IsDone, ct);

    private static List<string> CleanItems(IEnumerable<string>? items)
    {
        var list = (items ?? Array.Empty<string>()).Select(x => x?.Trim() ?? "").Where(x => x.Length > 0).ToList();
        if (list.Count > MaxChecklistItems || list.Any(x => x.Length > 300)) throw new WorkValidationException("InvalidChecklist");
        return list;
    }

    // Net sales of the goal period: sales minus returns, the same rule as the delegate performance report
    // (invoice total, Cancelled / Draft / OnHold excluded). The period ends today until the due date passes.
    private static async Task<decimal> SalesAsync(ApplicationDbContext db, WorkGoal goal, CancellationToken ct)
    {
        var from = (goal.StartDate ?? goal.CreatedDate.ToLocalTime()).Date;
        var last = goal.DueDate.HasValue && goal.DueDate.Value.Date < DateTime.Today ? goal.DueDate.Value.Date : DateTime.Today;
        var until = last.AddDays(1);
        if (until <= from) return 0;
        var invoices = db.Set<Invoice>().AsNoTracking().Where(i => i.CreatedDate >= from && i.CreatedDate < until
            && (i.InvoiceType == InvoiceType.Sale || i.InvoiceType == InvoiceType.Return)
            && i.Status != InvoiceStatus.Cancelled && i.Status != InvoiceStatus.Draft && i.Status != InvoiceStatus.OnHold);
        if (goal.MetricUserId.HasValue) invoices = invoices.Where(i => i.CasherId == goal.MetricUserId);
        else if (goal.MetricBranchId.HasValue) invoices = invoices.Where(i => i.BranchId == goal.MetricBranchId);
        else return 0;
        var totals = await invoices.GroupBy(i => i.InvoiceType).Select(g => new { Type = g.Key, Total = g.Sum(i => i.TotalAmount) }).ToListAsync(ct);
        var sales = totals.Where(x => x.Type == InvoiceType.Sale).Sum(x => x.Total);
        var returns = Math.Abs(totals.Where(x => x.Type == InvoiceType.Return).Sum(x => x.Total));
        return sales - returns;
    }

    // ---------------- Subtasks ----------------
    public async Task<IReadOnlyList<WorkTask>> GetSubtasksAsync(int parentTaskId, CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var actor = await GetActor(db, ct);
        await AccessibleTask(db, actor, parentTaskId, ct);
        return await VisibleTasks(db, actor).AsNoTracking().Where(x => x.ParentTaskId == parentTaskId)
            .OrderBy(x => x.Status == WorkStatus.Done || x.Status == WorkStatus.Cancelled).ThenBy(x => x.Id).ToListAsync(ct);
    }

    // ---------------- Checklist ----------------
    public async Task<IReadOnlyList<ChecklistItemView>> GetChecklistAsync(int taskId, CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var actor = await GetActor(db, ct); await AccessibleTask(db, actor, taskId, ct);
        return await db.Set<WorkTaskChecklistItem>().AsNoTracking().Where(x => x.TaskId == taskId).OrderBy(x => x.SortOrder).ThenBy(x => x.Id)
            .Select(x => new ChecklistItemView(x.Id, x.Text, x.IsDone,
                db.Set<User>().Where(u => u.Id == x.DoneByUserId).Select(u => u.Name).FirstOrDefault(), x.DoneDate)).ToListAsync(ct);
    }

    public async Task AddChecklistItemAsync(int taskId, string text, CancellationToken ct = default)
    {
        Require("GoalsTasks.TeamTasks", PermissionLevel.Manage);
        var items = CleanItems(new[] { text });
        if (items.Count != 1) throw new WorkValidationException("InvalidChecklist");
        using var scope = scopes.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var actor = await GetActor(db, ct); var task = await AccessibleTask(db, actor, taskId, ct);
        if (task.Status is WorkStatus.Done or WorkStatus.Cancelled) throw new WorkValidationException("ReopenFirst");
        var count = await db.Set<WorkTaskChecklistItem>().CountAsync(x => x.TaskId == taskId, ct);
        if (count >= MaxChecklistItems) throw new WorkValidationException("InvalidChecklist");
        db.Set<WorkTaskChecklistItem>().Add(new() { TaskId = taskId, Text = items[0], SortOrder = count, CreatedDate = DateTime.UtcNow, UpdatedDate = DateTime.UtcNow });
        Activity(db, task, actor, $"ChecklistAdded:{items[0]}");
        await Commit(db, ct);
    }

    public async Task SetChecklistItemAsync(int itemId, bool done, CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var actor = await GetActor(db, ct);
        var item = await db.Set<WorkTaskChecklistItem>().SingleOrDefaultAsync(x => x.Id == itemId, ct) ?? throw new WorkValidationException("NotFound");
        var task = await AccessibleTask(db, actor, item.TaskId, ct);
        var assignee = actor.EmployeeId.HasValue && (task.AssignedEmployeeId == actor.EmployeeId || task.Assignees.Any(x => x.EmployeeId == actor.EmployeeId));
        if (!(Has("GoalsTasks.TeamTasks", PermissionLevel.Manage) || (assignee && Has("GoalsTasks.MyTasks", PermissionLevel.Manage))))
            throw new WorkValidationException("AccessDenied");
        if (task.Status is WorkStatus.Done or WorkStatus.Cancelled or WorkStatus.PendingReview) throw new WorkValidationException("ReopenFirst");
        if (item.IsDone == done) return;
        item.IsDone = done;
        item.DoneByUserId = done ? actor.UserId : null;
        item.DoneDate = done ? DateTime.UtcNow : null;
        item.UpdatedDate = DateTime.UtcNow;
        Activity(db, task, actor, $"Checklist:{(done ? "Done" : "Undone")}:{item.Text}");
        await Commit(db, ct);
    }

    public async Task RemoveChecklistItemAsync(int itemId, CancellationToken ct = default)
    {
        Require("GoalsTasks.TeamTasks", PermissionLevel.Manage);
        using var scope = scopes.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var actor = await GetActor(db, ct);
        var item = await db.Set<WorkTaskChecklistItem>().SingleOrDefaultAsync(x => x.Id == itemId, ct) ?? throw new WorkValidationException("NotFound");
        var task = await AccessibleTask(db, actor, item.TaskId, ct);
        if (task.Status is WorkStatus.Done or WorkStatus.Cancelled) throw new WorkValidationException("ReopenFirst");
        db.Remove(item);
        Activity(db, task, actor, $"ChecklistRemoved:{item.Text}");
        await Commit(db, ct);
    }

    // ---------------- Activity feed ----------------
    public async Task<IReadOnlyList<ActivityFeedItem>> GetActivityAsync(DateTime fromLocalDate, ActivityFilter filter, int? employeeId,
        int? beforeEntryId, int take = 100, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(filter)) throw new WorkValidationException("InvalidInput");
        take = Math.Clamp(take, 1, 200);
        using var scope = scopes.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var actor = await GetActor(db, ct);
        var visible = VisibleTasks(db, actor);
        var fromUtc = DateTime.SpecifyKind(fromLocalDate.Date, DateTimeKind.Local).ToUniversalTime();
        var q = db.Set<WorkTaskEntry>().AsNoTracking().Where(x => x.CreatedDate >= fromUtc && visible.Any(t => t.Id == x.TaskId));
        if (beforeEntryId.HasValue) q = q.Where(x => x.Id < beforeEntryId.Value);
        q = filter switch
        {
            ActivityFilter.Status => q.Where(x => x.Kind == WorkEntryKind.Activity && x.Text.StartsWith("Status:")),
            ActivityFilter.Comments => q.Where(x => x.Kind == WorkEntryKind.Comment && x.FileName == null),
            ActivityFilter.Attachments => q.Where(x => x.Kind == WorkEntryKind.Attachment || x.FileName != null),
            ActivityFilter.Checklist => q.Where(x => x.Kind == WorkEntryKind.Activity && x.Text.StartsWith("Checklist")),
            _ => q
        };
        if (employeeId is int employee)
        {
            // Visible employees only: the same branch rule as the employee lists.
            var person = await db.Employees.AsNoTracking().Where(x => x.Id == employee && (actor.Global || x.PrimaryBranchId == actor.BranchId))
                .Select(x => new { x.UserId }).SingleOrDefaultAsync(ct) ?? throw new WorkValidationException("EmployeeOutsideTeam");
            var userId = person.UserId;
            q = q.Where(x => (userId != null && x.AuthorUserId == userId) || db.Set<WorkTask>().Any(t => t.Id == x.TaskId
                && (t.AssignedEmployeeId == employee || t.Assignees.Any(a => a.EmployeeId == employee))));
        }
        return await q.OrderByDescending(x => x.Id).Take(take)
            .Select(x => new ActivityFeedItem(x.Id, x.TaskId,
                db.Set<WorkTask>().Where(t => t.Id == x.TaskId).Select(t => t.Title).FirstOrDefault() ?? "",
                x.Kind, x.Text, db.Set<User>().Where(u => u.Id == x.AuthorUserId).Select(u => u.Name).FirstOrDefault() ?? "",
                x.CreatedDate, x.FileName)).ToListAsync(ct);
    }

    // ---------------- Recurring task templates ----------------
    private IQueryable<WorkTaskTemplate> VisibleTemplates(ApplicationDbContext db, Actor actor)
    {
        var q = db.Set<WorkTaskTemplate>().Include(x => x.Assignees).ThenInclude(x => x.Employee)
            .Include(x => x.Items).Include(x => x.Goal).Include(x => x.ReviewerEmployee).AsQueryable();
        return actor.Global ? q : q.Where(x => x.Assignees.Any(a => a.Employee!.PrimaryBranchId == actor.BranchId));
    }

    public async Task<IReadOnlyList<WorkTaskTemplate>> GetTemplatesAsync(CancellationToken ct = default)
    {
        Require("GoalsTasks.TeamTasks", PermissionLevel.Manage);
        using var scope = scopes.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var actor = await GetActor(db, ct);
        return await VisibleTemplates(db, actor).AsNoTracking().AsSplitQuery()
            .OrderByDescending(x => x.IsActive).ThenBy(x => x.Title).ToListAsync(ct);
    }

    public async Task<int> SaveTemplateAsync(WorkTemplateDraft draft, CancellationToken ct = default)
    {
        Require("GoalsTasks.TeamTasks", PermissionLevel.Manage);
        ValidateText(draft.Title, draft.Description);
        var items = CleanItems(draft.Items);
        if (!Enum.IsDefined(draft.Priority) || !Enum.IsDefined(draft.Recurrence) || draft.WeekDays is < 0 or > 127
            || (draft.Recurrence == WorkRecurrence.Weekly && draft.WeekDays == 0)
            || (draft.Recurrence == WorkRecurrence.Monthly && draft.DayOfMonth is null or < 1 or > 31)
            || draft.DueAfterDays is < 0 or > 365
            || (draft.EndDate.HasValue && draft.EndDate.Value.Date < draft.StartDate.Date))
            throw new WorkValidationException("InvalidTemplate");
        var assigneeIds = draft.AssigneeIds.Distinct().ToList();
        if (assigneeIds.Count == 0) throw new WorkValidationException("InvalidText");
        using var scope = scopes.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var actor = await GetActor(db, ct);
        foreach (var assigneeId in assigneeIds) await CheckEmployee(db, actor, assigneeId, ct);
        if (draft.ReviewerEmployeeId.HasValue) await CheckEmployee(db, actor, draft.ReviewerEmployeeId.Value, ct);
        if (draft.ReviewerEmployeeId.HasValue && assigneeIds.Contains(draft.ReviewerEmployeeId.Value)) throw new WorkValidationException("SelfReview");
        if (draft.GoalId.HasValue)
        {
            var goal = await db.Set<WorkGoal>().Include(x => x.OwnerEmployee).SingleOrDefaultAsync(x => x.Id == draft.GoalId, ct);
            if (goal == null || goal.IsArchived || (!actor.Global && goal.OwnerEmployee!.PrimaryBranchId != actor.BranchId)) throw new WorkValidationException("InvalidGoal");
        }
        var template = draft.Id == 0
            ? new WorkTaskTemplate { CreatedDate = DateTime.UtcNow, CreatedByUserId = actor.UserId }
            : await VisibleTemplates(db, actor).AsSplitQuery().SingleOrDefaultAsync(x => x.Id == draft.Id, ct) ?? throw new WorkValidationException("NotFound");
        template.Title = draft.Title.Trim(); template.Description = draft.Description; template.GoalId = draft.GoalId;
        template.ReviewerEmployeeId = draft.ReviewerEmployeeId; template.Priority = draft.Priority; template.Recurrence = draft.Recurrence;
        template.WeekDays = draft.Recurrence == WorkRecurrence.Monthly ? 0 : draft.WeekDays;
        template.DayOfMonth = draft.Recurrence == WorkRecurrence.Monthly ? draft.DayOfMonth : null;
        template.DueAfterDays = draft.DueAfterDays; template.StartDate = draft.StartDate.Date; template.EndDate = draft.EndDate?.Date;
        template.IsActive = draft.IsActive; template.UpdatedDate = DateTime.UtcNow;
        var linked = template.Assignees.Select(x => x.EmployeeId).ToHashSet();
        db.Set<WorkTaskTemplateAssignee>().RemoveRange(template.Assignees.Where(x => !assigneeIds.Contains(x.EmployeeId)).ToList());
        foreach (var id in assigneeIds.Where(id => !linked.Contains(id)))
            template.Assignees.Add(new WorkTaskTemplateAssignee { EmployeeId = id, CreatedDate = DateTime.UtcNow, UpdatedDate = DateTime.UtcNow });
        // Items are replaced as a whole; tasks already created keep their own copy.
        db.Set<WorkTaskTemplateItem>().RemoveRange(template.Items.ToList());
        for (var i = 0; i < items.Count; i++)
            template.Items.Add(new WorkTaskTemplateItem { Text = items[i], SortOrder = i, CreatedDate = DateTime.UtcNow, UpdatedDate = DateTime.UtcNow });
        if (draft.Id == 0) db.Add(template);
        await Commit(db, ct);
        return template.Id;
    }

    // ---------------- Daily routine: recurring tasks + reminders ----------------
    private static bool IsDue(WorkTaskTemplate template, DateTime day)
    {
        if (!template.IsActive || day < template.StartDate.Date || (template.EndDate.HasValue && day > template.EndDate.Value.Date)) return false;
        var bit = 1 << (int)day.DayOfWeek;
        return template.Recurrence switch
        {
            WorkRecurrence.Daily => template.WeekDays == 0 || (template.WeekDays & bit) != 0,
            WorkRecurrence.Weekly => (template.WeekDays & bit) != 0,
            WorkRecurrence.Monthly => template.DayOfMonth.HasValue && day.Day == Math.Min(template.DayOfMonth.Value, DateTime.DaysInMonth(day.Year, day.Month)),
            _ => false
        };
    }

    // Runs once a day per program, from the task lists. A failure never blocks the list; the manager can run it again by hand.
    public async Task EnsureDailyAsync(CancellationToken ct)
    {
        var today = DateTime.Today;
        if (_dailyDoneFor == today || !session.IsLoggedIn || !modules.IsEnabled(Area)) return;
        if (!await DailyLock.WaitAsync(0, ct)) return;
        try
        {
            if (_dailyDoneFor == today) return;
            await RunDailyCoreAsync(today, ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested) { }
        finally
        {
            _dailyDoneFor = today;
            DailyLock.Release();
        }
    }

    public async Task<int> RunDailyAsync(CancellationToken ct = default)
    {
        Require("GoalsTasks.TeamTasks", PermissionLevel.Manage);
        await DailyLock.WaitAsync(ct);
        try
        {
            var created = await RunDailyCoreAsync(DateTime.Today, ct);
            _dailyDoneFor = DateTime.Today;
            return created;
        }
        finally { DailyLock.Release(); }
    }

    private async Task<int> RunDailyCoreAsync(DateTime today, CancellationToken ct)
    {
        List<int> templateIds;
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            templateIds = await db.Set<WorkTaskTemplate>().AsNoTracking()
                .Where(x => x.IsActive && x.StartDate <= today && (x.EndDate == null || x.EndDate >= today)).Select(x => x.Id).ToListAsync(ct);
        }
        var created = 0;
        // One template per context: a duplicate from another terminal only skips that template.
        foreach (var templateId in templateIds)
        {
            try { created += await GenerateAsync(templateId, today, ct); }
            catch (WorkValidationException) { }
        }
        await RemindAsync(today, ct);
        await GoalAlertsAsync(today, ct);
        return created;
    }

    private async Task<int> GenerateAsync(int templateId, DateTime today, CancellationToken ct)
    {
        using var scope = scopes.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var template = await db.Set<WorkTaskTemplate>().Include(x => x.Assignees).ThenInclude(x => x.Employee)
            .Include(x => x.Items).Include(x => x.Goal).AsSplitQuery().SingleOrDefaultAsync(x => x.Id == templateId, ct);
        if (template == null || !IsDue(template, today)) return 0;
        var existing = await db.Set<WorkTask>().Where(x => x.TemplateId == templateId && x.OccurrenceDate == today)
            .Select(x => x.AssignedEmployeeId).ToListAsync(ct);
        var goalId = template.Goal is { IsArchived: false } ? template.GoalId : null;
        var count = 0;
        foreach (var assignee in template.Assignees.Where(x => x.Employee?.Status == EmployeeStatus.Active && !existing.Contains(x.EmployeeId)))
        {
            var task = new WorkTask
            {
                Title = template.Title, Description = template.Description, GoalId = goalId,
                AssignedEmployeeId = assignee.EmployeeId,
                ReviewerEmployeeId = template.ReviewerEmployeeId == assignee.EmployeeId ? null : template.ReviewerEmployeeId,
                Priority = template.Priority, Status = WorkStatus.ToDo, DueDate = today.AddDays(template.DueAfterDays),
                TemplateId = template.Id, OccurrenceDate = today, CreatedDate = DateTime.UtcNow, UpdatedDate = DateTime.UtcNow
            };
            task.Assignees.Add(new WorkTaskAssignee { EmployeeId = assignee.EmployeeId, CreatedDate = DateTime.UtcNow, UpdatedDate = DateTime.UtcNow });
            db.Add(task);
            foreach (var item in template.Items.OrderBy(x => x.SortOrder))
                db.Set<WorkTaskChecklistItem>().Add(new() { Task = task, Text = item.Text, SortOrder = item.SortOrder, CreatedDate = DateTime.UtcNow, UpdatedDate = DateTime.UtcNow });
            db.Set<WorkTaskEntry>().Add(new() { Task = task, AuthorUserId = template.CreatedByUserId, Kind = WorkEntryKind.Activity, Text = "TaskCreated", CreatedDate = DateTime.UtcNow, UpdatedDate = DateTime.UtcNow });
            if (assignee.Employee?.UserId is int userId)
                db.Set<WorkTaskNotification>().Add(new() { Task = task, RecipientUserId = userId, Message = "TaskAssigned", CreatedDate = DateTime.UtcNow, UpdatedDate = DateTime.UtcNow });
            count++;
        }
        if (count == 0) return 0;
        if (goalId.HasValue) Touch(template.Goal!);
        await Commit(db, ct);
        return count;
    }

    // One at a time until the transaction ends: several programs and the dashboard server reach this in the same minute,
    // and the second must see the first one's rows.
    private static async Task LockRemindersAsync(ApplicationDbContext db, CancellationToken ct)
    {
        if (db.Database.IsSqlServer())
            await db.Database.ExecuteSqlRawAsync(
                "DECLARE @rc int; EXEC @rc = sys.sp_getapplock @Resource='GoalsTasks.Reminders', @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=15000; IF @rc < 0 THROW 51000, 'Reminder lock unavailable', 1;", ct);
    }

    // Due tomorrow / today / overdue reminders for every assignee, at most one of each per task per day.
    // A late task reminds daily for its first 3 days, then once a week. A new reminder replaces the unread older ones of the same task.
    // The creator hears once that a task became late. The dashboard server sends the same ones when no POS is open (PosReminderStore): change both.
    private async Task RemindAsync(DateTime today, CancellationToken ct)
    {
        using var scope = scopes.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        await LockRemindersAsync(db, ct);
        var tomorrow = today.AddDays(1);
        var since = today.ToUniversalTime();
        var due = await db.Set<WorkTask>().AsNoTracking()
            .Where(x => x.Status != WorkStatus.Done && x.Status != WorkStatus.Cancelled && x.DueDate != null && x.DueDate <= tomorrow)
            .Select(x => new
            {
                x.Id, x.DueDate,
                First = x.AssignedEmployee!.Status == EmployeeStatus.Active ? x.AssignedEmployee.UserId : null,
                Others = x.Assignees.Where(a => a.Employee!.Status == EmployeeStatus.Active).Select(a => a.Employee!.UserId).ToList(),
                Creator = db.Set<WorkTaskEntry>().Where(e => e.TaskId == x.Id && e.Kind == WorkEntryKind.Activity && e.Text == "TaskCreated")
                    .OrderBy(e => e.Id).Select(e => (int?)e.AuthorUserId).FirstOrDefault()
            }).ToListAsync(ct);
        if (due.Count == 0) return;
        var ids = due.Select(x => x.Id).ToList();
        var weekAgo = today.AddDays(-6).ToUniversalTime();
        var sent = await db.Set<WorkTaskNotification>().AsNoTracking()
            .Where(x => ids.Contains(x.TaskId) && (x.Message == "TaskLate"
                || (x.CreatedDate >= weekAgo && (x.Message == "TaskDueSoon" || x.Message == "TaskDueToday" || x.Message == "TaskOverdue"))))
            .Select(x => new { x.TaskId, x.RecipientUserId, x.Message, x.CreatedDate }).ToListAsync(ct);
        var unread = await db.Set<WorkTaskNotification>()
            .Where(x => ids.Contains(x.TaskId) && !x.IsRead && (x.Message == "TaskDueSoon" || x.Message == "TaskDueToday" || x.Message == "TaskOverdue"))
            .ToListAsync(ct);
        void Add(int taskId, int userId, string message, DateTime notBefore)
        {
            if (sent.Any(x => x.TaskId == taskId && x.RecipientUserId == userId && x.Message == message && x.CreatedDate >= notBefore)) return;
            if (message != "TaskLate")
                foreach (var old in unread.Where(x => x.TaskId == taskId && x.RecipientUserId == userId)) { old.IsRead = true; old.UpdatedDate = DateTime.UtcNow; }
            db.Set<WorkTaskNotification>().Add(new() { TaskId = taskId, RecipientUserId = userId, Message = message, CreatedDate = DateTime.UtcNow, UpdatedDate = DateTime.UtcNow });
        }
        foreach (var task in due)
        {
            var dueDay = task.DueDate!.Value.Date;
            var message = dueDay < today ? "TaskOverdue" : dueDay == today ? "TaskDueToday" : "TaskDueSoon";
            var assignees = task.Others.Append(task.First).OfType<int>().Distinct().ToList();
            var notBefore = dueDay < today.AddDays(-3) ? weekAgo : since;
            foreach (var userId in assignees) Add(task.Id, userId, message, notBefore);
            // Only tasks that became late in the last week, so old ones do not all arrive on the first day. A new due date counts again.
            if (dueDay < today && dueDay >= today.AddDays(-7) && task.Creator is int creator && !assignees.Contains(creator))
                Add(task.Id, creator, "TaskLate", dueDay.AddDays(1).ToUniversalTime());
        }
        await Commit(db, ct);
        if (transaction != null) await transaction.CommitAsync(ct);
    }

    // ---------------- Performance report ----------------
    // Tasks due in the period (or created in it when they have no due date), cancelled tasks left out.
    public async Task<IReadOnlyList<TaskPerformanceRow>> GetPerformanceAsync(DateTime from, DateTime to, CancellationToken ct = default)
    {
        Require("GoalsTasks.TeamTasks", PermissionLevel.View);
        var start = from.Date; var end = to.Date;
        if (end < start || (end - start).TotalDays > 366) throw new WorkValidationException("InvalidPeriod");
        using var scope = scopes.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var actor = await GetActor(db, ct);
        var createdFrom = start.ToUniversalTime(); var createdUntil = end.AddDays(1).ToUniversalTime();
        var rows = await VisibleTasks(db, actor).AsNoTracking()
            .Where(x => x.Status != WorkStatus.Cancelled
                && ((x.DueDate != null && x.DueDate >= start && x.DueDate <= end)
                    || (x.DueDate == null && x.CreatedDate >= createdFrom && x.CreatedDate < createdUntil)))
            .Select(x => new { x.AssignedEmployeeId, Name = x.AssignedEmployee!.FullName, x.Status, x.DueDate, x.CreatedDate, x.CompletedDate })
            .ToListAsync(ct);
        var today = DateTime.Today;
        return rows.GroupBy(x => new { x.AssignedEmployeeId, x.Name }).Select(g =>
        {
            var done = g.Where(x => x.Status == WorkStatus.Done).ToList();
            var onTime = done.Count(x => x.DueDate == null || (x.CompletedDate.HasValue && x.CompletedDate.Value.ToLocalTime().Date <= x.DueDate.Value.Date));
            var durations = done.Where(x => x.CompletedDate.HasValue).Select(x => (decimal)(x.CompletedDate!.Value - x.CreatedDate).TotalDays).ToList();
            var open = g.Count(x => x.Status != WorkStatus.Done);
            var overdue = g.Count(x => x.Status != WorkStatus.Done && x.DueDate.HasValue && x.DueDate.Value.Date < today);
            return new TaskPerformanceRow(g.Key.AssignedEmployeeId, g.Key.Name, g.Count(), done.Count, onTime, open, overdue,
                durations.Count == 0 ? null : Math.Round(Math.Max(0, durations.Average()), 1));
        }).OrderByDescending(x => x.CompletionPercent).ThenBy(x => x.Name).ToList();
    }
}
