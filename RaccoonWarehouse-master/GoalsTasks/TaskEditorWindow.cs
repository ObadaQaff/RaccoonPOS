using RaccoonWarehouse.Core.GoalsTasks;
using RaccoonWarehouse.Domain.GoalsTasks;
using RaccoonWarehouse.Helpers.Localization;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.GoalsTasks;

public sealed class TaskEditorWindow : Window
{
    public TaskEditorWindow(IGoalsTasksService service, IReadOnlyList<EmployeeTaskLookup> employees, IReadOnlyList<GoalProgress> goals,
        IReadOnlyList<WorkTask> tasks, WorkTask? task, WorkTask? parent)
    {
        WorkUi.Prepare(this, UiText.T("تفاصيل المهمة", "Task Details")); var panel = WorkUi.Form(this);
        var title = WorkUi.Field(panel, UiText.T("العنوان", "Title"), WorkUi.Text(task?.Title, 200));
        var description = WorkUi.Field(panel, UiText.T("الوصف", "Description"), WorkUi.Text(task?.Description, 4000, true));
        var employee = WorkUi.Field(panel, UiText.T("الموظف المسؤول", "Assignee"), WorkUi.Choices(employees.Select(x => new WorkUi.Option<int>(x.Id, x.Name)), task?.AssignedEmployeeId ?? 0));
        var reviewers = new List<WorkUi.Option<int?>> { new(null, UiText.T("بدون مراجعة", "No review required")) };
        reviewers.AddRange(employees.Select(x => new WorkUi.Option<int?>(x.Id, x.Name)));
        var reviewer = WorkUi.Field(panel, UiText.T("المراجع", "Reviewer"), WorkUi.Choices(reviewers, task?.ReviewerEmployeeId));
        var goalOptions = new List<WorkUi.Option<int?>> { new(null, UiText.T("مهمة مستقلة", "Standalone task")) };
        goalOptions.AddRange(goals.Where(x => !x.Goal.IsArchived).Select(x => new WorkUi.Option<int?>(x.Goal.Id, x.Goal.Title)));
        if (task?.GoalId is int existing && goalOptions.All(x => x.Value != existing)) goalOptions.Add(new(existing, task.Goal?.Title ?? $"#{existing}"));
        var goal = WorkUi.Field(panel, UiText.T("الأهداف", "Goals"), WorkUi.Choices(goalOptions, task?.GoalId ?? parent?.GoalId));
        var parents = new List<WorkUi.Option<int?>> { new(null, UiText.T("مهمة رئيسية", "Top-level task")) };
        parents.AddRange(tasks.Where(x => x.ParentTaskId == null && x.Id != task?.Id).Select(x => new WorkUi.Option<int?>(x.Id, $"#{x.Id} — {x.Title}")));
        var parentBox = WorkUi.Field(panel, UiText.T("المهمة الرئيسية", "Parent task"), WorkUi.Choices(parents, task?.ParentTaskId ?? parent?.Id));
        if (task != null || parent != null) { goal.IsEnabled = false; parentBox.IsEnabled = false; }
        else parentBox.SelectionChanged += (_, _) =>
        {
            var chosen = tasks.SingleOrDefault(x => x.Id == (parentBox.SelectedValue as int?));
            if (chosen != null) { goal.SelectedValue = chosen.GoalId; goal.IsEnabled = false; }
            else goal.IsEnabled = true;
        };
        var due = WorkUi.Field(panel, UiText.T("تاريخ الاستحقاق", "Due date"), new DatePicker { SelectedDate = task?.DueDate });
        var priority = WorkUi.Field(panel, UiText.T("الأولوية", "Priority"), WorkUi.Priorities(task?.Priority ?? WorkPriority.Normal));
        WorkUi.Button(panel, UiText.T("حفظ", "Save"), async () =>
        {
            await service.SaveTaskAsync(new(task?.Id ?? 0, task?.Version ?? Guid.Empty, title.Text, description.Text,
                goal.SelectedValue as int?, parentBox.SelectedValue as int?, employee.SelectedValue is int id ? id : 0,
                reviewer.SelectedValue as int?, due.SelectedDate, (WorkPriority)priority.SelectedValue));
            DialogResult = true;
        }, this);
    }
}
