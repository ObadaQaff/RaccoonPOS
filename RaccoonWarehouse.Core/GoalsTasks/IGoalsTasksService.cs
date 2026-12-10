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
    Task ChangeStatusAsync(int id, Guid version, WorkStatus status, CancellationToken ct = default);
    Task<IReadOnlyList<TaskEntryView>> GetEntriesAsync(int taskId, CancellationToken ct = default);
    Task AddEntryAsync(int taskId, string text, string? fileName = null, byte[]? fileContent = null, CancellationToken ct = default);
    Task<byte[]> GetAttachmentAsync(int entryId, CancellationToken ct = default);
    Task<IReadOnlyList<TaskNotificationView>> GetNotificationsAsync(CancellationToken ct = default);
    Task MarkNotificationReadAsync(int id, CancellationToken ct = default);
}
