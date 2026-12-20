using RaccoonWarehouse.Domain.GoalsTasks;
namespace RaccoonWarehouse.Core.GoalsTasks;

// Recurring tasks, due reminders and the task performance report.
public interface IWorkRoutineService
{
    Task<IReadOnlyList<WorkTaskTemplate>> GetTemplatesAsync(CancellationToken ct = default);
    Task<int> SaveTemplateAsync(WorkTemplateDraft draft, CancellationToken ct = default);
    // Creates today's recurring tasks and due / overdue reminders. Safe to call many times a day.
    Task<int> RunDailyAsync(CancellationToken ct = default);
    Task<IReadOnlyList<TaskPerformanceRow>> GetPerformanceAsync(DateTime from, DateTime to, CancellationToken ct = default);
}
