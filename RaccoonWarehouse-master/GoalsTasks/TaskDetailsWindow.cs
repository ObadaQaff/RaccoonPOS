using Microsoft.Win32;
using RaccoonWarehouse.Core.GoalsTasks;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.GoalsTasks;
using RaccoonWarehouse.Helpers.Localization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace RaccoonWarehouse.GoalsTasks;

public sealed class TaskDetailsWindow : Window
{
    private sealed record EntryRow(TaskEntryView Item)
    {
        public string Text => Item.Kind != WorkEntryKind.Activity
            ? Item.Text
            : Item.Text == "TaskCreated" ? UiText.T("تم إنشاء المهمة", "Task created") : WorkUi.Message(Item.Text);
        public string Author => string.IsNullOrWhiteSpace(Item.AuthorName) ? $"#{Item.AuthorUserId}" : Item.AuthorName;
        public string Date => Item.CreatedDate.ToLocalTime().ToString("g");
        public string? FileName => Item.FileName;
    }

    public TaskDetailsWindow(IGoalsTasksService service, IPermissionService permissions, WorkTask task,
        Func<WorkTask?, WorkTask?, Task> editTask)
    {
        WorkUi.Prepare(this, UiText.T("تفاصيل المهمة", "Task Details"), 1180);
        Height = 860;
        MinWidth = 1050;

        var panel = WorkUi.Form(this);
        panel.Margin = new Thickness(24);
        var heading = new TextBlock { Text = $"#{task.Id} — {task.Title}", FontSize = 30, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, Foreground = Brush("AppTextBrush") };
        var description = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 15, Foreground = Brush("AppMutedTextBrush"), Margin = new Thickness(0, 8, 0, 0) };
        var status = StyledChoices(Enum.GetValues<WorkStatus>().Select(x => new WorkUi.Option<WorkStatus>(x, WorkUi.Status(x))), task.Status);
        var ownerText = new TextBlock();
        var reviewerText = new TextBlock();
        var goalText = new TextBlock();
        var dueText = new TextBlock();

        var header = new Border { Background = Brush("AppSurfaceBrush"), BorderBrush = Brush("AppBorderBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20), Padding = new Thickness(24), Effect = System.Windows.Application.Current.FindResource("DropShadowSoft") as System.Windows.Media.Effects.DropShadowEffect };
        var headerPanel = new StackPanel();
        headerPanel.Children.Add(heading);
        headerPanel.Children.Add(description);
        var meta = new UniformGrid { Columns = 4, Margin = new Thickness(0, 22, 0, 0) };
        meta.Children.Add(MetaCard(UiText.T("الموظف المسؤول", "Assignee"), ownerText));
        meta.Children.Add(MetaCard(UiText.T("المراجع", "Reviewer"), reviewerText));
        meta.Children.Add(MetaCard(UiText.T("الهدف", "Goal"), goalText));
        meta.Children.Add(MetaCard(UiText.T("تاريخ الاستحقاق", "Due date"), dueText));
        headerPanel.Children.Add(meta);
        var statusPanel = new StackPanel { Margin = new Thickness(0, 20, 0, 0) };
        statusPanel.Children.Add(new TextBlock { Text = UiText.T("الحالة", "Status"), FontWeight = FontWeights.SemiBold, Foreground = Brush("AppMutedTextBrush"), Margin = new Thickness(0, 0, 0, 6) });
        statusPanel.Children.Add(status);
        headerPanel.Children.Add(statusPanel);
        header.Child = headerPanel;
        panel.Children.Add(header);

        var actions = new WrapPanel { FlowDirection = UiText.CurrentFlowDirection, Margin = new Thickness(0, 8, 0, 16) };
        panel.Children.Add(actions);
        var children = ModernGrid(("#", "Id"), (UiText.T("العنوان", "Title"), "Title"), (UiText.T("الموظف المسؤول", "Assignee"), "AssignedEmployee.FullName"));
        children.MinHeight = 140;
        var entries = ModernGrid((UiText.T("التاريخ", "Date"), "Date"), (UiText.T("المستخدم", "User"), "Author"), (UiText.T("التفاصيل", "Details"), "Text"), (UiText.T("المرفق", "Attachment"), "FileName"));
        entries.MinHeight = 180;
        panel.Children.Add(Section(UiText.T("المهام الفرعية", "Subtasks"), children));
        panel.Children.Add(Section(UiText.T("التعليقات وسجل النشاط", "Comments and activity"), entries));

        var comment = WorkUi.Text(null, 4000, true); comment.MinHeight = 140; comment.FontSize = 15;
        var commentSection = new Border { Background = Brush("AppSurfaceBrush"), BorderBrush = Brush("AppBorderBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(18), Padding = new Thickness(20), Margin = new Thickness(0, 0, 0, 16) };
        var commentPanel = new StackPanel();
        commentPanel.Children.Add(new TextBlock { Text = UiText.T("تعليق جديد", "New comment"), FontSize = 19, FontWeight = FontWeights.Bold, Foreground = Brush("AppTextBrush"), Margin = new Thickness(0, 0, 0, 10) });
        commentPanel.Children.Add(comment);
        var commentButtons = new WrapPanel { FlowDirection = UiText.CurrentFlowDirection }; commentPanel.Children.Add(commentButtons); commentSection.Child = commentPanel; panel.Children.Add(commentSection);

        async Task Reload()
        {
            task = await service.GetTaskAsync(task.Id);
            heading.Text = $"#{task.Id} — {task.Title}";
            description.Text = string.IsNullOrWhiteSpace(task.Description) ? UiText.T("لا يوجد وصف للمهمة.", "No task description.") : task.Description;
            status.SelectedValue = task.Status;
            ownerText.Text = task.AssignedEmployee?.FullName ?? UiText.T("غير محدد", "Not assigned");
            reviewerText.Text = task.ReviewerEmployee?.FullName ?? UiText.T("بدون مراجع", "No reviewer");
            goalText.Text = task.Goal?.Title ?? UiText.T("مهمة مستقلة", "Standalone task");
            dueText.Text = task.DueDate.HasValue ? task.DueDate.Value.ToString("d") : UiText.T("بدون موعد", "No due date");
            entries.ItemsSource = (await service.GetEntriesAsync(task.Id)).Select(x => new EntryRow(x)).ToList();
            var mine = !permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.View);
            children.ItemsSource = (await service.GetTasksAsync(mine)).Where(x => x.ParentTaskId == task.Id).ToList();
        }

        WorkUi.Button(actions, UiText.T("تحديث الحالة", "Update status"), async () => { await service.ChangeStatusAsync(task.Id, task.Version, (WorkStatus)status.SelectedValue); await Reload(); }, this);
        WorkUi.Button(actions, UiText.T("تحديث", "Refresh"), Reload, this);
        if (permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.Manage))
        {
            WorkUi.Button(actions, UiText.T("تعديل المهمة", "Edit task"), async () => { await editTask(task, null); await Reload(); }, this);
            WorkUi.Button(actions, UiText.T("إضافة مهمة فرعية", "Add subtask"), async () => { await editTask(null, task); await Reload(); }, this);
        }
        WorkUi.Button(commentButtons, UiText.T("إضافة تعليق", "Add comment"), async () => { await service.AddEntryAsync(task.Id, comment.Text); comment.Clear(); await Reload(); }, this);
        WorkUi.Button(commentButtons, UiText.T("إرفاق ملف", "Attach file"), async () =>
        {
            var picker = new OpenFileDialog(); if (picker.ShowDialog(this) != true) return;
            if (new FileInfo(picker.FileName).Length > 5 * 1024 * 1024) throw new WorkValidationException("InvalidEntry");
            await service.AddEntryAsync(task.Id, comment.Text, Path.GetFileName(picker.FileName), await File.ReadAllBytesAsync(picker.FileName)); comment.Clear(); await Reload();
        }, this);
        WorkUi.Button(commentButtons, UiText.T("حفظ المرفق المحدد", "Save selected attachment"), async () =>
        {
            if (entries.SelectedItem is not EntryRow { Item.FileName: not null } selected) return;
            var picker = new SaveFileDialog { FileName = Path.GetFileName(selected.Item.FileName) };
            if (picker.ShowDialog(this) == true) await File.WriteAllBytesAsync(picker.FileName, await service.GetAttachmentAsync(selected.Item.Id));
        }, this);
        Loaded += async (_, _) => await WorkUi.Run(this, Reload);
    }

    private static Brush Brush(string key) => (Brush)System.Windows.Application.Current.FindResource(key);

    private static Border MetaCard(string label, TextBlock value)
    {
        value.FontSize = 16; value.FontWeight = FontWeights.SemiBold; value.Foreground = Brush("AppTextBrush"); value.TextWrapping = TextWrapping.Wrap;
        var content = new StackPanel(); content.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = Brush("AppMutedTextBrush") }); content.Children.Add(value);
        return new Border { Background = Brush("AppPanelSoftBrush"), CornerRadius = new CornerRadius(12), Padding = new Thickness(14), Margin = new Thickness(0, 0, 10, 0), Child = content };
    }

    private static Border Section(string title, UIElement content)
    {
        var panel = new StackPanel(); panel.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.Bold, Foreground = Brush("AppTextBrush"), Margin = new Thickness(0, 0, 0, 8) }); panel.Children.Add(content);
        return new Border { Background = Brush("AppSurfaceBrush"), BorderBrush = Brush("AppBorderBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(16), Margin = new Thickness(0, 0, 0, 12), Child = panel };
    }

    private static ComboBox StyledChoices<T>(IEnumerable<WorkUi.Option<T>> options, T selected)
    {
        var combo = new ComboBox
        {
            ItemsSource = options, DisplayMemberPath = "Label", SelectedValuePath = "Value", SelectedValue = selected,
            Height = 46, FontSize = 15, MinWidth = 220, HorizontalContentAlignment = HorizontalAlignment.Right
        };
        combo.SetResourceReference(Control.StyleProperty, "AppComboBoxStyle");
        return combo;
    }

    private static DataGrid ModernGrid(params (string Label, string Path)[] columns)
    {
        var grid = WorkUi.Grid(columns); grid.MinHeight = 140; grid.FontSize = 13; grid.RowHeight = 40; grid.ColumnHeaderHeight = 40; grid.Margin = new Thickness(0, 2, 0, 0); grid.GridLinesVisibility = DataGridGridLinesVisibility.Horizontal; grid.HorizontalGridLinesBrush = Brush("AppBorderBrush"); grid.RowHeaderWidth = 0; grid.AlternationCount = 2; grid.Background = Brush("AppSurfaceBrush"); grid.BorderBrush = Brush("AppBorderBrush"); grid.BorderThickness = new Thickness(1); grid.HeadersVisibility = DataGridHeadersVisibility.Column; grid.CanUserResizeRows = false;
        var header = new Style(typeof(DataGridColumnHeader)); header.Setters.Add(new Setter(Control.BackgroundProperty, Brush("AppPanelSoftBrush"))); header.Setters.Add(new Setter(Control.ForegroundProperty, Brush("AppTextBrush"))); header.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold)); header.Setters.Add(new Setter(Control.FontSizeProperty, 13.0)); header.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 0, 10, 0))); header.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Center)); header.Setters.Add(new Setter(Control.BorderBrushProperty, Brush("AppBorderBrush"))); header.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 0, 1))); grid.ColumnHeaderStyle = header;
        var cells = new Style(typeof(DataGridCell)); cells.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 0, 10, 0))); cells.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center)); cells.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0))); grid.CellStyle = cells;
        var rows = new Style(typeof(DataGridRow)); rows.Setters.Add(new Setter(Control.MinHeightProperty, 40.0)); rows.Setters.Add(new Setter(Control.ForegroundProperty, Brush("AppTextBrush"))); rows.Setters.Add(new Setter(Control.BorderBrushProperty, Brush("AppBorderBrush"))); rows.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 0, 1))); var alternate = new Trigger { Property = ItemsControl.AlternationIndexProperty, Value = 1 }; alternate.Setters.Add(new Setter(Control.BackgroundProperty, Brush("AppPageBackgroundBrush"))); rows.Triggers.Add(alternate); var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true }; hover.Setters.Add(new Setter(Control.BackgroundProperty, Brush("AppPanelSoftBrush"))); rows.Triggers.Add(hover); var selected = new Trigger { Property = DataGridRow.IsSelectedProperty, Value = true }; selected.Setters.Add(new Setter(Control.BackgroundProperty, Brush("AppPrimaryBrush"))); selected.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White)); rows.Triggers.Add(selected); grid.RowStyle = rows;
        return grid;
    }
}
