using RaccoonWarehouse.Domain.GoalsTasks;
namespace RaccoonWarehouse.Core.GoalsTasks;

public interface IGoalsTasksService
{
    Task<bool> AddDemoDataAsync(bool english, CancellationToken ct = default);
    Task<IReadOnlyList<EmployeeTaskLookup>> GetEmployeesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<GoalProgress>> GetGoalsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<WorkTask>> GetTasksAsync(bool mine, string? search = null, WorkStatus? status = null, CancellationToken ct = default);
    Task<IReadOnlyList<WorkTask>> GetTasksAsync(TaskViewScope scope, string? search = null, WorkStatus? status = null, CancellationToken ct = default);
    Task<WorkTask> GetTaskAsync(int id, CancellationToken ct = default);
    Task<int> SaveGoalAsync(GoalDraft draft, CancellationToken ct = default);
    Task<int> SaveTaskAsync(WorkTaskDraft draft, CancellationToken ct = default);
    Task AdjustGoalCounterAsync(int taskId, Guid goalVersion, int delta, CancellationToken ct = default);
    Task SetGoalCounterAsync(int taskId, Guid goalVersion, decimal value, CancellationToken ct = default);
    Task<IReadOnlyList<WorkStatus>> GetAllowedStatusesAsync(int id, CancellationToken ct = default);
    Task ChangeStatusAsync(int id, Guid version, WorkStatus status, CancellationToken ct = default);
    Task<IReadOnlyList<TaskEntryView>> GetEntriesAsync(int taskId, CancellationToken ct = default);
    Task AddEntryAsync(int taskId, string text, string? fileName = null, byte[]? fileContent = null, CancellationToken ct = default);
    Task<byte[]> GetAttachmentAsync(int entryId, CancellationToken ct = default);
    // The newest 100 unread ones.
    Task<IReadOnlyList<TaskNotificationView>> GetNotificationsAsync(CancellationToken ct = default);
    // The current user's unread notifications of one task, or all of them when taskId is null.
    Task MarkNotificationsReadAsync(int? taskId, CancellationToken ct = default);
    Task<IReadOnlyList<WorkTask>> GetSubtasksAsync(int parentTaskId, CancellationToken ct = default);
    // Checklist inside a task. Done / submit for review need every item ticked.
    Task<IReadOnlyList<ChecklistItemView>> GetChecklistAsync(int taskId, CancellationToken ct = default);
    Task AddChecklistItemAsync(int taskId, string text, CancellationToken ct = default);
    Task SetChecklistItemAsync(int itemId, bool done, CancellationToken ct = default);
    Task RemoveChecklistItemAsync(int itemId, CancellationToken ct = default);
    // Latest updates on visible tasks, newest first. beforeEntryId pages back ("show more").
    Task<IReadOnlyList<ActivityFeedItem>> GetActivityAsync(DateTime fromLocalDate, ActivityFilter filter, int? employeeId,
        int? beforeEntryId, int take = 100, CancellationToken ct = default);
}
