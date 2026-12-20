using RaccoonWarehouse.Core.GoalsTasks;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.GoalsTasks;
using RaccoonWarehouse.Helpers.Localization;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.GoalsTasks;

// Latest updates: who changed what on the tasks the user can see, newest first, grouped by day.
public sealed class ActivityWindow : Window
{
    private const int PageSize = 100;
    private readonly IGoalsTasksService _service;
    private readonly Func<int, Task> _openTask;
    private readonly WorkShell _shell;
    private readonly ComboBox _period, _kind;
    private readonly ComboBox? _employee;
    private readonly StackPanel _list;
    private readonly Button _more;
    private int? _lastId;
    private DateTime? _lastDay;

    public ActivityWindow(IGoalsTasksService service, IPermissionService permissions, Func<int, Task> openTask)
    {
        _service = service;
        _openTask = openTask;
        _shell = new WorkShell(this, UiText.T("آخر التحديثات", "Latest updates"), 900, 780);
        MinWidth = 620;
        _shell.SetSubtitle(UiText.T("كل ما تغيّر على المهام: الحالات والتعليقات والمرفقات وقوائم الفحص.", "Everything that changed on tasks: statuses, comments, attachments and checklists."));

        var filters = _shell.Card();
        var row = new WrapPanel();
        filters.Children.Add(row);
        StackPanel Field() { var cell = new StackPanel { Margin = new Thickness(0, 0, 14, 0), Width = 200 }; row.Children.Add(cell); return cell; }
        _period = WorkUi.DocField(Field(), UiText.T("الفترة", "Period"), WorkUi.Choices(new[]
        {
            new WorkUi.Option<int>(0, UiText.T("اليوم", "Today")),
            new WorkUi.Option<int>(6, UiText.T("آخر 7 أيام", "Last 7 days")),
            new WorkUi.Option<int>(29, UiText.T("آخر 30 يوماً", "Last 30 days"))
        }, 6));
        _kind = WorkUi.DocField(Field(), UiText.T("النوع", "Type"), WorkUi.Choices(new[]
        {
            new WorkUi.Option<ActivityFilter>(ActivityFilter.All, UiText.T("الكل", "All")),
            new WorkUi.Option<ActivityFilter>(ActivityFilter.Status, UiText.T("تغيير الحالات", "Status changes")),
            new WorkUi.Option<ActivityFilter>(ActivityFilter.Comments, UiText.T("التعليقات", "Comments")),
            new WorkUi.Option<ActivityFilter>(ActivityFilter.Attachments, UiText.T("المرفقات", "Attachments")),
            new WorkUi.Option<ActivityFilter>(ActivityFilter.Checklist, UiText.T("قوائم الفحص", "Checklists"))
        }, ActivityFilter.All));
        // The employee filter needs the team list, which only team viewers can read.
        if (permissions.HasPermission("GoalsTasks.TeamTasks", PermissionLevel.View))
            _employee = WorkUi.DocField(Field(), UiText.T("الموظف", "Employee"), WorkUi.Choices(new[] { new WorkUi.Option<int?>(null, UiText.T("كل الموظفين", "All employees")) }, null));
        _period.SelectionChanged += async (_, _) => await Reload();
        _kind.SelectionChanged += async (_, _) => await Reload();
        if (_employee != null) _employee.SelectionChanged += async (_, _) => await Reload();

        _list = _shell.Card();
        _more = new Button { Content = UiText.T("عرض المزيد", "Show more"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 8), Visibility = Visibility.Collapsed };
        _more.SetResourceReference(StyleProperty, "Work.FilterGhostButton");
        _more.Click += async (_, _) => await WorkUi.RunUi(this, () => LoadPage(false));
        _shell.Body.Children.Add(_more);

        _shell.Action(UiText.T("تحديث", "Refresh"), "Work.ActionGhostButton", () => LoadPage(true));
        _shell.Action(UiText.T("إغلاق", "Close"), "Work.ActionGhostButton", () => { Close(); return Task.CompletedTask; });
        Loaded += async (_, _) => await WorkUi.RunUi(this, async () =>
        {
            if (_employee != null)
            {
                var people = await _shell.Load(() => _service.GetEmployeesAsync());
                var options = new List<WorkUi.Option<int?>> { new(null, UiText.T("كل الموظفين", "All employees")) };
                options.AddRange(people.Select(x => new WorkUi.Option<int?>(x.Id, x.Name)));
                _loading = true;
                _employee.ItemsSource = options;
                _employee.SelectedValue = null;
                _employee.SelectedIndex = 0;
                _loading = false;
            }
            _ready = true;
            await LoadPage(true);
        });
    }

    private bool _ready, _loading;

    private async Task Reload()
    {
        if (!_ready || _loading) return;
        await WorkUi.RunUi(this, () => LoadPage(true));
    }

    private async Task LoadPage(bool reset)
    {
        var days = _period.SelectedValue as int? ?? 6;
        var kind = _kind.SelectedValue as ActivityFilter? ?? ActivityFilter.All;
        var employee = _employee?.SelectedValue as int?;
        var before = reset ? null : _lastId;
        var items = await _shell.Load(() => _service.GetActivityAsync(DateTime.Today.AddDays(-days), kind, employee, before, PageSize));
        if (reset) { _list.Children.Clear(); _lastId = null; _lastDay = null; }
        if (reset && items.Count == 0)
            _list.Children.Add(new TextBlock { Text = UiText.T("لا توجد تحديثات في هذه الفترة.", "No updates in this period."), Foreground = WorkUi.Paint("#8A9AA5"), FontSize = 14 });
        foreach (var item in items) AddRow(item);
        if (items.Count > 0) _lastId = items[^1].EntryId;
        _more.Visibility = items.Count == PageSize ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddRow(ActivityFeedItem item)
    {
        var local = WorkUi.Local(item.CreatedDate);
        if (_lastDay != local.Date)
        {
            _lastDay = local.Date;
            var day = local.Date == DateTime.Today ? UiText.T("اليوم", "Today")
                : local.Date == DateTime.Today.AddDays(-1) ? UiText.T("أمس", "Yesterday")
                : $"{WorkUi.DayName(local.DayOfWeek)} {WorkUi.Date(local)}";
            _list.Children.Add(new TextBlock { Text = day, FontSize = 13, FontWeight = FontWeights.Bold, Foreground = WorkUi.Paint("#5B6B7A"),
                Margin = new Thickness(0, _list.Children.Count == 0 ? 0 : 12, 0, 6) });
        }
        _list.Children.Add(WorkUi.FeedRow(item, false, false, () => _openTask(item.TaskId), this));
    }
}
