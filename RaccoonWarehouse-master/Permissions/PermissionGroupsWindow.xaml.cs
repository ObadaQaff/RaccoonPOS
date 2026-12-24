using RaccoonWarehouse.Application.Service.Permissions;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Permissions;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace RaccoonWarehouse.Permissions;

public partial class PermissionGroupsWindow : Window
{
    private readonly IPermissionManagementService _service;
    private readonly ObservableCollection<PermissionGroupRowDto> _groups = new();
    private readonly ObservableCollection<SectionRow> _sections = new();
    private readonly ObservableCollection<UserRow> _users = new();
    private readonly ICollectionView _filteredUsersView;
    private int _id;

    public PermissionGroupsWindow(IPermissionManagementService service)
    {
        _service = service;
        InitializeComponent();
        GroupsList.ItemsSource = _groups;
        PermissionsList.ItemsSource = _sections;
        TemplateBox.ItemsSource = PermissionTemplateRegistry.All;
        UsersList.ItemsSource = _users;
        _filteredUsersView = CollectionViewSource.GetDefaultView(_users);
        _filteredUsersView.Filter = FilterUser;
        if (_filteredUsersView is ListCollectionView listView)
            listView.CustomSort = Comparer<object>.Create((left, right) =>
        {
            var leftSelected = left is UserRow { IsSelected: true };
            var rightSelected = right is UserRow { IsSelected: true };
            if (leftSelected != rightSelected) return leftSelected ? -1 : 1;
            return string.Compare((left as UserRow)?.User.Name, (right as UserRow)?.User.Name, StringComparison.CurrentCultureIgnoreCase);
        });
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try { await ReloadAsync(); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Error / خطأ"); Close(); }
    }

    private async Task ReloadAsync(int? selectedGroupId = null)
    {
        _groups.Clear();
        foreach (var group in await _service.GetGroupsAsync()) _groups.Add(group);
        _users.Clear();
        foreach (var user in await _service.GetUsersAsync())
            _users.Add(new UserRow(user, UpdateUsersSummary));
        GroupsSummary.Text = $"{_groups.Count} groups / مجموعة";
        UsersSummary.Text = $"{_users.Count} users / مستخدم";
        _filteredUsersView.Refresh();

        if (_groups.Count == 0)
        {
            New_Click(this, new RoutedEventArgs());
            return;
        }

        var selectedIndex = selectedGroupId.HasValue
            ? _groups.ToList().FindIndex(x => x.Id == selectedGroupId.Value)
            : 0;
        GroupsList.SelectedIndex = selectedIndex >= 0 ? selectedIndex : 0;
    }

    private async void Group_Selected(object sender, SelectionChangedEventArgs e)
    {
        if (GroupsList.SelectedItem is not PermissionGroupRowDto row) return;
        var group = await _service.GetGroupAsync(row.Id);
        if (group == null || !ReferenceEquals(GroupsList.SelectedItem, row)) return;

        _id = group.Id;
        GroupName.Text = group.Name;
        GroupDescription.Text = group.Description;
        GroupActive.IsChecked = group.IsActive;
        var selected = group.Permissions.ToDictionary(x => x.AreaKey, StringComparer.OrdinalIgnoreCase);
        var locked = group.IsProtectedAdministrator;
        var resolvedLevels = new Dictionary<string, PermissionLevel>(StringComparer.OrdinalIgnoreCase);
        foreach (var area in PermissionAreaRegistry.DisplayAreas)
            resolvedLevels[area.Key] = locked ? PermissionLevel.Admin : ResolveGroupPermission(area, selected, resolvedLevels);
        IEnumerable<PermissionOperationValue> operations = locked ? Array.Empty<PermissionOperationValue>() : group.Operations;
        IEnumerable<PermissionLimitValue> limits = locked ? Array.Empty<PermissionLimitValue>() : group.Limits;
        BuildSections(resolvedLevels, operations, locked, limits);

        var assignedUserIds = group.UserIds.ToHashSet();
        foreach (var user in _users)
            user.IsSelected = assignedUserIds.Contains(user.User.Id);
        _filteredUsersView.Refresh();
        UpdateUsersSummary();
    }

    private void New_Click(object? sender, RoutedEventArgs e)
    {
        _id = 0;
        GroupsList.SelectedIndex = -1;
        GroupName.Clear();
        GroupDescription.Clear();
        GroupActive.IsChecked = true;
        BuildSections(new Dictionary<string, PermissionLevel>(), Array.Empty<PermissionOperationValue>(), false);
        ClearUsers_Click(this, e);
        UserSearchBox.Clear();
        UpdateUsersSummary();
        GroupName.Focus();
    }

    private bool FilterUser(object item)
    {
        if (item is not UserRow row) return false;
        var user = row.User;
        var query = UserSearchBox?.Text?.Trim();
        if (string.IsNullOrWhiteSpace(query)) return true;
        return user.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
            || user.Id.ToString().Contains(query, StringComparison.OrdinalIgnoreCase)
            || (user.PhoneNumber?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    private void UserSearchBox_TextChanged(object sender, TextChangedEventArgs e) => _filteredUsersView.Refresh();

    private void SelectFilteredUsers_Click(object sender, RoutedEventArgs e)
    {
        foreach (var user in _users.Where(FilterUser)) user.IsSelected = true;
        _filteredUsersView.Refresh();
    }

    private void ClearUsers_Click(object sender, RoutedEventArgs e)
    {
        foreach (var user in _users) user.IsSelected = false;
        _filteredUsersView.Refresh();
    }

    private void UpdateUsersSummary() => UsersSummary.Text = $"{_users.Count(user => user.IsSelected)} selected / محدد من {_users.Count}";

    private void BuildSections(IReadOnlyDictionary<string, PermissionLevel> levels, IEnumerable<PermissionOperationValue> operations, bool locked, IEnumerable<PermissionLimitValue>? limits = null)
    {
        var explicitOperations = operations.ToDictionary(x => (x.AreaKey.ToUpperInvariant(), x.Operation), x => x.IsGranted);
        var periodLimits = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var limit in limits ?? Array.Empty<PermissionLimitValue>())
            if (limit.LimitKey == PermissionLimitRegistry.ReportMaxDays) periodLimits[limit.AreaKey] = limit.Value;
        _sections.Clear();
        SectionRow? section = null;
        foreach (var area in PermissionAreaRegistry.DisplayAreas)
        {
            var level = levels.TryGetValue(area.Key, out var value) ? value : PermissionLevel.None;
            if (area.ParentKey == null)
            {
                section = new SectionRow(area, level, locked);
                _sections.Add(section);
            }
            else section?.AddScreen(area, level, explicitOperations, periodLimits);
        }
        LockedNotice.Visibility = locked ? Visibility.Visible : Visibility.Collapsed;
        ApplyTemplateButton.IsEnabled = !locked;
        ApplyPermissionFilter();
    }

    private void PermissionSearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyPermissionFilter();

    private void ApplyPermissionFilter()
    {
        var query = PermissionSearchBox?.Text?.Trim() ?? string.Empty;
        foreach (var section in _sections) section.ApplyFilter(query);
    }

    private void TemplateBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TemplateBox.SelectedItem is PermissionTemplate template) TemplateHelp.ToolTip = template.ArabicHelp;
    }

    private void ApplyTemplate_Click(object sender, RoutedEventArgs e)
    {
        if (TemplateBox.SelectedItem is not PermissionTemplate template)
        {
            MessageBox.Show("اختر قالبًا أولًا. / Select a template first.", "Notice / تنبيه");
            return;
        }
        if (_sections.Any(x => x.Role.Level != PermissionLevel.None)
            && MessageBox.Show("سيتم استبدال الصلاحيات الظاهرة حاليًا بصلاحيات القالب، ولن يُحفظ شيء حتى تضغط «حفظ». هل تريد المتابعة؟ / Replace the current permissions with the template?",
                "Confirm / تأكيد", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        foreach (var section in _sections) section.ApplyTemplate(template);
        if (string.IsNullOrWhiteSpace(GroupName.Text)) GroupName.Text = template.ArabicName;
    }

    private void Duplicate_Click(object sender, RoutedEventArgs e)
    {
        var levels = _sections.SelectMany(x => x.ToPermissionValues()).ToDictionary(x => x.AreaKey, x => x.Level, StringComparer.OrdinalIgnoreCase);
        var operations = _sections.SelectMany(x => x.ToOperationValues()).ToList();
        var limits = _sections.SelectMany(x => x.ToLimitValues()).ToList();
        var name = GroupName.Text.Trim();
        _id = 0;
        GroupsList.SelectedIndex = -1;
        BuildSections(levels, operations, false, limits);
        GroupName.Text = name.Length == 0 ? string.Empty : $"{name} - نسخة";
        GroupActive.IsChecked = true;
        foreach (var user in _users) user.IsSelected = false;
        _filteredUsersView.Refresh();
        UpdateUsersSummary();
        GroupName.Focus();
    }

    private async void PreviewUser_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not PermissionUserDto user) return;
        try
        {
            var preview = await _service.GetUserAccessPreviewAsync(user.Id);
            if (preview == null) return;
            new UserAccessPreviewWindow(preview) { Owner = this }.ShowDialog();
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Error / خطأ"); }
    }

    private static PermissionLevel ResolveGroupPermission(
        RaccoonWarehouse.Domain.Permissions.PermissionArea area,
        IReadOnlyDictionary<string, PermissionValue> selected,
        IReadOnlyDictionary<string, PermissionLevel> resolved)
    {
        if (selected.TryGetValue(area.Key, out var explicitValue)) return explicitValue.Level;
        if (area.ParentKey == "GoalsTasks") return PermissionLevel.None;
        if (area.ParentKey is string parentKey && resolved.TryGetValue(parentKey, out var parentLevel))
            return parentLevel;
        var legacyKey = area.Key switch
        {
            "Sales" => "POS",
            "Accounting" => "Accounting",
            "Customers" => "Customers",
            "Employees" => "Employees",
            "HR" => "HR",
            "Users" => "Users",
            "Settings" => "Settings",
            _ => null
        };
        return legacyKey != null && selected.TryGetValue(legacyKey, out var legacyValue)
            ? legacyValue.Level : PermissionLevel.None;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var result = await _service.SaveGroupAsync(new PermissionGroupEditDto
            {
                Id = _id,
                Name = GroupName.Text,
                Description = GroupDescription.Text,
                IsActive = GroupActive.IsChecked == true,
                Permissions = _sections.SelectMany(x => x.ToPermissionValues()).ToList(),
                Operations = _sections.SelectMany(x => x.ToOperationValues()).ToList(),
                Limits = _sections.SelectMany(x => x.ToLimitValues()).ToList(),
                UserIds = _users.Where(user => user.IsSelected).Select(user => user.User.Id).ToList()
            });
            if (!result.Success)
            {
                MessageBox.Show(string.Join(Environment.NewLine, result.Errors), "Notice / تنبيه");
                return;
            }
            await ReloadAsync(result.Data);
            MessageBox.Show("Permission group saved successfully. / تم حفظ مجموعة الصلاحيات بنجاح.");
        }
        catch (Exception ex) { MessageBox.Show(ex.GetBaseException().Message, "Error / خطأ"); }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    public sealed class UserRow(PermissionUserDto user, Action selectionChanged) : INotifyPropertyChanged
    {
        private bool _isSelected;

        public PermissionUserDto User { get; } = user;

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
                selectionChanged();
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public sealed class SectionRow : INotifyPropertyChanged
    {
        private PermissionRoleInfo _role;
        private bool _isExpanded;
        private bool _updating;

        public SectionRow(PermissionArea area, PermissionLevel level, bool locked)
        {
            Key = area.Key;
            ArabicName = area.ArabicName;
            EnglishName = area.EnglishName;
            Help = PermissionHelpRegistry.AreaHelp(area.Key);
            IsEditable = !locked;
            _role = Roles.First(x => x.Level == level);
        }

        public string Key { get; }
        public string ArabicName { get; }
        public string Help { get; }
        public bool IsEditable { get; }
        public IReadOnlyList<PermissionRoleInfo> Roles => PermissionHelpRegistry.Roles;
        public IReadOnlyList<PermissionOperationInfo> Columns => PermissionOperationRegistry.All;
        public ObservableCollection<ScreenRow> Screens { get; } = new();
        public bool IsCustom => Screens.Any(x => !x.Matches(_role.Level));

        public PermissionRoleInfo Role
        {
            get => _role;
            set
            {
                if (value == null || ReferenceEquals(_role, value)) return;
                _role = value;
                _updating = true;
                foreach (var screen in Screens) screen.Apply(value.Level);
                _updating = false;
                Raise(nameof(Role));
                Raise(nameof(IsCustom));
            }
        }

        public bool IsExpanded
        {
            get => _isExpanded;
            set { if (_isExpanded == value) return; _isExpanded = value; Raise(nameof(IsExpanded)); Raise(nameof(ShowDetails)); }
        }

        public string EnglishName { get; }
        public bool IsVisible { get; private set; } = true;
        public bool ShowDetails => _isExpanded || _forceDetails;
        private bool _forceDetails;

        // Search: a matching section shows everything; otherwise only its matching screens, opened.
        public void ApplyFilter(string query)
        {
            var sectionMatches = query.Length == 0
                || ArabicName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || EnglishName.Contains(query, StringComparison.OrdinalIgnoreCase);
            var anyScreen = false;
            foreach (var screen in Screens)
            {
                screen.IsVisible = sectionMatches || screen.MatchesText(query);
                anyScreen |= screen.IsVisible;
            }
            IsVisible = sectionMatches || anyScreen;
            _forceDetails = query.Length > 0 && !sectionMatches && anyScreen;
            Raise(nameof(IsVisible));
            Raise(nameof(ShowDetails));
        }

        public void ApplyTemplate(PermissionTemplate template)
        {
            if (!IsEditable) return;
            var level = template.Sections.TryGetValue(Key, out var sectionLevel) ? sectionLevel : PermissionLevel.None;
            _role = Roles.First(x => x.Level == level);
            _updating = true;
            foreach (var screen in Screens)
            {
                var screenLevel = template.Screens.TryGetValue(screen.Key, out var own) ? own
                    : screen.ParentKey != null && template.Screens.TryGetValue(screen.ParentKey, out var inherited) ? inherited
                    : level;
                screen.Apply(screenLevel);
            }
            _updating = false;
            Raise(nameof(Role));
            Raise(nameof(IsCustom));
        }

        public void AddScreen(PermissionArea area, PermissionLevel level, IReadOnlyDictionary<(string, PermissionOperation), bool> explicitOperations, IReadOnlyDictionary<string, int> periodLimits)
            => Screens.Add(new ScreenRow(this, area, level, explicitOperations, area.ParentKey == Key ? 0 : 1,
                periodLimits.TryGetValue(area.Key, out var maxDays) ? maxDays : null));

        // Keeps the matrix consistent: any operation needs View, and a screen needs its parent screen.
        internal void OnCellChanged(ScreenRow screen, OperationCell cell)
        {
            if (_updating) return;
            _updating = true;
            if (cell.IsChecked)
            {
                screen.CheckPrimary();
                Screens.FirstOrDefault(x => x.Key == screen.ParentKey)?.CheckPrimary();
                if (_role.Level == PermissionLevel.None)
                {
                    _role = Roles.First(x => x.Level == PermissionLevel.View);
                    Raise(nameof(Role));
                }
            }
            else if (cell.Operation == screen.PrimaryOperation)
            {
                screen.Apply(PermissionLevel.None);
                foreach (var child in Screens.Where(x => x.ParentKey == screen.Key)) child.Apply(PermissionLevel.None);
            }
            _updating = false;
            Raise(nameof(IsCustom));
        }

        public IEnumerable<PermissionValue> ToPermissionValues()
            => new[] { new PermissionValue(Key, _role.Level) }.Concat(Screens.Select(x => new PermissionValue(x.Key, x.Level)));

        public IEnumerable<PermissionOperationValue> ToOperationValues() => Screens.SelectMany(x => x.ToOperationValues());

        public IEnumerable<PermissionLimitValue> ToLimitValues() => Screens.SelectMany(x => x.ToLimitValues());

        private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public sealed class ScreenRow : INotifyPropertyChanged
    {
        private bool _isVisible = true;
        public string EnglishName { get; }
        public bool IsVisible
        {
            get => _isVisible;
            set { if (_isVisible == value) return; _isVisible = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsVisible))); }
        }
        public bool MatchesText(string query)
            => ArabicName.Contains(query, StringComparison.OrdinalIgnoreCase) || EnglishName.Contains(query, StringComparison.OrdinalIgnoreCase);
        public event PropertyChangedEventHandler? PropertyChanged;

        public ScreenRow(SectionRow section, PermissionArea area, PermissionLevel level, IReadOnlyDictionary<(string, PermissionOperation), bool> explicitOperations, int depth, int? maxPeriodDays = null)
        {
            Key = area.Key;
            IsEditable = section.IsEditable;
            HasPeriodLimit = PermissionLimitRegistry.SupportsPeriodLimit(area.Key);
            // A saved value that is not one of the listed options falls back to the nearest wider option.
            SelectedPeriod = maxPeriodDays is int days
                ? PeriodOptions.FirstOrDefault(x => x.Days >= days) ?? PeriodOptions[0]
                : PeriodOptions[0];
            ParentKey = area.ParentKey;
            ArabicName = area.ArabicName;
            EnglishName = area.EnglishName;
            Help = PermissionHelpRegistry.AreaHelp(area.Key);
            Indent = new Thickness(depth * 18, 0, 0, 0);
            var applicable = PermissionOperationRegistry.ApplicableTo(area.Key);
            Cells = PermissionOperationRegistry.All.Select(info =>
            {
                var isApplicable = applicable.Contains(info.Operation);
                var isChecked = isApplicable && (explicitOperations.TryGetValue((area.Key.ToUpperInvariant(), info.Operation), out var granted)
                    ? granted
                    : PermissionOperationRegistry.IsImpliedBy(level, info.Operation));
                return new OperationCell(info, isApplicable, isChecked, section.IsEditable, cell => section.OnCellChanged(this, cell));
            }).ToList();
        }

        public string Key { get; }
        public string? ParentKey { get; }
        public string ArabicName { get; }
        public string Help { get; }
        public Thickness Indent { get; }
        public IReadOnlyList<OperationCell> Cells { get; }

        // "Longest period" picker, shown only for reports that support it.
        public bool IsEditable { get; }
        public bool HasPeriodLimit { get; }
        public IReadOnlyList<ReportPeriodLimitOption> PeriodOptions => PermissionLimitRegistry.PeriodOptions;
        public ReportPeriodLimitOption SelectedPeriod { get; set; }
        public string PeriodHelp => PermissionLimitRegistry.HelpArabic;

        public IEnumerable<PermissionLimitValue> ToLimitValues()
        {
            if (HasPeriodLimit && SelectedPeriod?.Days is int days && Level != PermissionLevel.None)
                yield return new PermissionLimitValue(Key, PermissionLimitRegistry.ReportMaxDays, days);
        }

        public PermissionLevel Level => PermissionOperationRegistry.LevelFor(Cells.Where(x => x.IsChecked).Select(x => x.Operation));

        public bool Matches(PermissionLevel level)
            => Cells.Where(x => x.IsApplicable).All(x => x.IsChecked == PermissionOperationRegistry.IsImpliedBy(level, x.Operation));

        public void Apply(PermissionLevel level)
        {
            foreach (var cell in Cells.Where(x => x.IsApplicable))
                cell.IsChecked = PermissionOperationRegistry.IsImpliedBy(level, cell.Operation);
        }

        // The operation every other one depends on: View for screens, Use for allow/deny features.
        public PermissionOperation PrimaryOperation => Cells.First(x => x.IsApplicable).Operation;
        public void CheckPrimary() => Check(PrimaryOperation);

        public void Check(PermissionOperation operation)
        {
            var cell = Cells.FirstOrDefault(x => x.IsApplicable && x.Operation == operation);
            if (cell != null) cell.IsChecked = true;
        }

        // Only the differences from what the saved level already implies are stored.
        public IEnumerable<PermissionOperationValue> ToOperationValues()
        {
            var level = Level;
            return Cells.Where(x => x.IsApplicable && x.IsChecked != PermissionOperationRegistry.IsImpliedBy(level, x.Operation))
                .Select(x => new PermissionOperationValue(Key, x.Operation, x.IsChecked));
        }
    }

    public sealed class OperationCell(PermissionOperationInfo info, bool isApplicable, bool isChecked, bool isEditable, Action<OperationCell> changed) : INotifyPropertyChanged
    {
        private bool _isChecked = isChecked;

        public PermissionOperation Operation { get; } = info.Operation;
        public string ArabicName { get; } = info.ArabicName;
        public bool IsApplicable { get; } = isApplicable;
        public bool IsEditable { get; } = isEditable;

        public bool IsChecked
        {
            get => _isChecked;
            set
            {
                if (_isChecked == value) return;
                _isChecked = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
                changed(this);
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
