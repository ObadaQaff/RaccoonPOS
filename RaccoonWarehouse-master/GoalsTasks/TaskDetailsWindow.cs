using Microsoft.Win32;
using RaccoonWarehouse.Core.GoalsTasks;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.GoalsTasks;
using RaccoonWarehouse.Helpers.Localization;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.GoalsTasks;

public sealed class TaskDetailsWindow : Window
{
    private sealed record EntryRow(TaskEntryView Item)
    {
        public string Text => Item.Kind != WorkEntryKind.Activity
            ? Item.Text
            : Item.Text == "TaskCreated" ? UiText.T("تم إنشاء المهمة", "Task created") : WorkUi.Message(Item.Text);
        public string Author => string.IsNullOrWhiteSpace(Item.AuthorName) ? $"#{Item.AuthorUserId}" : Item.AuthorName;
        public string Date => Item.CreatedDate.ToLocalTime().ToString("dd/MM/yyyy hh:mm tt", System.Globalization.CultureInfo.InvariantCulture);
        public string? FileName => Item.FileName;
    }

    public TaskDetailsWindow(IGoalsTasksService service, IPermissionService permissions, IUserSession session, WorkTask task,
        Func<WorkTask?, WorkTask?, Task> editTask)
    {
        var shell = new WorkShell(this, UiText.T("تفاصيل المهمة", "Task Details"), 1180, 860);
        MinWidth = 900;
        MinHeight = 560;
        shell.Title.Text = task.Title;
        var number = new TextBlock { Foreground = WorkUi.Paint("#145477"), FontWeight = FontWeights.Bold };
        shell.HeaderEnd.Children.Add(new Border
        {
            Child = number, Background = WorkUi.Paint("#FFFFFF"), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 3, 10, 3), VerticalAlignment = VerticalAlignment.Center
        });

        // Two columns: the work on the start side, the task data on the end side.
        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(310) });
        var main = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
        var side = new StackPanel();
        Grid.SetColumn(side, 1);
        layout.Children.Add(main);
        layout.Children.Add(side);
        shell.Body.Children.Add(layout);

        // ---- Status ----
        var statusCard = shell.Card(UiText.T("الحالة", "Status"), main);
        var steps = new WrapPanel();
        statusCard.Children.Add(steps);
        var statusHint = new TextBlock
        {
            Text = UiText.T("اضغط على الحالة المحددة بالأزرق لنقل المهمة إليها.", "Click a status outlined in blue to move the task to it."),
            FontSize = 12, Foreground = WorkUi.Paint("#5B6B7A"), Margin = new Thickness(0, 2, 0, 0)
        };
        statusCard.Children.Add(statusHint);

        // ---- Description ----
        var descriptionCard = shell.Card(UiText.T("الوصف", "Description"), main);
        var description = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, Foreground = WorkUi.Paint("#1F2D3A") };
        descriptionCard.Children.Add(description);

        // ---- Checklist ----
        var checklistCard = shell.Card(UiText.T("قائمة الفحص", "Checklist"), main);
        var checklistTitle = (TextBlock)checklistCard.Children[0];
        var checklistItems = new StackPanel();
        checklistCard.Children.Add(checklistItems);
        var checklistAdd = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var newItem = WorkUi.Text(null, 300);
        newItem.SetResourceReference(StyleProperty, "Doc.InputBox");
        newItem.FontSize = 14;
        newItem.ToolTip = UiText.T("بند جديد", "New item");
        checklistCard.Children.Add(checklistAdd);

        // ---- Subtasks ----
        var subtasksCard = shell.Card(UiText.T("المهام الفرعية", "Subtasks"), main);
        var subtasks = new StackPanel();
        subtasksCard.Children.Add(subtasks);

        // ---- Comments and activity ----
        var timelineCard = shell.Card(UiText.T("التعليقات وسجل النشاط", "Comments and activity"), main);
        var commentPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        var comment = WorkUi.Text(null, 4000, true);
        comment.SetResourceReference(StyleProperty, "Doc.InputBox");
        comment.Height = double.NaN; comment.MinHeight = 76; comment.FontSize = 14; comment.VerticalContentAlignment = VerticalAlignment.Top;
        comment.ToolTip = UiText.T("اكتب تعليقاً", "Write a comment");
        commentPanel.Children.Add(comment);
        var commentButtons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        commentPanel.Children.Add(commentButtons);
        timelineCard.Children.Add(commentPanel);
        var timeline = new StackPanel();
        timelineCard.Children.Add(timeline);

        // ---- Task data ----
        var info = shell.Card(UiText.T("بيانات المهمة", "Task data"), side);
        var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        info.Children.Add(chips);
        TextBlock Meta(string label)
        {
            var caption = new TextBlock { Text = label, Margin = new Thickness(0, 10, 0, 2) };
            caption.SetResourceReference(StyleProperty, "Doc.FieldLabel");
            info.Children.Add(caption);
            var value = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = WorkUi.Paint("#1F2D3A") };
            info.Children.Add(value);
            return value;
        }
        var ownerText = Meta(UiText.T("الموظف المسؤول", "Assignee"));
        var reviewerText = Meta(UiText.T("المراجع", "Reviewer"));
        var goalText = Meta(UiText.T("الهدف", "Goal"));
        var dueText = Meta(UiText.T("تاريخ الاستحقاق", "Due date"));

        Button editButton = null!, subtaskButton = null!, cancelButton = null!;

        async Task ChangeStatus(WorkStatus target)
        {
            await shell.Save(() => service.ChangeStatusAsync(task.Id, task.Version, target));
            await Reload();
        }

        async Task Reload()
        {
            task = await shell.Load(() => service.GetTaskAsync(task.Id));
            var allowedStatuses = await shell.Load(() => service.GetAllowedStatusesAsync(task.Id));
            var entryRows = (await shell.Load(() => service.GetEntriesAsync(task.Id))).Select(x => new EntryRow(x)).ToList();
            var children = await shell.Load(() => service.GetSubtasksAsync(task.Id));
            var checks = await shell.Load(() => service.GetChecklistAsync(task.Id));

            Title = task.Title;
            shell.Title.Text = task.Title;
            shell.SetSubtitle(task.ParentTask != null ? UiText.T("مهمة فرعية من: ", "Subtask of: ") + task.ParentTask.Title : null);
            number.Text = $"#{task.Id}";
            description.Text = string.IsNullOrWhiteSpace(task.Description) ? UiText.T("لا يوجد وصف للمهمة.", "No task description.") : task.Description;

            // Status bar: current = filled, allowed = blue outline (clickable), the rest = grey.
            steps.Children.Clear();
            if (task.Status == WorkStatus.Cancelled)
                steps.Children.Add(WorkUi.Chip(WorkUi.Status(WorkStatus.Cancelled), WorkUi.StatusColors(WorkStatus.Cancelled)));
            var canMove = false;
            foreach (var step in Enum.GetValues<WorkStatus>().Where(x => x != WorkStatus.Cancelled))
            {
                var current = step == task.Status;
                var allowed = !current && allowedStatuses.Contains(step);
                canMove |= allowed;
                var pill = new Button { Content = WorkUi.Status(step), IsEnabled = allowed };
                pill.SetResourceReference(StyleProperty, "Work.StepButton");
                if (current)
                {
                    pill.Background = WorkUi.Paint("#2478D4"); pill.BorderBrush = WorkUi.Paint("#1E6A9E"); pill.Foreground = WorkUi.Paint("#FFFFFF");
                }
                else if (allowed)
                {
                    pill.Background = WorkUi.Paint("#FFFFFF"); pill.BorderBrush = WorkUi.Paint("#2478D4"); pill.Foreground = WorkUi.Paint("#2478D4");
                    pill.Cursor = System.Windows.Input.Cursors.Hand;
                    var target = step;
                    pill.Click += async (_, _) => await WorkUi.RunUi(this, () => ChangeStatus(target));
                }
                steps.Children.Add(pill);
            }
            statusHint.Visibility = canMove ? Visibility.Visible : Visibility.Collapsed;

            // Checklist: the assignee ticks items; a manager also adds and removes them.
            var canManage = permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.Manage);
            var myAssignee = session.CurrentUserId.HasValue && task.AssignedEmployee?.UserId == session.CurrentUserId;
            var editable = task.Status is not (WorkStatus.Done or WorkStatus.Cancelled or WorkStatus.PendingReview);
            var canTick = editable && (canManage || (myAssignee && permissions.HasPermission("GoalsTasks.MyTasks", PermissionLevel.Manage)));
            checklistItems.Children.Clear();
            checklistTitle.Text = UiText.T("قائمة الفحص", "Checklist") + (checks.Count > 0 ? $"  ({checks.Count(x => x.IsDone)}/{checks.Count})" : "");
            foreach (var check in checks)
            {
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                if (canManage && editable)
                {
                    var itemId = check.Id;
                    var remove = shell.AddButton(new StackPanel(), "×", "Work.SmallGhostButton", async () =>
                    {
                        await shell.Save(() => service.RemoveChecklistItemAsync(itemId));
                        await Reload();
                    });
                    ((Panel)remove.Parent).Children.Remove(remove);
                    remove.ToolTip = UiText.T("حذف البند", "Remove item");
                    DockPanel.SetDock(remove, Dock.Right);
                    row.Children.Add(remove);
                }
                var box = new CheckBox
                {
                    IsChecked = check.IsDone, IsEnabled = canTick, VerticalContentAlignment = VerticalAlignment.Center,
                    Content = new TextBlock
                    {
                        Text = check.Text + (check.IsDone && check.DoneBy != null ? $"   ·   {check.DoneBy}" : ""),
                        TextWrapping = TextWrapping.Wrap, FontSize = 14,
                        Foreground = WorkUi.Paint(check.IsDone ? "#5B6B7A" : "#1F2D3A"),
                        TextDecorations = check.IsDone ? TextDecorations.Strikethrough : null
                    }
                };
                var id = check.Id;
                box.Click += async (_, _) => await WorkUi.RunUi(this, async () =>
                {
                    await shell.Save(() => service.SetChecklistItemAsync(id, box.IsChecked == true));
                    await Reload();
                });
                row.Children.Add(box);
                checklistItems.Children.Add(row);
            }
            checklistAdd.Visibility = canManage && editable ? Visibility.Visible : Visibility.Collapsed;
            ((FrameworkElement)checklistCard.Parent).Visibility = checks.Count > 0 || (canManage && editable) ? Visibility.Visible : Visibility.Collapsed;

            // Task data
            chips.Children.Clear();
            chips.Children.Add(WorkUi.Chip(WorkUi.Priority(task.Priority), WorkUi.PriorityColors(task.Priority)));
            var overdue = task.DueDate?.Date < DateTime.Today && task.Status is not (WorkStatus.Done or WorkStatus.Cancelled);
            if (overdue) chips.Children.Add(WorkUi.Chip(UiText.T("متأخرة", "Overdue"), ("#C62828", "#FDE8E8")));
            var names = task.Assignees.Select(x => x.Employee?.FullName).Prepend(task.AssignedEmployee?.FullName)
                .Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToList();
            ownerText.Text = names.Count > 0 ? string.Join(UiText.T("، ", ", "), names) : UiText.T("غير محدد", "Not assigned");
            reviewerText.Text = task.ReviewerEmployee?.FullName ?? UiText.T("بدون مراجع", "No reviewer");
            goalText.Text = task.Goal?.Title ?? UiText.T("مهمة مستقلة", "Standalone task");
            dueText.Text = WorkUi.Date(task.DueDate);
            dueText.Foreground = WorkUi.Paint(overdue ? "#C62828" : "#1F2D3A");

            // Subtasks: each row opens the subtask.
            subtasks.Children.Clear();
            ((FrameworkElement)subtasksCard.Parent).Visibility = children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var child in children)
            {
                var row = new DockPanel();
                var chip = WorkUi.Chip(WorkUi.Status(child.Status), WorkUi.StatusColors(child.Status));
                chip.Margin = new Thickness(8, 0, 0, 0);
                DockPanel.SetDock(chip, Dock.Right);
                row.Children.Add(chip);
                var text = new StackPanel();
                text.Children.Add(new TextBlock { Text = $"#{child.Id}  {child.Title}", FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap });
                text.Children.Add(new TextBlock
                {
                    Text = string.Join("   ·   ", new[] { child.AssignedEmployee?.FullName, child.DueDate.HasValue ? WorkUi.Date(child.DueDate) : null }.Where(x => !string.IsNullOrWhiteSpace(x))),
                    FontSize = 12, Foreground = WorkUi.Paint("#5B6B7A")
                });
                row.Children.Add(text);
                var open = new Button { Content = row, Margin = new Thickness(0, 0, 0, 6) };
                open.SetResourceReference(StyleProperty, "Work.CardButton");
                var childId = child.Id;
                open.Click += async (_, _) => await WorkUi.RunUi(this, async () =>
                {
                    var detail = await shell.Load(() => service.GetTaskAsync(childId));
                    new TaskDetailsWindow(service, permissions, session, detail, editTask) { Owner = this }.ShowDialog();
                    await Reload();
                });
                subtasks.Children.Add(open);
            }

            // Timeline, newest first.
            timeline.Children.Clear();
            if (entryRows.Count == 0)
                timeline.Children.Add(new TextBlock { Text = UiText.T("لا يوجد نشاط بعد.", "No activity yet."), Foreground = WorkUi.Paint("#8A9AA5"), FontSize = 13 });
            foreach (var entry in entryRows)
            {
                var item = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
                var head = new WrapPanel();
                head.Children.Add(new TextBlock { Text = entry.Author, FontWeight = FontWeights.Bold, FontSize = 13, Foreground = WorkUi.Paint("#1F2D3A") });
                head.Children.Add(new TextBlock { Text = entry.Date, FontSize = 12, Foreground = WorkUi.Paint("#5B6B7A"), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                item.Children.Add(head);
                var activity = entry.Item.Kind == WorkEntryKind.Activity;
                if (!string.IsNullOrWhiteSpace(entry.Text))
                    item.Children.Add(new TextBlock
                    {
                        Text = entry.Text, TextWrapping = TextWrapping.Wrap, FontSize = activity ? 13 : 14,
                        Foreground = WorkUi.Paint(activity ? "#5B6B7A" : "#1F2D3A"), Margin = new Thickness(0, 2, 0, 0)
                    });
                if (entry.FileName != null)
                {
                    var file = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
                    file.Children.Add(new TextBlock { Text = entry.FileName, Foreground = WorkUi.Paint("#2478D4"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
                    var entryId = entry.Item.Id;
                    var fileName = entry.FileName;
                    shell.AddButton(file, UiText.T("حفظ المرفق", "Save attachment"), "Work.SmallGhostButton", async () =>
                    {
                        var picker = new SaveFileDialog { FileName = Path.GetFileName(fileName) };
                        if (picker.ShowDialog(this) != true) return;
                        var content = await shell.Load(() => service.GetAttachmentAsync(entryId));
                        await File.WriteAllBytesAsync(picker.FileName, content);
                    });
                    item.Children.Add(file);
                }
                item.Children.Add(new Border { Height = 1, Background = WorkUi.Paint("#EEF2F6"), Margin = new Thickness(0, 10, 0, 0) });
                timeline.Children.Add(item);
            }

            // What this user may do (the service checks again on every action).
            var manager = permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.Manage);
            var actorId = session.CurrentUserId;
            var assignee = actorId.HasValue && task.AssignedEmployee?.UserId == actorId.Value;
            var reviewer = actorId.HasValue && task.ReviewerEmployee?.UserId == actorId.Value;
            var myManage = permissions.HasPermission("GoalsTasks.MyTasks", PermissionLevel.Manage);
            var canComment = manager || (myManage && (assignee || reviewer));
            var open2 = task.Status is not (WorkStatus.Done or WorkStatus.Cancelled or WorkStatus.PendingReview);
            editButton.Visibility = manager && open2 ? Visibility.Visible : Visibility.Collapsed;
            subtaskButton.Visibility = manager && open2 ? Visibility.Visible : Visibility.Collapsed;
            cancelButton.Visibility = task.Status != WorkStatus.Cancelled && allowedStatuses.Contains(WorkStatus.Cancelled) ? Visibility.Visible : Visibility.Collapsed;
            commentPanel.Visibility = canComment ? Visibility.Visible : Visibility.Collapsed;
        }

        // ---- Checklist add row ----
        var addItem = shell.AddButton(checklistAdd, UiText.T("إضافة بند", "Add item"), "Work.SmallButton", async () =>
        {
            var text = newItem.Text;
            await shell.Save(() => service.AddChecklistItemAsync(task.Id, text));
            newItem.Clear();
            await Reload();
        });
        addItem.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(addItem, Dock.Right);
        checklistAdd.Children.Remove(addItem);
        checklistAdd.Children.Add(addItem);
        checklistAdd.Children.Add(newItem);

        // ---- Comment buttons ----
        shell.AddButton(commentButtons, UiText.T("إضافة تعليق", "Add comment"), "Work.SmallButton", async () =>
        {
            var text = comment.Text;
            await shell.Save(() => service.AddEntryAsync(task.Id, text));
            comment.Clear();
            await Reload();
        });
        shell.AddButton(commentButtons, UiText.T("إرفاق ملف", "Attach file"), "Work.SmallGhostButton", async () =>
        {
            var picker = new OpenFileDialog();
            if (picker.ShowDialog(this) != true) return;
            if (new FileInfo(picker.FileName).Length > 5 * 1024 * 1024) throw new WorkValidationException("InvalidEntry");
            var content = await File.ReadAllBytesAsync(picker.FileName);
            var text = comment.Text;
            await shell.Save(() => service.AddEntryAsync(task.Id, text, Path.GetFileName(picker.FileName), content));
            comment.Clear();
            await Reload();
        });

        // ---- Bottom bar ----
        editButton = shell.Action(UiText.T("تعديل المهمة", "Edit task"), "Work.ActionButton", async () => { await editTask(task, null); await Reload(); });
        subtaskButton = shell.Action(UiText.T("إضافة مهمة فرعية", "Add subtask"), "Work.ActionGhostButton", async () => { await editTask(null, task); await Reload(); });
        shell.Action(UiText.T("تحديث", "Refresh"), "Work.ActionGhostButton", Reload);
        cancelButton = shell.Action(UiText.T("إلغاء المهمة", "Cancel task"), "Work.ActionDangerButton", async () =>
        {
            var answer = MessageBox.Show(this,
                UiText.T("هل تريد إلغاء هذه المهمة؟", "Cancel this task?"),
                UiText.T("إلغاء المهمة", "Cancel task"), MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Yes) await ChangeStatus(WorkStatus.Cancelled);
        });
        shell.Action(UiText.T("إغلاق", "Close"), "Work.ActionGhostButton", () => { Close(); return Task.CompletedTask; });
        editButton.Visibility = subtaskButton.Visibility = cancelButton.Visibility = Visibility.Collapsed;

        Loaded += async (_, _) => await WorkUi.RunUi(this, Reload);
    }
}
