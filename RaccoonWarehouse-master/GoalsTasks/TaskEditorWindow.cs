using RaccoonWarehouse.Core.GoalsTasks;
using RaccoonWarehouse.Domain.GoalsTasks;
using RaccoonWarehouse.Helpers.Localization;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.GoalsTasks;

public sealed class TaskEditorWindow : Window
{
    public TaskEditorWindow(IGoalsTasksService service, IReadOnlyList<EmployeeTaskLookup> employees, IReadOnlyList<GoalProgress> goals,
        IReadOnlyList<WorkTask> tasks, WorkTask? task, WorkTask? parent, int? fixedGoalId = null)
    {
        var heading = task != null ? UiText.T("تعديل المهمة", "Edit task")
            : parent != null ? UiText.T("إضافة مهمة فرعية", "Add subtask")
            : UiText.T("إضافة مهمة", "Add task");
        var shell = new WorkShell(this, heading, 860, 800);
        MinWidth = 620;
        if (task != null) shell.SetSubtitle($"#{task.Id} — {task.Title}");
        else if (parent != null) shell.SetSubtitle($"#{parent.Id} — {parent.Title}");

        // ---- Task ----
        var basics = shell.Card(UiText.T("بيانات المهمة", "Task details"));
        var title = WorkUi.DocField(basics, UiText.T("العنوان", "Title"), WorkUi.Text(task?.Title, 200));
        var description = WorkUi.DocField(basics, UiText.T("الوصف", "Description"), WorkUi.Text(task?.Description, 4000, true));

        // ---- People ----
        var people = shell.Card(UiText.T("الإسناد", "Assignment"));
        var selectedAssigneeIds = task is null
            ? Array.Empty<int>()
            : task.Assignees.Select(x => x.EmployeeId).Append(task.AssignedEmployeeId).Distinct().ToArray();
        var assigneeOptions = employees.Select(x => new WorkUi.Option<int>(x.Id, x.Name)).ToList();
        if (task is not null)
        {
            foreach (var id in selectedAssigneeIds.Where(id => employees.All(x => x.Id != id)))
            {
                var name = id == task.AssignedEmployeeId ? task.AssignedEmployee?.FullName
                    : task.Assignees.FirstOrDefault(x => x.EmployeeId == id)?.Employee?.FullName;
                assigneeOptions.Add(new WorkUi.Option<int>(id, name ?? $"#{id}"));
            }
        }
        var assignees = WorkUi.CheckList(assigneeOptions, selectedAssigneeIds);
        WorkUi.DocField(people, UiText.T("الموظفون المسؤولون", "Assignees"), assignees.Box);
        var reviewers = new List<WorkUi.Option<int?>> { new(null, UiText.T("بدون مراجعة", "No review required")) };
        reviewers.AddRange(employees.Select(x => new WorkUi.Option<int?>(x.Id, x.Name)));
        var reviewer = WorkUi.DocField(people, UiText.T("المراجع", "Reviewer"), WorkUi.Choices(reviewers, task?.ReviewerEmployeeId));

        // ---- Goal and schedule ----
        var link = shell.Card(UiText.T("الهدف والموعد", "Goal and schedule"));
        var pairs = WorkUi.Columns(link, 2);
        void Fit() => pairs.Columns = ActualWidth < 640 ? 1 : 2;
        SizeChanged += (_, _) => Fit();
        var goalOptions = new List<WorkUi.Option<int?>> { new(null, UiText.T("مهمة مستقلة", "Standalone task")) };
        goalOptions.AddRange(goals.Where(x => !x.Goal.IsArchived).Select(x => new WorkUi.Option<int?>(x.Goal.Id, x.Goal.Title)));
        if (task?.GoalId is int existing && goalOptions.All(x => x.Value != existing)) goalOptions.Add(new(existing, task.Goal?.Title ?? $"#{existing}"));
        var goal = WorkUi.DocField(WorkUi.Cell(pairs), UiText.T("الهدف", "Goal"), WorkUi.Choices(goalOptions, task?.GoalId ?? parent?.GoalId ?? fixedGoalId));
        var parentBox = WorkUi.DocField(WorkUi.Cell(pairs), UiText.T("المهمة الرئيسية", "Parent task"), WorkUi.Choices(Array.Empty<WorkUi.Option<int?>>(), task?.ParentTaskId ?? parent?.Id));
        void UpdateParents(int? selectedParentId)
        {
            var goalId = goal.SelectedValue as int?;
            var parents = new List<WorkUi.Option<int?>> { new(null, UiText.T("مهمة رئيسية", "Top-level task")) };
            parents.AddRange(tasks.Where(x => x.ParentTaskId == null && x.Id != task?.Id && x.GoalId == goalId)
                .Select(x => new WorkUi.Option<int?>(x.Id, $"#{x.Id} — {x.Title}")));
            if (task != null && selectedParentId.HasValue && parents.All(x => x.Value != selectedParentId))
                parents.Add(new(selectedParentId, $"#{selectedParentId} — {task.ParentTask?.Title ?? ""}"));
            parentBox.ItemsSource = parents;
            parentBox.SelectedValue = parents.Any(x => x.Value == selectedParentId) ? selectedParentId : null;
        }
        UpdateParents(task?.ParentTaskId ?? parent?.Id);
        goal.SelectionChanged += (_, _) => UpdateParents(null);
        if (task != null || parent != null) { goal.IsEnabled = false; parentBox.IsEnabled = false; }
        else if (fixedGoalId.HasValue) goal.IsEnabled = false;
        var due = WorkUi.DocField(WorkUi.Cell(pairs), UiText.T("تاريخ الاستحقاق", "Due date"), new DatePicker { SelectedDate = task?.DueDate });
        var priority = WorkUi.DocField(WorkUi.Cell(pairs), UiText.T("الأولوية", "Priority"), WorkUi.Priorities(task?.Priority ?? WorkPriority.Normal));
        var counter = WorkUi.DocField(link, UiText.T("عداد الهدف الرقمي", "Numeric goal counter"),
            new CheckBox { Content = UiText.T("هذه المهمة تحدّث عداد الهدف", "This task updates the goal counter"), IsChecked = task?.IsGoalCounter ?? false });

        // ---- Checklist (new tasks; an existing task's checklist is edited in its details) ----
        TextBox? checklist = null;
        if (task == null)
        {
            var checks = shell.Card(UiText.T("قائمة الفحص", "Checklist"));
            checklist = WorkUi.DocField(checks, UiText.T("بند في كل سطر (اختياري). لا تكتمل المهمة قبل تأشير كل البنود.", "One item per line (optional). The task cannot be completed until every item is ticked."),
                WorkUi.Text(null, 15000, true));
        }

        // ---- Actions ----
        shell.Action(UiText.T("حفظ", "Save"), "Work.ActionButton", async () =>
        {
            await shell.Load(() => service.SaveTaskAsync(new(task?.Id ?? 0, task?.Version ?? Guid.Empty, title.Text, description.Text,
                goal.SelectedValue as int?, parentBox.SelectedValue as int?, assignees.Read(),
                reviewer.SelectedValue as int?, due.SelectedDate, (WorkPriority)priority.SelectedValue, counter.IsChecked == true,
                checklist?.Text.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList())));
            DialogResult = true;
        });
        shell.Action(UiText.T("إلغاء", "Cancel"), "Work.ActionGhostButton", () => { Close(); return Task.CompletedTask; });
        Loaded += (_, _) => { Fit(); title.Focus(); };
    }
}
