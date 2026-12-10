using RaccoonWarehouse.Domain.Base;
using RaccoonWarehouse.Domain.Employees;

namespace RaccoonWarehouse.Domain.GoalsTasks;

public enum WorkStatus { ToDo, InProgress, Blocked, PendingReview, Done, Cancelled }
public enum WorkPriority { Low, Normal, High, Urgent }
public enum GoalMeasurement { TaskCompletion, NumericTarget }
public enum WorkEntryKind { Comment, Activity, Attachment }

public sealed class WorkGoal : BaseEntity
{
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public string? SuccessCriteria { get; set; }
    public int OwnerEmployeeId { get; set; }
    public Employee? OwnerEmployee { get; set; }
    public DateTime? DueDate { get; set; }
    public WorkPriority Priority { get; set; } = WorkPriority.Normal;
    public GoalMeasurement Measurement { get; set; }
    public decimal? TargetValue { get; set; }
    public decimal? CurrentValue { get; set; }
    public bool IsArchived { get; set; }
    public Guid Version { get; set; } = Guid.NewGuid();
}

public sealed class WorkTask : BaseEntity
{
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public int? GoalId { get; set; }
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
    public Guid Version { get; set; } = Guid.NewGuid();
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

public sealed record EmployeeTaskLookup(int Id, string Name);
public sealed record GoalProgress(WorkGoal Goal, int CompletedTasks, int TotalTasks, decimal Percent);
public sealed record TaskEntryView(int Id, int AuthorUserId, string? AuthorName, WorkEntryKind Kind, string Text, string? FileName, DateTime CreatedDate);
public sealed record TaskNotificationView(int Id, int TaskId, string Message, DateTime CreatedDate);
public sealed record GoalDraft(int Id, Guid Version, string Title, string? Description, string? SuccessCriteria,
    int OwnerEmployeeId, DateTime? DueDate, WorkPriority Priority, GoalMeasurement Measurement,
    decimal? TargetValue, decimal? CurrentValue, bool IsArchived);
public sealed record WorkTaskDraft(int Id, Guid Version, string Title, string? Description, int? GoalId,
    int? ParentTaskId, int AssignedEmployeeId, int? ReviewerEmployeeId, DateTime? DueDate, WorkPriority Priority);

// Stable error keys are translated by the desktop UI; persistence code does not depend on display text.
public sealed class WorkValidationException(string key) : Exception(key);
