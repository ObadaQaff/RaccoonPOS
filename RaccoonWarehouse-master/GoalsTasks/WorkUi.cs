using RaccoonWarehouse.Domain.GoalsTasks;
using RaccoonWarehouse.Helpers.Localization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Data;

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
    internal static string Message(string key) => key switch
    {
        "AccessDenied" => UiText.T("تم رفض الوصول.", "Access was denied."),
        "EmployeeAccountRequired" => UiText.T("يجب ربط حسابك بموظف نشط أولاً.", "Link your account to an active employee first."),
        "NotFound" => UiText.T("السجل غير موجود أو غير متاح لك.", "The record is missing or outside your access."),
        "ChangedElsewhere" => UiText.T("تم تعديل السجل بواسطة مستخدم آخر. أعد فتحه قبل الحفظ.", "Another user changed this record. Reopen it before saving."),
        "InvalidText" => UiText.T("أدخل عنواناً لا يتجاوز 200 حرف ووصفاً لا يتجاوز 4000 حرف.", "Enter a title up to 200 characters and a description up to 4000 characters."),
        "InvalidGoal" => UiText.T("تحقق من الهدف وقياسه. يجب أن يكون الهدف نشطاً والقيمة المستهدفة موجبة.", "Check the goal and its measurement. The goal must be active and the numeric target positive."),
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
        "InvalidEntry" => UiText.T("أدخل تعليقاً حتى 4000 حرف أو مرفقاً حتى 5 ميجابايت.", "Enter a comment up to 4000 characters or an attachment up to 5 MB."),
        "TaskCreated" => UiText.T("تم إنشاء المهمة", "Task created"),
        "TaskUpdated" => UiText.T("تم تعديل المهمة", "Task updated"),
        "TaskAssigned" => UiText.T("تم إسناد مهمة إليك", "A task was assigned to you"),
        "TaskStatusChanged" => UiText.T("تم تغيير حالة مهمة", "Task status changed"),
        _ => UiText.T("تعذر تنفيذ العملية. تحقق من إعداد قاعدة بيانات الوحدة ثم أعد المحاولة.", "Unable to complete the operation. Check the module database setup and try again.")
    };
    internal static async Task Run(Window owner, Func<Task> action)
    {
        if (!owner.IsEnabled) return;
        owner.IsEnabled = false; owner.Cursor = Cursors.Wait;
        try { await action(); }
        catch (WorkValidationException ex) { MessageBox.Show(owner, Message(ex.Message), UiText.T("الأهداف والمهام", "Goals & Tasks"), MessageBoxButton.OK, MessageBoxImage.Warning); }
        catch (Exception) { MessageBox.Show(owner, Message("Unexpected"), UiText.T("الأهداف والمهام", "Goals & Tasks"), MessageBoxButton.OK, MessageBoxImage.Error); }
        finally { owner.IsEnabled = true; owner.Cursor = null; }
    }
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
            ItemsSource = options, DisplayMemberPath = "Label", SelectedValuePath = "Value", SelectedValue = selected, MinWidth = 130
        };
        combo.SetResourceReference(Control.StyleProperty, "AppComboBoxStyle");
        return combo;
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
}
