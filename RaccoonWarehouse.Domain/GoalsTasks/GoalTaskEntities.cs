using RaccoonWarehouse.Domain.Base;
using RaccoonWarehouse.Domain.Employees;

namespace RaccoonWarehouse.Domain.GoalsTasks;

public enum WorkStatus { ToDo, InProgress, Blocked, PendingReview, Done, Cancelled }
public enum WorkPriority { Low, Normal, High, Urgent }
public enum GoalMeasurement { TaskCompletion, NumericTarget, SalesTarget }
// What a sales goal counts: the goal owner's branch, or the owner's own sales as cashier.
public enum GoalSalesScope { Branch, Employee }
public enum WorkRecurrence { Daily = 1, Weekly = 2, Monthly = 3 }
public enum WorkEntryKind { Comment, Activity, Attachment }

public sealed class WorkGoal : BaseEntity
{
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public string? SuccessCriteria { get; set; }
    public int OwnerEmployeeId { get; set; }
    public Employee? OwnerEmployee { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? DueDate { get; set; }
    public WorkPriority Priority { get; set; } = WorkPriority.Normal;
    public GoalMeasurement Measurement { get; set; }
    public int? MetricBranchId { get; set; }
    public int? MetricUserId { get; set; }
    public decimal? TargetValue { get; set; }
    public decimal? CurrentValue { get; set; }
    public bool IsArchived { get; set; }
    public Guid Version { get; set; } = Guid.NewGuid();
    public ICollection<WorkGoalOwner> Owners { get; set; } = new List<WorkGoalOwner>();
}

public sealed class WorkGoalOwner : BaseEntity
{
    public int GoalId { get; set; }
    public WorkGoal? Goal { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
}

public sealed class WorkTask : BaseEntity
{
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public int? GoalId { get; set; }
    public bool IsGoalCounter { get; set; }
    public WorkGoal? Goal { get; set; }
    public int? ParentTaskId { get; set; }
    public WorkTask? ParentTask { get; set; }
    public int AssignedEmployeeId { get; set; }
    public Employee? AssignedEmployee { get; set; }
    public int? ReviewerEmployeeId { get; set; }
    public Employee? ReviewerEmployee { get; set; }
    public WorkStatus Status { get; set; }
    public WorkPriority Priority { get; set; } = WorkPriority.Normal;
    public DateTime? DueDate { get; set; }
    public DateTime? CompletedDate { get; set; }
    public int? TemplateId { get; set; }
    public DateTime? OccurrenceDate { get; set; }
    public Guid Version { get; set; } = Guid.NewGuid();
    public ICollection<WorkTaskAssignee> Assignees { get; set; } = new List<WorkTaskAssignee>();
}

public sealed class WorkTaskAssignee : BaseEntity
{
    public int TaskId { get; set; }
    public WorkTask? Task { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
}

public sealed class WorkTaskEntry : BaseEntity
{
    public int TaskId { get; set; }
    public WorkTask? Task { get; set; }
    public int AuthorUserId { get; set; }
    public WorkEntryKind Kind { get; set; }
    public string Text { get; set; } = "";
    public string? FileName { get; set; }
    public byte[]? FileContent { get; set; }
}

public sealed class WorkTaskNotification : BaseEntity
{
    public int TaskId { get; set; }
    public WorkTask? Task { get; set; }
    public int RecipientUserId { get; set; }
    public string Message { get; set; } = "";
    public bool IsRead { get; set; }
}

public sealed class WorkTaskChecklistItem : BaseEntity
{
    public int TaskId { get; set; }
    public WorkTask? Task { get; set; }
    public string Text { get; set; } = "";
    public int SortOrder { get; set; }
    public bool IsDone { get; set; }
    public int? DoneByUserId { get; set; }
    public DateTime? DoneDate { get; set; }
}

// Recurring task: on each due day one task is created for every assignee.
public sealed class WorkTaskTemplate : BaseEntity
{
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public int? GoalId { get; set; }
    public WorkGoal? Goal { get; set; }
    public int? ReviewerEmployeeId { get; set; }
    public Employee? ReviewerEmployee { get; set; }
    public WorkPriority Priority { get; set; } = WorkPriority.Normal;
    public WorkRecurrence Recurrence { get; set; } = WorkRecurrence.Daily;
    // Bit 0 = Sunday ... bit 6 = Saturday. Daily: 0 means every day.
    public int WeekDays { get; set; }
    public int? DayOfMonth { get; set; }
    public int DueAfterDays { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public int CreatedByUserId { get; set; }
    public ICollection<WorkTaskTemplateAssignee> Assignees { get; set; } = new List<WorkTaskTemplateAssignee>();
    public ICollection<WorkTaskTemplateItem> Items { get; set; } = new List<WorkTaskTemplateItem>();
}

public sealed class WorkTaskTemplateAssignee : BaseEntity
{
    public int TemplateId { get; set; }
    public WorkTaskTemplate? Template { get; set; }
    public int EmployeeId { get; set; }
    public Employee? Employee { get; set; }
}

public sealed class WorkTaskTemplateItem : BaseEntity
{
    public int TemplateId { get; set; }
    public WorkTaskTemplate? Template { get; set; }
    public string Text { get; set; } = "";
    public int SortOrder { get; set; }
}

public sealed record EmployeeTaskLookup(int Id, string Name);
public sealed record GoalProgress(WorkGoal Goal, int CompletedTasks, int TotalTasks, decimal Percent);
// One line of the activity feed (latest updates). CreatedDate is UTC. File content is never loaded.
public sealed record ActivityFeedItem(int EntryId, int TaskId, string TaskTitle, WorkEntryKind Kind, string Text, string Author,
    DateTime CreatedDate, string? FileName);
public enum ActivityFilter { All, Status, Comments, Attachments, Checklist }
public sealed record TaskEntryView(int Id, int AuthorUserId, string? AuthorName, WorkEntryKind Kind, string Text, string? FileName, DateTime CreatedDate);
public sealed record TaskNotificationView(int Id, int TaskId, string Message, DateTime CreatedDate, string TaskTitle);
public sealed record GoalDraft(int Id, Guid Version, string Title, string? Description, string? SuccessCriteria,
    IReadOnlyList<int> OwnerEmployeeIds, DateTime? DueDate, WorkPriority Priority, GoalMeasurement Measurement,
    decimal? TargetValue, decimal? CurrentValue, bool IsArchived, DateTime? StartDate = null, GoalSalesScope SalesScope = GoalSalesScope.Branch);
public sealed record WorkTaskDraft(int Id, Guid Version, string Title, string? Description, int? GoalId,
    int? ParentTaskId, IReadOnlyList<int> AssignedEmployeeIds, int? ReviewerEmployeeId, DateTime? DueDate, WorkPriority Priority, bool IsGoalCounter = false,
    IReadOnlyList<string>? ChecklistItems = null);
public sealed record ChecklistItemView(int Id, string Text, bool IsDone, string? DoneBy, DateTime? DoneDate);
public sealed record WorkTemplateDraft(int Id, string Title, string? Description, int? GoalId, IReadOnlyList<int> AssigneeIds,
    int? ReviewerEmployeeId, WorkPriority Priority, WorkRecurrence Recurrence, int WeekDays, int? DayOfMonth, int DueAfterDays,
    DateTime StartDate, DateTime? EndDate, bool IsActive, IReadOnlyList<string> Items);
public sealed record TaskPerformanceRow(int EmployeeId, string Name, int Assigned, int Completed, int CompletedOnTime,
    int Open, int Overdue, decimal? AverageDays)
{
    public decimal CompletionPercent => Assigned == 0 ? 0 : Math.Round(100m * Completed / Assigned, 1);
    public decimal OnTimePercent => Completed == 0 ? 0 : Math.Round(100m * CompletedOnTime / Completed, 1);
}

// Stable error keys are translated by the desktop UI; persistence code does not depend on display text.
public sealed class WorkValidationException(string key) : Exception(key);
