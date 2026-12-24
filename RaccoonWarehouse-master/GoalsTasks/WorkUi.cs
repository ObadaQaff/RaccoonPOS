using RaccoonWarehouse.Domain.GoalsTasks;
using RaccoonWarehouse.Helpers;
using RaccoonWarehouse.Helpers.Localization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Data;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace RaccoonWarehouse.GoalsTasks;

internal static class WorkUi
{
    internal sealed record Option<T>(T Value, string Label)
    {
        public override string ToString() => Label;
    }
    internal static string Status(WorkStatus value) => value switch
    {
        WorkStatus.ToDo => UiText.T("للعمل", "To do"),
        WorkStatus.InProgress => UiText.T("قيد التنفيذ", "In progress"),
        WorkStatus.Blocked => UiText.T("متوقفة بعائق", "Blocked"),
        WorkStatus.PendingReview => UiText.T("بانتظار المراجعة", "Pending review"),
        WorkStatus.Done => UiText.T("مكتملة", "Done"),
        WorkStatus.Cancelled => UiText.T("ملغاة", "Cancelled"), _ => ""
    };
    internal static string Priority(WorkPriority value) => value switch
    {
        WorkPriority.Low => UiText.T("منخفضة", "Low"), WorkPriority.Normal => UiText.T("عادية", "Normal"),
        WorkPriority.High => UiText.T("عالية", "High"), WorkPriority.Urgent => UiText.T("عاجلة", "Urgent"), _ => ""
    };
    internal static string Message(string key) => key.StartsWith("Status:", StringComparison.Ordinal)
        ? FormatStatusActivity(key)
        : key.StartsWith("Counter:", StringComparison.Ordinal)
        ? FormatCounterActivity(key)
        : key.StartsWith("Checklist", StringComparison.Ordinal)
        ? FormatChecklistActivity(key)
        : key switch
    {
        "AccessDenied" => UiText.T("تم رفض الوصول.", "Access was denied."),
        "EmployeeAccountRequired" => UiText.T("يجب ربط حسابك بموظف نشط أولاً.", "Link your account to an active employee first."),
        "NotFound" => UiText.T("السجل غير موجود أو غير متاح لك.", "The record is missing or outside your access."),
        "ChangedElsewhere" => UiText.T("تم تعديل السجل بواسطة مستخدم آخر. أعد فتحه قبل الحفظ.", "Another user changed this record. Reopen it before saving."),
        "InvalidText" => UiText.T("أدخل عنواناً لا يتجاوز 200 حرف ووصفاً لا يتجاوز 4000 حرف.", "Enter a title up to 200 characters and a description up to 4000 characters."),
        "InvalidGoal" => UiText.T("تحقق من الهدف وقياسه. يجب أن يكون الهدف نشطاً والقيمة المستهدفة موجبة.", "Check the goal and its measurement. The goal must be active and the numeric target positive."),
        "CounterGoalRequired" => UiText.T("يجب ربط العداد بهدف رقمي نشط.", "The counter must be linked to an active numeric goal."),
        "CounterAlreadyAssigned" => UiText.T("توجد مهمة أخرى مسؤولة عن عداد هذا الهدف.", "Another task already controls this goal's counter."),
        "InvalidCounterValue" => UiText.T("أدخل رقماً صالحاً غير سالب، حتى 6 منازل عشرية.", "Enter a valid non-negative number with up to 6 decimal places."),
        "EmployeeOutsideTeam" => UiText.T("اختر موظفاً نشطاً ضمن فرعك.", "Choose an active employee in your branch."),
        "SelfReview" => UiText.T("يجب أن يكون المراجع مختلفاً عن الموظف المسؤول.", "The reviewer must be different from the assignee."),
        "GoalOwnerLocked" => UiText.T("لا يمكن تغيير مالك هدف مرتبط بمهام.", "The owner of a goal with tasks cannot be changed."),
        "OpenTasks" => UiText.T("أكمل أو ألغ المهام المفتوحة قبل أرشفة الهدف.", "Complete or cancel open tasks before archiving the goal."),
        "HierarchyLocked" => UiText.T("لا يمكن نقل مهمة موجودة إلى هدف أو مهمة رئيسية أخرى.", "An existing task cannot be moved to another goal or parent."),
        "ReopenFirst" => UiText.T("أعد المهمة إلى قيد التنفيذ قبل تعديلها.", "Return the task to In progress before editing it."),
        "InvalidParent" => UiText.T("اختر مهمة رئيسية مفتوحة ضمن الهدف نفسه. يسمح بمستوى واحد للمهام الفرعية.", "Choose an open parent in the same goal. Only one subtask level is allowed."),
        "ReopenParent" => UiText.T("أعد فتح المهمة الرئيسية أولاً.", "Reopen the parent task first."),
        "OpenSubtasks" => UiText.T("أكمل أو ألغ المهام الفرعية المفتوحة أولاً.", "Complete or cancel open subtasks first."),
        "InvalidReview" => UiText.T("تحقق من المراجع وحالة المهمة. يمكن اعتماد المهمة أو إعادتها للتنفيذ.", "Check the reviewer and status. Submitted work can be approved or returned to In progress."),
        "ReviewRequired" => UiText.T("أرسل المهمة للمراجعة ليعتمدها المراجع المحدد.", "Submit the task for its designated reviewer to approve."),
        "InvalidStatus" => UiText.T("حالة المهمة غير صحيحة.", "Invalid task status."),
        "DatabaseUpdateFailed" => UiText.T("تعذر حفظ الحالة. تحقق من تحديث قاعدة بيانات المهام ثم أعد المحاولة.", "The status could not be saved. Update the Goals & Tasks database schema and try again."),
        "InvalidEntry" => UiText.T("أدخل تعليقاً حتى 4000 حرف أو مرفقاً حتى 5 ميجابايت.", "Enter a comment up to 4000 characters or an attachment up to 5 MB."),
        "TaskCreated" => UiText.T("تم إنشاء المهمة", "Task created"),
        "TaskUpdated" => UiText.T("تم تعديل المهمة", "Task updated"),
        "TaskAssigned" => UiText.T("تم إسناد مهمة إليك", "A task was assigned to you"),
        "TaskStatusChanged" => UiText.T("تم تغيير حالة مهمة", "Task status changed"),
        "TaskDueSoon" => UiText.T("موعد مهمة غداً", "A task is due tomorrow"),
        "TaskCommented" => UiText.T("تعليق جديد على مهمة", "New comment on a task"),
        "TaskOverdue" => UiText.T("مهمة متأخرة عن موعدها", "A task is overdue"),
        "TaskDueToday" => UiText.T("مهمة موعدها اليوم", "A task is due today"),
        "TaskLate" => UiText.T("تأخرت مهمة أنشأتها", "A task you created is late"),
        "TaskReviewRequested" => UiText.T("مهمة بانتظار مراجعتك", "A task is waiting for your review"),
        "TaskApproved" => UiText.T("تم اعتماد مهمتك", "Your task was approved"),
        "TaskReturned" => UiText.T("أُعيدت مهمتك للتنفيذ", "Your task was returned to you"),
        "TaskCompleted" => UiText.T("أُنجزت مهمة أنشأتها", "A task you created was completed"),
        "TaskBlocked" => UiText.T("تعطلت مهمة أنشأتها", "A task you created is blocked"),
        "PurchaseRequestSubmitted" => UiText.T("طلب شراء بانتظار اعتمادك", "A purchase request is waiting for your approval"),
        "PurchaseRequestApproved" => UiText.T("تم اعتماد طلب الشراء", "Your purchase request was approved"),
        "PurchaseRequestRejected" => UiText.T("تم رفض طلب الشراء", "Your purchase request was rejected"),
        "PurchaseOrderSubmitted" => UiText.T("أمر شراء بانتظار اعتمادك", "A purchase order is waiting for your approval"),
        "PurchaseOrderApproved" => UiText.T("تم اعتماد أمر الشراء", "Your purchase order was approved"),
        "PurchaseOrderRejected" => UiText.T("تم رفض أمر الشراء", "Your purchase order was rejected"),
        "PurchaseOrderCancelled" => UiText.T("تم إلغاء أمر الشراء", "Your purchase order was cancelled"),
        "GoodsReceived" => UiText.T("تم استلام بضاعة أمر الشراء", "Goods of your purchase order were received"),
        "GoodsReceivedIssues" => UiText.T("استلام بضاعة فيه مرفوض أو تالف", "Goods were received with rejected or damaged items"),
        "CheckBounced" => UiText.T("شيك راجع", "A check bounced"),
        "ChecksDue" => UiText.T("شيكات تحتاج متابعة", "Checks need attention"),
        "GoalAssigned" => UiText.T("هدف جديد باسمك", "You have a new goal"),
        "GoalHalf" => UiText.T("وصل هدفك إلى 50%", "Your goal reached 50%"),
        "GoalAchieved" => UiText.T("تحقق هدفك بالكامل", "Your goal was achieved"),
        "GoalBehind" => UiText.T("هدفك متأخر عن الخطة", "Your goal is behind the plan"),
        "GoalEnded" => UiText.T("انتهت مدة هدفك قبل تحقيقه", "Your goal ended before it was reached"),
        "OpenChecklist" => UiText.T("أكمل كل بنود قائمة الفحص قبل إنهاء المهمة أو إرسالها للمراجعة.", "Tick every checklist item before completing the task or submitting it for review."),
        "InvalidChecklist" => UiText.T("بند قائمة الفحص حتى 300 حرف، و50 بنداً كحد أقصى.", "A checklist item is up to 300 characters, with at most 50 items."),
        "InvalidTemplate" => UiText.T("تحقق من التكرار: اختر أيام الأسبوع للتكرار الأسبوعي، ويوماً من 1 إلى 31 للشهري، وتاريخ نهاية بعد البداية.", "Check the schedule: pick weekdays for weekly, a day 1-31 for monthly, and an end date after the start."),
        "InvalidPeriod" => UiText.T("اختر فترة صحيحة لا تتجاوز سنة.", "Choose a valid period of up to one year."),
        "SalesUserRequired" => UiText.T("مالك الهدف غير مرتبط بحساب مستخدم، فلا يمكن احتساب مبيعاته.", "The goal owner has no user account, so their sales cannot be counted."),
        _ => UiText.T("تعذر تنفيذ العملية. تحقق من إعداد قاعدة بيانات الوحدة ثم أعد المحاولة.", "Unable to complete the operation. Check the module database setup and try again.")
    };
    internal static decimal? ReadCounterValue(Window owner, decimal current)
    {
        var dialog = new Window
        {
            Owner = owner, Title = UiText.T("تحديث العداد", "Update counter"),
            Width = 360, Height = 200, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, FlowDirection = UiText.CurrentFlowDirection
        };
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = UiText.T("القيمة الحالية", "Current value"), Margin = new Thickness(0, 0, 0, 6) });
        var input = Text(current.ToString("0.######", System.Globalization.CultureInfo.CurrentCulture), 24);
        panel.Children.Add(input);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        var save = new Button { Content = UiText.T("حفظ", "Save"), IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = UiText.T("إلغاء", "Cancel"), IsCancel = true, MinWidth = 90 };
        decimal result = current;
        save.Click += (_, _) =>
        {
            if (!decimal.TryParse(input.Text, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.CurrentCulture, out result)
                || result < 0 || result > 999999999999m || decimal.Round(result, 6) != result)
            {
                MessageBox.Show(dialog, Message("InvalidCounterValue"), dialog.Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            dialog.DialogResult = true;
        };
        actions.Children.Add(save); actions.Children.Add(cancel); panel.Children.Add(actions);
        dialog.Content = panel;
        return dialog.ShowDialog() == true ? result : null;
    }
    private static string FormatCounterActivity(string key)
    {
        var parts = key.Split(':');
        return parts.Length == 3
            ? UiText.T("تغير العداد من {0} إلى {1}.", "Counter changed from {0} to {1}.").Replace("{0}", parts[1]).Replace("{1}", parts[2])
            : UiText.T("تم تحديث العداد.", "Counter updated.");
    }
    // "Checklist:Done:text", "Checklist:Undone:text", "ChecklistAdded:text", "ChecklistRemoved:text".
    private static string FormatChecklistActivity(string key)
    {
        var parts = key.Split(':', 3);
        return parts[0] switch
        {
            "Checklist" when parts.Length == 3 && parts[1] == "Done" => UiText.T($"تم تأشير بند «{parts[2]}».", $"Checked item \"{parts[2]}\"."),
            "Checklist" when parts.Length == 3 => UiText.T($"تم إلغاء تأشير بند «{parts[2]}».", $"Unchecked item \"{parts[2]}\"."),
            "ChecklistAdded" when parts.Length >= 2 => UiText.T($"تمت إضافة بند «{key[(key.IndexOf(':') + 1)..]}».", $"Added item \"{key[(key.IndexOf(':') + 1)..]}\"."),
            "ChecklistRemoved" when parts.Length >= 2 => UiText.T($"تم حذف بند «{key[(key.IndexOf(':') + 1)..]}».", $"Removed item \"{key[(key.IndexOf(':') + 1)..]}\"."),
            _ => UiText.T("تم تحديث قائمة الفحص.", "Checklist updated.")
        };
    }
    // 12-hour time, e.g. "3:45 م" / "3:45 PM". Entry dates are stored in UTC.
    internal static DateTime Local(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();
    internal static string Time12(DateTime local) =>
        local.ToString("h:mm", System.Globalization.CultureInfo.InvariantCulture) + " " + (local.Hour < 12 ? UiText.T("ص", "AM") : UiText.T("م", "PM"));
    // One readable sentence for the activity feed: who did what on which task.
    internal static string ActivitySentence(ActivityFeedItem item)
    {
        var who = string.IsNullOrWhiteSpace(item.Author) ? UiText.T("مستخدم", "A user") : item.Author;
        var task = $"«{item.TaskTitle}»";
        if (item.FileName != null || item.Kind == WorkEntryKind.Attachment)
            return UiText.T($"{who} أرفق ملف «{item.FileName}» في {task}", $"{who} attached \"{item.FileName}\" to {task}");
        if (item.Kind == WorkEntryKind.Comment)
        {
            var text = item.Text.Length > 160 ? item.Text[..160] + "…" : item.Text;
            return UiText.T($"{who} علّق على {task}: {text}", $"{who} commented on {task}: {text}");
        }
        var parts = item.Text.Split(':', 3);
        string? StatusName(string value) => Enum.TryParse<WorkStatus>(value, out var status) ? Status(status) : null;
        switch (parts[0])
        {
            case "Status" when parts.Length == 3 && StatusName(parts[2]) is string to:
                return StatusName(parts[1]) is string from
                    ? UiText.T($"{who} غيّر حالة {task} من {from} ← {to}", $"{who} moved {task} from {from} → {to}")
                    : UiText.T($"{who} غيّر حالة {task} إلى {to}", $"{who} moved {task} to {to}");
            case "TaskCreated": return UiText.T($"{who} أنشأ مهمة {task}", $"{who} created {task}");
            case "TaskUpdated": return UiText.T($"{who} عدّل مهمة {task}", $"{who} edited {task}");
            case "Counter" when parts.Length == 3: return UiText.T($"{who} حدّث عدّاد {task}: {parts[1]} ← {parts[2]}", $"{who} updated the counter of {task}: {parts[1]} → {parts[2]}");
            case "Checklist" when parts.Length == 3 && parts[1] == "Done": return UiText.T($"{who} أشّر بند «{parts[2]}» في {task}", $"{who} checked \"{parts[2]}\" in {task}");
            case "Checklist" when parts.Length == 3: return UiText.T($"{who} ألغى تأشير بند «{parts[2]}» في {task}", $"{who} unchecked \"{parts[2]}\" in {task}");
            case "ChecklistAdded": return UiText.T($"{who} أضاف بند «{item.Text[(item.Text.IndexOf(':') + 1)..]}» إلى {task}", $"{who} added \"{item.Text[(item.Text.IndexOf(':') + 1)..]}\" to {task}");
            case "ChecklistRemoved": return UiText.T($"{who} حذف بند «{item.Text[(item.Text.IndexOf(':') + 1)..]}» من {task}", $"{who} removed \"{item.Text[(item.Text.IndexOf(':') + 1)..]}\" from {task}");
            default: return $"{who} · {Message(item.Text)} {task}";
        }
    }
    // One clickable update row, shared by the "Latest updates" window and the strip on the tasks board.
    // compact: smaller text with the time under the sentence (narrow strip). isNew: blue dot for unseen updates.
    internal static Button FeedRow(ActivityFeedItem item, bool isNew, bool compact, Func<Task> open, Window owner)
    {
        var local = Local(item.CreatedDate);
        var (icon, color) = ActivityLook(item);
        var size = compact ? 24 : 30;
        var line = new DockPanel();
        var mark = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2.0), Background = Paint(color), Margin = new Thickness(0, 0, compact ? 8 : 10, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock { Text = icon, Foreground = Paint("#FFFFFF"), FontSize = compact ? 11 : 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        DockPanel.SetDock(mark, Dock.Left);
        line.Children.Add(mark);
        if (isNew)
        {
            var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = Paint("#2478D4"), Margin = new Thickness(6, 6, 0, 0), VerticalAlignment = VerticalAlignment.Top, ToolTip = UiText.T("جديد", "New") };
            DockPanel.SetDock(dot, Dock.Right);
            line.Children.Add(dot);
        }
        var time = new TextBlock { Text = compact ? $"{DayLabel(local)} · {Time12(local)}" : Time12(local), FontSize = compact ? 11 : 12, Foreground = Paint("#8A9AA5") };
        var sentence = new TextBlock { Text = ActivitySentence(item), FontSize = compact ? 13 : 14, TextWrapping = TextWrapping.Wrap,
            FontWeight = isNew ? FontWeights.SemiBold : FontWeights.Normal };
        if (compact)
        {
            var text = new StackPanel();
            text.Children.Add(sentence);
            time.Margin = new Thickness(0, 2, 0, 0);
            text.Children.Add(time);
            line.Children.Add(text);
        }
        else
        {
            time.Margin = new Thickness(10, 2, 0, 0);
            time.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(time, Dock.Right);
            line.Children.Add(time);
            line.Children.Add(sentence);
        }
        var button = new Button { Content = line, Margin = new Thickness(0, 0, 0, compact ? 4 : 6), ToolTip = UiText.T("فتح المهمة", "Open task") };
        button.SetResourceReference(FrameworkElement.StyleProperty, "Work.CardButton");
        button.Click += async (_, _) => await RunUi(owner, open);
        return button;
    }
    // "اليوم" / "أمس" / dd/MM for compact feed rows.
    internal static string DayLabel(DateTime local) => local.Date == DateTime.Today ? UiText.T("اليوم", "Today")
        : local.Date == DateTime.Today.AddDays(-1) ? UiText.T("أمس", "Yesterday")
        : local.ToString("dd/MM", System.Globalization.CultureInfo.InvariantCulture);
    // Icon and colour per activity kind (feed rows).
    internal static (string Icon, string Color) ActivityLook(ActivityFeedItem item) =>
        item.FileName != null || item.Kind == WorkEntryKind.Attachment ? ("📎", "#6A45C2")
        : item.Kind == WorkEntryKind.Comment ? ("💬", "#2478D4")
        : item.Text.StartsWith("Status:", StringComparison.Ordinal) ? ("●", item.Text.EndsWith(":Done", StringComparison.Ordinal) ? "#1E8A4C" : "#D98A00")
        : item.Text.StartsWith("Checklist", StringComparison.Ordinal) ? ("☑", "#1E8A4C")
        : item.Text == "TaskCreated" ? ("＋", "#2478D4")
        : ("✎", "#5B6B7A");
    private static string FormatStatusActivity(string key)
    {
        var parts = key.Split(':');
        return parts.Length == 3 && Enum.TryParse<WorkStatus>(parts[2], out var status)
            ? UiText.T($"تم تغيير حالة المهمة إلى {Status(status)}.", $"Task status changed to {Status(status)}.")
            : UiText.T("تم تغيير حالة المهمة.", "Task status changed.");
    }
    internal static async Task Run(Window owner, Func<Task> action)
    {
        if (!owner.IsEnabled) return;
        owner.IsEnabled = false; owner.Cursor = Cursors.Wait;
        try { await action(); }
        catch (WorkValidationException ex) { MessageBox.Show(owner, Message(ex.Message), UiText.T("الأهداف والمهام", "Goals & Tasks"), MessageBoxButton.OK, MessageBoxImage.Warning); }
        catch (Exception) { MessageBox.Show(owner, Message("Unexpected"), UiText.T("الأهداف والمهام", "Goals & Tasks"), MessageBoxButton.OK, MessageBoxImage.Error); }
        finally { owner.IsEnabled = true; owner.Cursor = null; }
    }
    // Board windows (TasksWindow, GoalsWindow): the window is not disabled; a second action is ignored while
    // one is running. Wrap the database calls inside the action with Busy so the shared loading window shows.
    private static readonly HashSet<Window> RunningWindows = new();
    internal static async Task RunUi(Window owner, Func<Task> action)
    {
        if (!RunningWindows.Add(owner)) return;
        try { await action(); }
        catch (WorkValidationException ex) { MessageBox.Show(owner, Message(ex.Message), UiText.T("الأهداف والمهام", "Goals & Tasks"), MessageBoxButton.OK, MessageBoxImage.Warning); }
        catch (Exception) { MessageBox.Show(owner, Message("Unexpected"), UiText.T("الأهداف والمهام", "Goals & Tasks"), MessageBoxButton.OK, MessageBoxImage.Error); }
        finally { RunningWindows.Remove(owner); }
    }
    // Database calls only (no dialogs or message boxes inside): input is held and the loading window appears if slow.
    internal static Task<T> Busy<T>(Window owner, Func<Task<T>> work) => BusyGuard.RunAsync<T>(owner, work);
    internal static Task BusyAction(Window owner, Func<Task> work) => BusyGuard.RunAsync(owner, work);
    internal static Window Prepare(Window window, string title, double width = 650)
    {
        window.Title = title; window.Width = width; window.Height = 740;
        window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        window.FlowDirection = UiText.CurrentFlowDirection;
        window.SetResourceReference(Window.BackgroundProperty, "AppPageBackgroundBrush");
        return window;
    }
    internal static StackPanel Form(Window owner)
    {
        var panel = new StackPanel { Margin = new Thickness(24) };
        var scroll = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        ForwardMouseWheel(panel, scroll);
        owner.Content = scroll;
        return panel;
    }

    internal static void ForwardMouseWheel(UIElement content, ScrollViewer scroll)
    {
        content.PreviewMouseWheel += (_, e) =>
        {
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset - e.Delta);
            e.Handled = true;
        };
    }
    internal static T Field<T>(Panel panel, string label, T control) where T : FrameworkElement
    {
        var caption = new TextBlock { Text = label, Margin = new Thickness(0, 10, 0, 5), FontWeight = FontWeights.SemiBold };
        caption.SetResourceReference(TextBlock.StyleProperty, "AppFieldLabelStyle");
        panel.Children.Add(caption);
        control.MinHeight = 34; panel.Children.Add(control); return control;
    }
    internal static Button Button(Panel panel, string label, Func<Task> action, Window owner)
    {
        var button = new Button { Content = label, Margin = new Thickness(0, 12, 8, 0), MinHeight = 44, MinWidth = 120, Padding = new Thickness(16, 5, 16, 5) };
        button.SetResourceReference(Control.StyleProperty, "AppFormButtonStyle");
        button.Click += async (_, _) => await Run(owner, action); panel.Children.Add(button); return button;
    }
    internal static ComboBox Choices<T>(IEnumerable<Option<T>> options, T selected)
    {
        var combo = new ComboBox
        {
            ItemsSource = options, SelectedValuePath = "Value", SelectedValue = selected, MinWidth = 130,
            ItemTemplate = LabelTemplate()
        };
        combo.SetResourceReference(Control.StyleProperty, "AppComboBoxStyle");
        return combo;
    }
    internal static (ComboBox Box, Func<IReadOnlyList<int>> Read) MultiChoices(IEnumerable<Option<int>> options, IEnumerable<int> selected)
    {
        var values = selected.ToHashSet();
        var items = options.Select(x => new MultiOption(x.Value, x.Label, values.Contains(x.Value))).ToList();
        var box = new ComboBox { ItemsSource = items, MinWidth = 130, MaxDropDownHeight = 260, StaysOpenOnEdit = true, IsEditable = false };
        box.ItemTemplate = new DataTemplate();
        var panel = new FrameworkElementFactory(typeof(CheckBox));
        panel.SetBinding(CheckBox.ContentProperty, new Binding("Label"));
        panel.SetBinding(CheckBox.IsCheckedProperty, new Binding("Checked") { Mode = BindingMode.TwoWay });
        box.ItemTemplate.VisualTree = panel;
        box.SelectionChanged += (_, _) => box.SelectedItem = null;
        return (box, () => items.Where(x => x.Checked).Select(x => x.Value).ToList());
    }
    private sealed class MultiOption(int value, string label, bool checkedValue)
    {
        public int Value { get; } = value;
        public string Label { get; } = label;
        public bool Checked { get; set; } = checkedValue;
    }
    internal static DataTemplate LabelTemplate()
    {
        var template = new DataTemplate();
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding("Label"));
        text.SetValue(TextBlock.TextWrappingProperty, TextWrapping.NoWrap);
        template.VisualTree = text;
        return template;
    }
    internal static ComboBox Priorities(WorkPriority value) => Choices(Enum.GetValues<WorkPriority>().Select(x => new Option<WorkPriority>(x, Priority(x))), value);
    internal static TextBox Text(string? value, int max, bool multiline = false)
    {
        var text = new TextBox
        {
            Text = value ?? "", MaxLength = max, AcceptsReturn = multiline, TextWrapping = TextWrapping.Wrap,
            MinHeight = multiline ? 70 : 34, VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden
        };
        text.SetResourceReference(Control.StyleProperty, "AppTextBoxStyle");
        return text;
    }
    internal static DataGrid Grid(params (string Label, string Path)[] columns)
    {
        var grid = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, MinHeight = 130, SelectionMode = DataGridSelectionMode.Single };
        foreach (var column in columns) grid.Columns.Add(new DataGridTextColumn { Header = column.Label, Binding = new Binding(column.Path), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        return grid;
    }

    // ---------- Shared look of the detail / editor windows (Doc.* + Work.* styles) ----------
    internal static Brush Paint(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;
    internal static string Date(DateTime? value) => value.HasValue
        ? value.Value.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)
        : UiText.T("بدون موعد", "No due date");
    internal static (string Text, string Background) StatusColors(WorkStatus value) => value switch
    {
        WorkStatus.ToDo => ("#2478D4", "#E6F0FC"),
        WorkStatus.InProgress => ("#9A6B00", "#FFF4DB"),
        WorkStatus.Blocked => ("#C62828", "#FDE8E8"),
        WorkStatus.PendingReview => ("#6A45C2", "#EDE7FB"),
        WorkStatus.Done => ("#1E8A4C", "#E3F6EC"),
        _ => ("#6B7680", "#ECEFF1")
    };
    internal static (string Text, string Background) PriorityColors(WorkPriority value) => value switch
    {
        WorkPriority.Urgent => ("#C62828", "#FDE8E8"),
        WorkPriority.High => ("#9A6B00", "#FFF4DB"),
        WorkPriority.Low => ("#5B6B7A", "#EEF2F6"),
        _ => ("#2478D4", "#E6F0FC")
    };
    internal static Border Chip(string text, (string Text, string Background) colors)
    {
        var chip = new Border { Child = new TextBlock { Text = text, Foreground = Paint(colors.Text) }, VerticalAlignment = VerticalAlignment.Center };
        chip.SetResourceReference(FrameworkElement.StyleProperty, "Work.Chip");
        chip.Background = Paint(colors.Background);
        return chip;
    }
    // Goal health: compares progress with the share of the goal period already gone.
    // Null when it does not apply (archived, complete, no due date, or already overdue — that has its own mark).
    internal static (string Label, (string Text, string Background) Colors)? Health(WorkGoal goal, decimal percent)
    {
        if (goal.IsArchived || percent >= 100 || !goal.DueDate.HasValue) return null;
        var start = (goal.StartDate ?? goal.CreatedDate.ToLocalTime()).Date;
        var due = goal.DueDate.Value.Date;
        if (DateTime.Today > due) return null;
        var total = (due - start).TotalDays;
        var expected = total <= 0 ? 100m : (decimal)Math.Clamp((DateTime.Today - start).TotalDays / total, 0, 1) * 100m;
        var gap = expected - percent;
        return gap <= 10 ? (UiText.T("على المسار", "On track"), ("#1E8A4C", "#E3F6EC"))
            : gap <= 25 ? (UiText.T("في خطر", "At risk"), ("#9A6B00", "#FFF4DB"))
            : (UiText.T("متأخر عن الخطة", "Off track"), ("#C62828", "#FDE8E8"));
    }
    internal static string Measurement(GoalMeasurement value) => value switch
    {
        GoalMeasurement.NumericTarget => UiText.T("قيمة مستهدفة", "Numeric target"),
        GoalMeasurement.SalesTarget => UiText.T("هدف مبيعات (تلقائي)", "Sales target (automatic)"),
        _ => UiText.T("اكتمال المهام", "Task completion")
    };
    // Week shown from Saturday, as used locally.
    internal static readonly DayOfWeek[] WeekOrder =
        { DayOfWeek.Saturday, DayOfWeek.Sunday, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday };
    internal static string DayName(DayOfWeek day) => day switch
    {
        DayOfWeek.Saturday => UiText.T("السبت", "Saturday"), DayOfWeek.Sunday => UiText.T("الأحد", "Sunday"),
        DayOfWeek.Monday => UiText.T("الاثنين", "Monday"), DayOfWeek.Tuesday => UiText.T("الثلاثاء", "Tuesday"),
        DayOfWeek.Wednesday => UiText.T("الأربعاء", "Wednesday"), DayOfWeek.Thursday => UiText.T("الخميس", "Thursday"),
        _ => UiText.T("الجمعة", "Friday")
    };
    internal static string Recurrence(WorkTaskTemplate template)
    {
        string Days() => string.Join(UiText.T("، ", ", "), WeekOrder.Where(d => (template.WeekDays & (1 << (int)d)) != 0).Select(DayName));
        return template.Recurrence switch
        {
            WorkRecurrence.Daily when template.WeekDays == 0 => UiText.T("كل يوم", "Every day"),
            WorkRecurrence.Daily => UiText.T("يومياً: ", "Daily: ") + Days(),
            WorkRecurrence.Weekly => UiText.T("أسبوعياً: ", "Weekly: ") + Days(),
            WorkRecurrence.Monthly => UiText.T($"شهرياً يوم {template.DayOfMonth}", $"Monthly on day {template.DayOfMonth}"),
            _ => ""
        };
    }
    // Label above the control, with the shared field styles.
    internal static T DocField<T>(Panel panel, string label, T control) where T : FrameworkElement
    {
        var caption = new TextBlock { Text = label, Margin = new Thickness(0, 8, 0, 5) };
        caption.SetResourceReference(FrameworkElement.StyleProperty, "Doc.FieldLabel");
        panel.Children.Add(caption);
        switch (control)
        {
            case TextBox box:
                box.SetResourceReference(FrameworkElement.StyleProperty, "Doc.InputBox");
                box.FontSize = 14;
                if (box.AcceptsReturn) { box.Height = double.NaN; box.MinHeight = 76; box.VerticalContentAlignment = VerticalAlignment.Top; }
                break;
            case ComboBox combo:
                combo.SetResourceReference(FrameworkElement.StyleProperty, "Work.FilterCombo");
                combo.Width = double.NaN;
                combo.HorizontalAlignment = HorizontalAlignment.Stretch;
                break;
            case DatePicker picker:
                picker.SetResourceReference(FrameworkElement.StyleProperty, "Doc.DatePicker");
                break;
        }
        panel.Children.Add(control);
        return control;
    }
    // Two fields side by side: add a UniformGrid, then one Cell per field.
    internal static UniformGrid Columns(Panel panel, int columns)
    {
        var grid = new UniformGrid { Columns = columns };
        panel.Children.Add(grid);
        return grid;
    }
    internal static StackPanel Cell(UniformGrid grid)
    {
        var cell = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
        grid.Children.Add(cell);
        return cell;
    }
    // Several choices at once, all visible as check boxes (employees of a task or a goal).
    internal static (FrameworkElement Box, Func<IReadOnlyList<int>> Read) CheckList(IEnumerable<Option<int>> options, IEnumerable<int> selected)
    {
        var values = selected.ToHashSet();
        var panel = new WrapPanel();
        var boxes = new List<(int Id, CheckBox Box)>();
        foreach (var option in options)
        {
            var box = new CheckBox { Content = option.Label, IsChecked = values.Contains(option.Value), Margin = new Thickness(0, 4, 20, 4), VerticalContentAlignment = VerticalAlignment.Center };
            boxes.Add((option.Value, box));
            panel.Children.Add(box);
        }
        var border = new Border { Child = panel, Background = Brushes.White, BorderBrush = Paint("#CBD5DF"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 6, 12, 6) };
        return (border, () => boxes.Where(x => x.Box.IsChecked == true).Select(x => x.Id).ToList());
    }
}

// Frame of the detail / editor windows: gradient header, loading line, scrolling body of cards, bottom action bar.
internal sealed class WorkShell
{
    private readonly Window _owner;
    private readonly ProgressBar _loading = new();
    private int _busy;
    public TextBlock Title { get; } = new() { TextTrimming = TextTrimming.CharacterEllipsis };
    public TextBlock Subtitle { get; } = new() { Visibility = Visibility.Collapsed, TextTrimming = TextTrimming.CharacterEllipsis };
    public StackPanel HeaderEnd { get; } = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
    public StackPanel Body { get; } = new() { Margin = new Thickness(16, 12, 16, 4) };
    public WrapPanel Actions { get; } = new();
    public ScrollViewer Scroll { get; } = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

    public WorkShell(Window owner, string title, double width, double height)
    {
        _owner = owner;
        owner.Title = title;
        owner.Width = Math.Min(width, SystemParameters.WorkArea.Width);
        owner.Height = Math.Min(height, SystemParameters.WorkArea.Height);
        owner.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        owner.FlowDirection = UiText.CurrentFlowDirection;
        owner.FontFamily = new FontFamily("Tajawal, Segoe UI");
        owner.FontSize = 14;
        owner.Foreground = WorkUi.Paint("#1F2D3A");
        owner.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/UI/Styles/WorkBoard.xaml") });
        owner.SetResourceReference(Control.BackgroundProperty, "Doc.PageBackground");

        var root = new DockPanel();
        var header = new Border { Height = 64 };
        header.SetResourceReference(FrameworkElement.StyleProperty, "Doc.HeaderBar");
        var headerGrid = new Grid();
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        Title.Text = title;
        Title.SetResourceReference(FrameworkElement.StyleProperty, "Work.HeaderTitle");
        Subtitle.SetResourceReference(FrameworkElement.StyleProperty, "Work.HeaderSubtitle");
        titles.Children.Add(Title);
        titles.Children.Add(Subtitle);
        headerGrid.Children.Add(titles);
        Grid.SetColumn(HeaderEnd, 1);
        headerGrid.Children.Add(HeaderEnd);
        header.Child = headerGrid;
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        _loading.SetResourceReference(FrameworkElement.StyleProperty, "Work.LoadingBar");
        DockPanel.SetDock(_loading, Dock.Top);
        root.Children.Add(_loading);

        var bar = new Border { Child = Actions };
        bar.SetResourceReference(FrameworkElement.StyleProperty, "Doc.ActionBar");
        DockPanel.SetDock(bar, Dock.Bottom);
        root.Children.Add(bar);

        Scroll.Content = Body;
        WorkUi.ForwardMouseWheel(Body, Scroll);
        root.Children.Add(Scroll);
        owner.Content = root;
    }

    public void SetSubtitle(string? text)
    {
        Subtitle.Text = text ?? "";
        Subtitle.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    // White card with an optional title; returns the panel to fill.
    public StackPanel Card(string? title = null, Panel? parent = null)
    {
        var panel = new StackPanel();
        var border = new Border { Child = panel };
        border.SetResourceReference(FrameworkElement.StyleProperty, "Doc.Card");
        if (title != null)
        {
            var caption = new TextBlock { Text = title, Margin = new Thickness(0, 0, 0, 8) };
            caption.SetResourceReference(FrameworkElement.StyleProperty, "Doc.CardTitle");
            panel.Children.Add(caption);
        }
        (parent ?? Body).Children.Add(border);
        return panel;
    }

    // Button in the bottom bar. style: Work.ActionButton / Work.ActionGhostButton / Work.ActionDangerButton.
    public Button Action(string label, string style, Func<Task> action) => AddButton(Actions, label, style, action);

    public Button AddButton(Panel panel, string label, string style, Func<Task> action)
    {
        var button = new Button { Content = label };
        button.SetResourceReference(FrameworkElement.StyleProperty, style);
        button.Click += async (_, _) => await WorkUi.RunUi(_owner, action);
        panel.Children.Add(button);
        return button;
    }

    // Database calls only: the loading line shows at once, the shared loading window if slow.
    public async Task<T> Load<T>(Func<Task<T>> work)
    {
        if (++_busy == 1) _loading.Visibility = Visibility.Visible;
        try { return await WorkUi.Busy(_owner, work); }
        finally { if (--_busy == 0) _loading.Visibility = Visibility.Hidden; }
    }
    public async Task Save(Func<Task> work)
    {
        if (++_busy == 1) _loading.Visibility = Visibility.Visible;
        try { await WorkUi.BusyAction(_owner, work); }
        finally { if (--_busy == 0) _loading.Visibility = Visibility.Hidden; }
    }
}
