using RaccoonWarehouse.Application.Service.Employees;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Employees.DTOs;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.Employees;

public partial class EmployeeProfileWindow : Window
{
    private readonly IEmployeeService _employees;
    private readonly IShiftService _shifts;
    private readonly IUserService _users;
    private readonly IPermissionManagementService _permissionManagement;
    private readonly IPermissionService _permissions;
    private readonly IUserSession _userSession;
    private readonly ILoadingService _loading;
    private int? _id;
    private EmployeeUserLookupDto? _selectedUser;
    private bool _isLoadingUser;
    private bool _canManageEmployeeProfile;
    private bool _canManageRoles;
    private bool _isSelfProfile;
    // Every shift assignment of the employee (history included) and the templates; the tab shows the weekly pattern.
    private IReadOnlyList<EmployeeShiftDto> _shiftDetails = Array.Empty<EmployeeShiftDto>();
    private IReadOnlyList<ShiftTemplateListItemDto> _shiftTemplates = Array.Empty<ShiftTemplateListItemDto>();
    private bool _shiftsBusy;
    private readonly ObservableCollection<EmployeeBranchDto> _branchItems = new();
    private sealed record UserRoleOption(string Label, UserRole Value)
    {
        public override string ToString() => Label;
    }
    public EmployeeProfileWindow(IEmployeeService employees, IShiftService shifts, IPermissionManagementService permissionManagement, IUserService users, IPermissionService permissions, IUserSession userSession, ILoadingService loading) { _employees = employees; _shifts = shifts; _permissionManagement = permissionManagement; _users = users; _permissions = permissions; _userSession = userSession; _loading = loading; InitializeComponent(); ApplyShiftsTabText(); BranchesGrid.ItemsSource = _branchItems; Status.ItemsSource = Enum.GetValues<EmployeeStatus>(); ContractType.ItemsSource = Enum.GetValues<EmploymentContractType>(); UserRoleSelector.ItemsSource = Enum.GetValues<UserRole>().Where(RaccoonWarehouse.Domain.Settings.BusinessProfile.IsRoleOffered).Select(role => new UserRoleOption(GetRoleLabel(role), role)).ToList(); if (ContractStartDate.Parent is FrameworkElement contractStartPanel) contractStartPanel.Visibility = Visibility.Collapsed; ApplyAccessMode(); }
    public async Task InitializeAsync(int? id)
    {
        _id = id;
        _isSelfProfile = false;
        var branches = await _employees.GetBranchesAsync();
        PrimaryBranch.ItemsSource = branches;
        AdditionalBranch.ItemsSource = branches;
        SetShiftsTabVisible(id is int);
        if (id is not int employeeId)
        {
            Status.SelectedItem = EmployeeStatus.Active;
            ContractType.SelectedItem = EmploymentContractType.Indefinite;
            EmploymentDate.SelectedDate = DateTime.Today;
            if (branches.Count > 0)
                PrimaryBranch.SelectedIndex = 0;
            return;
        }
        var details = await _employees.GetAsync(employeeId) ?? throw new InvalidOperationException("Employee was not found."); var x = details.Employee; _branchItems.Clear(); foreach (var branch in details.Branches) _branchItems.Add(branch);
        _shiftTemplates = await _shifts.GetTemplatesAsync();
        FullName.Text = x.FullName; PhoneNumber.Text = x.PhoneNumber; NationalId.Text = x.NationalId; Email.Text = x.Email; Address.Text = x.Address; MonthlySalary.Text = x.MonthlyBasicSalary.ToString(CultureInfo.InvariantCulture); EmploymentDate.SelectedDate = x.EmploymentDate ?? x.ContractStartDate; Status.SelectedItem = x.Status; ContractType.SelectedItem = x.ContractType; JobTitle.Text = x.JobTitle; ContractStartDate.SelectedDate = x.ContractStartDate; ContractEndDate.SelectedDate = x.ContractEndDate; SocialSecurityEnrolled.IsChecked = x.SocialSecurityEnrolled; SocialSecurityNumber.Text = x.SocialSecurityNumber; PrimaryBranch.SelectedValue = x.PrimaryBranchId; await LoadSelectedUserAsync(x.UserId); StatusText.Text = x.Status.ToString(); _shiftDetails = details.Shifts.ToList(); RenderShiftRows(); await LoadPermissionSummaryAsync(x.UserId);
    }

    public async Task InitializeForCurrentUserAsync()
    {
        if (_userSession.CurrentUserId is not int userId)
            throw new InvalidOperationException("No signed-in user was found.");

        var userResult = await _users.GetByIdAsync(userId);
        var user = userResult.Data ?? throw new InvalidOperationException("The current user was not found.");
        _id = null;
        _isSelfProfile = true;
        var branches = await _employees.GetBranchesAsync();
        PrimaryBranch.ItemsSource = branches;
        AdditionalBranch.ItemsSource = branches;
        var employeeDetails = await _employees.GetByUserIdAsync(userId);
        ApplySelectedUser(
            new EmployeeUserLookupDto(user.Id, user.UserNumber, user.Name, user.PhoneNumber, user.Role),
            overwriteEmployeeFields: false);
        SetShiftsTabVisible(false);
        FullName.Text = user.Name;
        PhoneNumber.Text = user.PhoneNumber;
        if (employeeDetails?.Employee is { } employee)
        {
            PrimaryBranch.SelectedValue = employee.PrimaryBranchId;
            NationalId.Text = employee.NationalId ?? string.Empty;
            Address.Text = employee.Address ?? string.Empty;
            Email.Text = employee.Email ?? string.Empty;
        }
        ApplyAccessMode();
        FullName.IsEnabled = true;
        PhoneNumber.IsEnabled = true;
        FullName.IsReadOnly = false;
        PhoneNumber.IsReadOnly = false;
        Password.IsEnabled = true;
        ConfirmPassword.IsEnabled = true;
    }
    private void ApplyAccessMode()
    {
        _canManageEmployeeProfile = !_isSelfProfile
            && (_permissions.HasPermission("Employees.EmployeeProfiles", PermissionLevel.Manage)
                || _permissions.HasPermission("Employees", PermissionLevel.Manage));
        _canManageRoles = _permissions.HasPermission("Users.AccountRoles", PermissionLevel.Admin)
            || _permissions.HasPermission("Users.UserManagement", PermissionLevel.Admin);
        _isSelfProfile = _isSelfProfile
            || (!_canManageEmployeeProfile
                && _userSession.CurrentUserId is int currentUserId
                && _selectedUser?.Id == currentUserId);

        FullName.IsEnabled = _canManageEmployeeProfile || _isSelfProfile;
        PhoneNumber.IsEnabled = _canManageEmployeeProfile || _isSelfProfile;
        NationalId.IsReadOnly = !_canManageEmployeeProfile && !_isSelfProfile;
        Email.IsReadOnly = !_canManageEmployeeProfile && !_isSelfProfile;
        Address.IsReadOnly = !_canManageEmployeeProfile && !_isSelfProfile;
        UserRoleSelector.IsEnabled = _canManageRoles;
        PrimaryBranch.IsEnabled = _canManageEmployeeProfile && !_isSelfProfile;
        Status.IsEnabled = _canManageEmployeeProfile;
        ContractType.IsEnabled = _canManageEmployeeProfile;
        EmploymentDate.IsEnabled = _canManageEmployeeProfile;
        ContractEndDate.IsEnabled = _canManageEmployeeProfile;
        MonthlySalary.IsReadOnly = !_canManageEmployeeProfile;
        SocialSecurityEnrolled.IsEnabled = _canManageEmployeeProfile;
        SocialSecurityNumber.IsReadOnly = !_canManageEmployeeProfile;
        SelectUserButton.IsEnabled = _canManageEmployeeProfile;
        CreateUserButton.IsEnabled = _canManageEmployeeProfile;
        ClearUserButton.IsEnabled = _canManageEmployeeProfile;
        ManagePermissionsButton.IsEnabled = _canManageRoles;
        PasswordPanel.Visibility = _isSelfProfile ? Visibility.Visible : Visibility.Collapsed;
        ConfirmPasswordPanel.Visibility = PasswordPanel.Visibility;

        if (_isSelfProfile)
        {
            ContractTab.Visibility = Visibility.Collapsed;
            AdditionalBranchesTab.Visibility = Visibility.Collapsed;
            ShiftsTab.Visibility = Visibility.Collapsed;
            PermissionsTab.Visibility = Visibility.Collapsed;
        }
        else
        {
            ContractTab.Visibility = Visibility.Visible;
            AdditionalBranchesTab.Visibility = Visibility.Visible;
            PermissionsTab.Visibility = Visibility.Visible;
        }
    }
    private async Task LoadPermissionSummaryAsync(int? userId)
    {
        if (userId is not int id) { PermissionSummary.Text = "لا يوجد حساب مستخدم مرتبط بهذا الموظف."; return; }
        try { PermissionSummary.Text = await BuildPermissionSummaryAsync(id); }
        catch (UnauthorizedAccessException) { PermissionSummary.Text = "عرض الصلاحيات يتطلب صلاحية إدارة مجموعات الصلاحيات."; }
    }
    private async Task<string> BuildPermissionSummaryAsync(int userId)
    {
        var summary = await _permissionManagement.GetUserAccessAsync(userId);
        if (summary == null) return "لم يتم العثور على الحساب.";
        var groups = summary.GroupNames.Count == 0 ? "لا توجد مجموعات" : string.Join("، ", summary.GroupNames);
        var permissions = summary.EffectivePermissions.Count == 0 ? "لا توجد صلاحيات فعالة" : string.Join("، ", summary.EffectivePermissions.Select(x => $"{x.AreaKey}: {x.Level}"));
        return $"المجموعات: {groups}\nالصلاحيات الفعالة: {permissions}";
    }
    private void ManagePermissions_Click(object sender, RoutedEventArgs e) => WindowManager.Show<RaccoonWarehouse.Permissions.PermissionGroupsWindow>(WindowSizeType.LargeRectangle);
    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!_canManageEmployeeProfile)
        {
            if (_userSession.CurrentUserId is not int userId || _selectedUser?.Id != userId)
            {
                MessageBox.Show(UiText.T("يمكنك تعديل ملفك الشخصي فقط.", "You can only edit your own profile."));
                return;
            }

            if (Password.Password != ConfirmPassword.Password)
            {
                MessageBox.Show(UiText.T("تأكيد كلمة المرور غير مطابق.", "Password confirmation does not match."));
                return;
            }

            var profileResult = await _users.UpdateMyProfileAsync(
                userId,
                FullName.Text,
                PhoneNumber.Text,
                string.IsNullOrWhiteSpace(Password.Password) ? null : Password.Password,
                NationalId.Text, Address.Text, Email.Text);
            if (!profileResult.Success)
            {
                MessageBox.Show(string.Join(Environment.NewLine, profileResult.Errors));
                return;
            }

            MessageBox.Show(UiText.T("تم تحديث الملف الشخصي.", "Profile updated."));
            DialogResult = true;
            Close();
            return;
        }

        if (!decimal.TryParse(MonthlySalary.Text, NumberStyles.Number, CultureInfo.InvariantCulture, out var salary)) salary = 0;
        if (PrimaryBranch.SelectedValue is not int primaryBranchId || primaryBranchId <= 0)
        {
            MessageBox.Show(
                UiText.T("يرجى اختيار الفرع الرئيسي للموظف.", "Please select the employee's primary branch."),
                UiText.T("بيانات ناقصة", "Missing data"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var employmentStartDate = EmploymentDate.SelectedDate ?? DateTime.Today;
        if (_id is null && _selectedUser is null)
        {
            MessageBox.Show(UiText.T("يرجى اختيار حساب مستخدم أولاً.", "Please select a user account first."), UiText.T("بيانات ناقصة", "Missing data"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var result = await _employees.SaveAsync(new EmployeeEditDto { Id = _id ?? 0, FullName = FullName.Text, PhoneNumber = PhoneNumber.Text, NationalId = NationalId.Text, Email = Email.Text, Address = Address.Text, MonthlyBasicSalary = salary, EmploymentDate = employmentStartDate, Status = Status.SelectedItem is EmployeeStatus s ? s : EmployeeStatus.Active, ContractType = ContractType.SelectedItem is EmploymentContractType c ? c : EmploymentContractType.Indefinite, ContractStartDate = ContractStartDate.SelectedDate ?? employmentStartDate, ContractEndDate = ContractEndDate.SelectedDate, JobTitle = JobTitle.Text, SocialSecurityEnrolled = SocialSecurityEnrolled.IsChecked == true, SocialSecurityNumber = SocialSecurityNumber.Text, PrimaryBranchId = primaryBranchId, UserId = _selectedUser?.Id });
        if (!result.Success) { MessageBox.Show(string.Join(Environment.NewLine, result.Errors)); return; } MessageBox.Show(UiText.T("تم حفظ الموظف.", "Employee saved.")); DialogResult = true; Close();
    }
    private async void SelectUser_Click(object sender, RoutedEventArgs e) => await SelectUserAsync(overwriteEmployeeFields: true);
    private void ClearUser_Click(object sender, RoutedEventArgs e)
    {
        _selectedUser = null;
        UserAccountDisplay.Clear();
        _isLoadingUser = true;
        try { UserRoleSelector.SelectedIndex = -1; }
        finally { _isLoadingUser = false; }
    }

    private async void CreateUser_Click(object sender, RoutedEventArgs e)
    {
        CreateUser? dialog = null;
        await WindowManager.ShowDialogAsync<CreateUser>(WindowSizeType.MediumRectangle, window =>
        {
            dialog = window;
            window.Owner = this;
            window.InitializeForEmployeeQuickCreate(FullName.Text, PhoneNumber.Text);
            return Task.CompletedTask;
        });

        if (dialog?.CreatedUserId is int userId)
        {
            await LoadSelectedUserAsync(userId);
            if (_selectedUser is not null)
                ApplySelectedUser(_selectedUser, overwriteEmployeeFields: true);
        }
    }

    private async void UserRoleSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingUser || !_canManageRoles || _selectedUser is null || UserRoleSelector.SelectedValue is not UserRole role)
            return;

        var previousRole = _selectedUser.Role;
        var result = await _users.UpdateRoleAsync(_selectedUser.Id, role);
        if (!result.Success)
        {
            MessageBox.Show(
                string.Join(Environment.NewLine, result.Errors),
                UiText.T("تعذر تحديث دور المستخدم.", "Unable to update user role."),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            _isLoadingUser = true;
            try { UserRoleSelector.SelectedValue = previousRole; }
            finally { _isLoadingUser = false; }
            return;
        }

        _selectedUser = _selectedUser with { Role = role };
    }
    private async Task SelectUserAsync(bool overwriteEmployeeFields)
    {
        EmployeeUserSearchWindow? dialog = null;
        await WindowManager.ShowDialogAsync<EmployeeUserSearchWindow>(WindowSizeType.MediumRectangle, window =>
        {
            dialog = window;
            window.Owner = this;
            return window.InitializeAsync();
        });

        if (dialog?.SelectedUser is EmployeeUserLookupDto user)
            ApplySelectedUser(user, overwriteEmployeeFields);
    }
    private async Task LoadSelectedUserAsync(int? userId)
    {
        if (userId is not int id)
        {
            _selectedUser = null;
            UserAccountDisplay.Clear();
            _isLoadingUser = true;
            try { UserRoleSelector.SelectedIndex = -1; }
            finally { _isLoadingUser = false; }
            return;
        }

        var users = await _employees.SearchUsersAsync(id.ToString(CultureInfo.InvariantCulture));
        var user = users.FirstOrDefault(x => x.Id == id);
        if (user != null)
            ApplySelectedUser(user, overwriteEmployeeFields: false);
    }
    private void ApplySelectedUser(EmployeeUserLookupDto user, bool overwriteEmployeeFields)
    {
        _selectedUser = user;
        UserAccountDisplay.Text = $"{user.Name} | {user.UserNumber} | {user.PhoneNumber ?? "—"}";
        _isLoadingUser = true;
        try { UserRoleSelector.SelectedValue = user.Role; }
        finally { _isLoadingUser = false; }
        if (overwriteEmployeeFields)
        {
            FullName.Text = user.Name;
            PhoneNumber.Text = user.PhoneNumber ?? string.Empty;
        }
    }
    private static string GetRoleLabel(UserRole role) => role switch
    {
        UserRole.Admin => "Admin / مدير",
        UserRole.Casher => global::RaccoonWarehouse.Localization.UserRoleDisplayConverter.PharmacistLabel,
        UserRole.Customer => "Customer / عميل",
        UserRole.Supplier => "Supplier / مورد",
        UserRole.Manager => "Manager / مدير مستودع",
        UserRole.HR => "HR / موارد بشرية",
        UserRole.Doctor => "Doctor / طبيب",
        UserRole.Pharmacy => "Pharmacy / صيدلية",
        UserRole.PharmaceuticalWarehouse => "Pharmaceutical warehouse / مستودع أدوية",
        UserRole.Delegate => "Sales rep / مندوب",
        _ => role.ToString()
    };
    private async void Deactivate_Click(object sender, RoutedEventArgs e) { if (_id is int id && MessageBox.Show("هل تريد تعطيل هذا الموظف؟", "تأكيد", MessageBoxButton.YesNo) == MessageBoxResult.Yes) { var result = await _employees.DeactivateAsync(id); if (!result.Success) MessageBox.Show(result.Message); else { MessageBox.Show("تم تعطيل الموظف."); Close(); } } }
    private void ApplyShiftsTabText()
    {
        ShiftsHint.Text = UiText.T(
            "وردية واحدة لكل يوم. التغيير يبدأ من التاريخ المحدد فصاعداً ويتكرر كل أسبوع، والأسابيع السابقة تبقى كما هي. نفس بيانات جدول الدوام الأسبوعي.",
            "One shift per day. A change applies from the chosen date onward and repeats every week; earlier weeks stay as they were. Same data as the weekly roster.");
        ShiftFromDateLabel.Text = UiText.T("يبدأ التغيير من تاريخ", "Change applies from");
        BulkShiftLabel.Text = UiText.T("تعبئة سريعة بوردية", "Quick fill with a shift");
        FillShiftDaysButton.Content = UiText.T("تعبئة أيام عمل الوردية", "Fill the shift's working days");
        ShiftDayHeader.Text = UiText.T("اليوم", "Day");
        ShiftCurrentHeader.Text = UiText.T("الوردية الحالية", "Current shift");
        ShiftNewHeader.Text = UiText.T("الوردية الجديدة", "New shift");
        SaveShiftsButton.Content = UiText.T("حفظ الورديات", "Save shifts");
        ShiftFromDate.SelectedDate = DateTime.Today;
    }

    // First date on or after "from" that falls on the weekday.
    private static DateTime NextDateOf(DayOfWeek day, DateTime from)
        => from.Date.AddDays(((int)day - (int)from.DayOfWeek + 7) % 7);

    // Builds the 7 rows (Saturday first) as the pattern stands on the chosen date.
    private void RenderShiftRows()
    {
        var from = ShiftFromDate.SelectedDate ?? DateTime.Today;
        var activeTemplates = _shiftTemplates.Where(t => t.IsActive).OrderBy(t => t.Name).ToList();
        var activeIds = activeTemplates.Select(t => t.Id).ToHashSet();
        var options = new List<ShiftOption> { new(0, UiText.T("راحة (بدون وردية)", "Rest (no shift)")) };
        options.AddRange(activeTemplates.Select(t => new ShiftOption(t.Id, ShiftLabel(t.Name, t.StartTime, t.EndTime))));

        BulkShift.ItemsSource = activeTemplates.Select(t => new ShiftOption(t.Id, ShiftLabel(t.Name, t.StartTime, t.EndTime))).ToList();
        ShiftDaysList.ItemsSource = ShiftDayNames.WeekOrder.Select(day =>
        {
            var date = NextDateOf(day, from);
            var current = _shiftDetails
                .Where(a => a.IsActive && a.DayOfWeek == day && activeIds.Contains(a.ShiftTemplateId)
                    && a.StartDate.Date <= date && (a.EndDate == null || a.EndDate.Value.Date >= date))
                .OrderBy(a => a.StartTime)
                .ToList();
            return new ShiftDayRow(day, current, options);
        }).ToList();

        var noTemplates = activeTemplates.Count == 0;
        SaveShiftsButton.IsEnabled = !noTemplates;
        FillShiftDaysButton.IsEnabled = !noTemplates;
        if (noTemplates)
            SetShiftMessage(UiText.T("لا توجد ورديات فعّالة. أضف وردية من شاشة قوالب الورديات أولاً.", "There are no active shifts. Add one from the shift templates screen first."), true);
    }

    private static string ShiftLabel(string name, TimeSpan start, TimeSpan end)
        => name + "  (" + RaccoonWarehouse.Helpers.Converters.TimeOfDay12Converter.Format(start) + " – " + RaccoonWarehouse.Helpers.Converters.TimeOfDay12Converter.Format(end) + ")";

    private void SetShiftMessage(string text, bool isError)
    {
        ShiftMessage.Text = text;
        ShiftMessage.Foreground = new System.Windows.Media.SolidColorBrush(isError
            ? System.Windows.Media.Color.FromRgb(0xC6, 0x28, 0x28)
            : System.Windows.Media.Color.FromRgb(0x1E, 0x7B, 0x3A));
    }

    private void ShiftFromDate_Changed(object? sender, SelectionChangedEventArgs e)
    {
        // Nothing to show before an employee is loaded (the constructor sets the default date).
        if (!IsInitialized || ShiftDaysList == null || _id is null)
            return;
        ShiftMessage.Text = string.Empty;
        RenderShiftRows();
    }

    // Puts the chosen shift on its own working days in the list; nothing is saved until "Save shifts".
    private void FillShiftDays_Click(object sender, RoutedEventArgs e)
    {
        if (BulkShift.SelectedValue is not int templateId || _shiftTemplates.FirstOrDefault(t => t.Id == templateId) is not { } template)
        {
            SetShiftMessage(UiText.T("اختر وردية للتعبئة السريعة أولاً.", "Pick a shift for the quick fill first."), true);
            return;
        }

        foreach (var row in ShiftDaysList.Items.OfType<ShiftDayRow>())
            row.SelectedId = template.WorkingDays.Contains(row.Day) ? templateId : 0;
        SetShiftMessage(UiText.T("تمت التعبئة. اضغط «حفظ الورديات» للتثبيت.", "Filled. Press \"Save shifts\" to apply."), false);
    }

    private async void SaveShifts_Click(object sender, RoutedEventArgs e)
    {
        if (_shiftsBusy)
            return;
        if (_id is not int id)
        {
            SetShiftMessage(UiText.T("احفظ الموظف الجديد أولاً ثم أسند الورديات.", "Save the new employee first, then assign shifts."), true);
            return;
        }
        if (ShiftFromDate.SelectedDate is not DateTime from)
        {
            SetShiftMessage(UiText.T("اختر تاريخ بداية التغيير.", "Pick the date the change applies from."), true);
            return;
        }

        var changed = ShiftDaysList.Items.OfType<ShiftDayRow>().Where(r => r.IsChanged).ToList();
        if (changed.Count == 0)
        {
            SetShiftMessage(UiText.T("لا يوجد تغيير للحفظ. اختر وردية مختلفة ليوم واحد على الأقل.", "Nothing to save. Pick a different shift for at least one day."), true);
            return;
        }

        _shiftsBusy = true;
        _loading.Show();
        try
        {
            foreach (var row in changed)
            {
                var result = await _shifts.SetRosterCellAsync(id, NextDateOf(row.Day, from), row.SelectedId == 0 ? null : row.SelectedId);
                if (!result.Success)
                {
                    SetShiftMessage(row.DayName + ": " + (result.Errors.Count > 0 ? string.Join(" ", result.Errors) : result.Message), true);
                    await ReloadShiftsAsync(id);
                    return;
                }
            }

            await ReloadShiftsAsync(id);
            SetShiftMessage(UiText.T($"تم حفظ ورديات {changed.Count} يوم.", $"Saved the shifts of {changed.Count} day(s)."), false);
        }
        catch (UnauthorizedAccessException)
        {
            SetShiftMessage(UiText.T("لا تملك صلاحية تعديل الورديات.", "You do not have permission to change shifts."), true);
        }
        catch (Exception ex)
        {
            SetShiftMessage(ex.Message, true);
        }
        finally
        {
            _loading.Hide();
            _shiftsBusy = false;
        }
    }

    // Reloads only the shifts so unsaved edits in the other tabs stay as they are.
    private async Task ReloadShiftsAsync(int id)
    {
        var details = await _employees.GetAsync(id);
        if (details == null)
            return;
        _shiftDetails = details.Shifts.ToList();
        RenderShiftRows();
    }

    private sealed record ShiftOption(int Id, string Name);

    private sealed class ShiftDayRow : System.ComponentModel.INotifyPropertyChanged
    {
        private readonly int _currentId;
        private readonly bool _hasDuplicates;
        private int _selectedId;

        public ShiftDayRow(DayOfWeek day, IReadOnlyList<EmployeeShiftDto> current, IReadOnlyList<ShiftOption> options)
        {
            Day = day;
            DayName = ShiftDayNames.Name(day);
            Options = options;
            _currentId = current.Count > 0 ? current[0].ShiftTemplateId : 0;
            // More than one shift on the same day (old data): saving the day keeps only the chosen one.
            _hasDuplicates = current.Count > 1;
            _selectedId = _currentId;
            CurrentText = current.Count == 0
                ? UiText.T("راحة", "Rest")
                : string.Join(" + ", current.Select(a => ShiftLabel(a.ShiftName, a.StartTime, a.EndTime)))
                    + (_hasDuplicates ? UiText.T("  — أكثر من وردية، احفظ اليوم لتصحيحه", "  — more than one shift, save the day to fix it") : string.Empty);
            CurrentBrush = new System.Windows.Media.SolidColorBrush(_hasDuplicates
                ? System.Windows.Media.Color.FromRgb(0xC6, 0x28, 0x28)
                : current.Count == 0 ? System.Windows.Media.Color.FromRgb(0x5B, 0x6B, 0x7A) : System.Windows.Media.Color.FromRgb(0x1F, 0x2A, 0x37));
        }

        public DayOfWeek Day { get; }
        public string DayName { get; }
        public string CurrentText { get; }
        public System.Windows.Media.Brush CurrentBrush { get; }
        public IReadOnlyList<ShiftOption> Options { get; }
        public bool IsChanged => _hasDuplicates || _selectedId != _currentId;

        public int SelectedId
        {
            get => _selectedId;
            set
            {
                if (_selectedId == value)
                    return;
                _selectedId = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(SelectedId)));
            }
        }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    private void SetShiftsTabVisible(bool visible)
    {
        var shiftsTab = ProfileTabs.Items.OfType<System.Windows.Controls.TabItem>().FirstOrDefault(tab => string.Equals(tab.Header?.ToString(), "الورديات", StringComparison.Ordinal));
        if (shiftsTab != null)
            shiftsTab.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }
    private async void AssignBranch_Click(object sender, RoutedEventArgs e)
    {
        if (AdditionalBranch.SelectedValue is not int branchId)
        {
            var createWindow = new CreateBranchWindow(_employees) { Owner = this };
            if (createWindow.ShowDialog() == true)
            {
                var branches = await _employees.GetBranchesAsync();
                PrimaryBranch.ItemsSource = branches;
                AdditionalBranch.ItemsSource = branches;
                if (createWindow.CreatedBranchId is int createdBranchId)
                {
                    PrimaryBranch.SelectedValue = createdBranchId;
                    AdditionalBranch.SelectedValue = createdBranchId;
                }
            }
            return;
        }
        if (_id is not int id)
        {
            MessageBox.Show("يرجى حفظ الموظف أولاً ثم إضافة الفروع الإضافية.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var result = await _employees.SaveBranchAssignmentAsync(new EmployeeBranchAssignmentEditDto { EmployeeId = id, BranchId = branchId });
        if (!result.Success) MessageBox.Show(string.Join(Environment.NewLine, result.Errors)); else await InitializeAsync(id);
    }
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
