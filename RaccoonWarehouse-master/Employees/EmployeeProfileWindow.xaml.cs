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
    private readonly ObservableCollection<EmployeeShiftDto> _shiftItems = new();
    private readonly ObservableCollection<EmployeeBranchDto> _branchItems = new();
    private sealed record UserRoleOption(string Label, UserRole Value)
    {
        public override string ToString() => Label;
    }
    public EmployeeProfileWindow(IEmployeeService employees, IShiftService shifts, IPermissionManagementService permissionManagement, IUserService users, IPermissionService permissions, IUserSession userSession, ILoadingService loading) { _employees = employees; _shifts = shifts; _permissionManagement = permissionManagement; _users = users; _permissions = permissions; _userSession = userSession; _loading = loading; InitializeComponent(); ShiftsGrid.ItemsSource = _shiftItems; BranchesGrid.ItemsSource = _branchItems; Status.ItemsSource = Enum.GetValues<EmployeeStatus>(); ContractType.ItemsSource = Enum.GetValues<EmploymentContractType>(); ShiftDay.ItemsSource = Enum.GetValues<DayOfWeek>(); UserRoleSelector.ItemsSource = Enum.GetValues<UserRole>().Select(role => new UserRoleOption(GetRoleLabel(role), role)).ToList(); if (ContractStartDate.Parent is FrameworkElement contractStartPanel) contractStartPanel.Visibility = Visibility.Collapsed; ApplyAccessMode(); }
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
        ShiftTemplate.ItemsSource = await _shifts.GetTemplatesAsync();
        FullName.Text = x.FullName; PhoneNumber.Text = x.PhoneNumber; NationalId.Text = x.NationalId; Email.Text = x.Email; Address.Text = x.Address; MonthlySalary.Text = x.MonthlyBasicSalary.ToString(CultureInfo.InvariantCulture); EmploymentDate.SelectedDate = x.EmploymentDate ?? x.ContractStartDate; Status.SelectedItem = x.Status; ContractEndDate.SelectedDate = x.ContractEndDate; SocialSecurityEnrolled.IsChecked = x.SocialSecurityEnrolled; SocialSecurityNumber.Text = x.SocialSecurityNumber; PrimaryBranch.SelectedValue = x.PrimaryBranchId; await LoadSelectedUserAsync(x.UserId); StatusText.Text = x.Status.ToString(); _shiftItems.Clear(); foreach (var shift in details.Shifts) _shiftItems.Add(shift); await LoadPermissionSummaryAsync(x.UserId);
    }

    public async Task InitializeForCurrentUserAsync()
    {
        if (_userSession.CurrentUserId is not int userId)
            throw new InvalidOperationException("No signed-in user was found.");

        var userResult = await _users.GetByIdAsync(userId);
        var user = userResult.Data ?? throw new InvalidOperationException("The current user was not found.");
        _id = null;
        _isSelfProfile = true;
        _selectedUser = new EmployeeUserLookupDto(user.Id, user.UserNumber, user.Name, user.PhoneNumber, user.Role);
        SetShiftsTabVisible(false);
        FullName.Text = user.Name;
        PhoneNumber.Text = user.PhoneNumber;
        ApplyAccessMode();
    }
    private void ApplyAccessMode()
    {
        _canManageEmployeeProfile = _permissions.HasPermission("Employees.EmployeeProfiles", PermissionLevel.Manage)
            || _permissions.HasPermission("Employees", PermissionLevel.Manage);
        _canManageRoles = _permissions.HasPermission("Users.AccountRoles", PermissionLevel.Admin)
            || _permissions.HasPermission("Users.UserManagement", PermissionLevel.Admin);
        _isSelfProfile = _isSelfProfile
            || (!_canManageEmployeeProfile
                && _userSession.CurrentUserId is int currentUserId
                && _selectedUser?.Id == currentUserId);

        FullName.IsEnabled = _canManageEmployeeProfile || _isSelfProfile;
        PhoneNumber.IsEnabled = _canManageEmployeeProfile || _isSelfProfile;
        NationalId.IsReadOnly = !_canManageEmployeeProfile;
        Email.IsReadOnly = !_canManageEmployeeProfile;
        Address.IsReadOnly = !_canManageEmployeeProfile;
        UserRoleSelector.IsEnabled = _canManageRoles;
        PrimaryBranch.IsEnabled = _canManageEmployeeProfile;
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
                string.IsNullOrWhiteSpace(Password.Password) ? null : Password.Password);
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

        var result = await _employees.SaveAsync(new EmployeeEditDto { Id = _id ?? 0, FullName = FullName.Text, PhoneNumber = PhoneNumber.Text, NationalId = NationalId.Text, Email = Email.Text, Address = Address.Text, MonthlyBasicSalary = salary, EmploymentDate = employmentStartDate, Status = Status.SelectedItem is EmployeeStatus s ? s : EmployeeStatus.Active, ContractType = ContractType.SelectedItem is EmploymentContractType c ? c : EmploymentContractType.Indefinite, ContractStartDate = employmentStartDate, ContractEndDate = ContractEndDate.SelectedDate, SocialSecurityEnrolled = SocialSecurityEnrolled.IsChecked == true, SocialSecurityNumber = SocialSecurityNumber.Text, PrimaryBranchId = primaryBranchId, UserId = _selectedUser?.Id });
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
        UserRole.Casher => "Casher / كاشير",
        UserRole.Customer => "Customer / عميل",
        UserRole.Supplier => "Supplier / مورد",
        UserRole.Manager => "Manager / مدير مستودع",
        UserRole.HR => "HR / موارد بشرية",
        UserRole.Doctor => "Doctor / طبيب",
        UserRole.Pharmacy => "Pharmacy / صيدلية",
        UserRole.PharmaceuticalWarehouse => "Pharmaceutical warehouse / مستودع أدوية",
        _ => role.ToString()
    };
    private async void Deactivate_Click(object sender, RoutedEventArgs e) { if (_id is int id && MessageBox.Show("هل تريد تعطيل هذا الموظف؟", "تأكيد", MessageBoxButton.YesNo) == MessageBoxResult.Yes) { var result = await _employees.DeactivateAsync(id); if (!result.Success) MessageBox.Show(result.Message); else { MessageBox.Show("تم تعطيل الموظف."); Close(); } } }
    private async void AssignShift_Click(object sender, RoutedEventArgs e)
    {
        if (_id is not int id || ShiftTemplate.SelectedValue is not int templateId || ShiftDay.SelectedItem is not DayOfWeek day)
        {
            MessageBox.Show("يرجى حفظ الموظف واختيار الوردية واليوم أولاً.", "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _loading.Show();
        try
        {
            var result = await _shifts.SaveAssignmentAsync(new EmployeeShiftAssignmentEditDto { EmployeeId = id, ShiftTemplateId = templateId, DayOfWeek = day });
            if (!result.Success)
                MessageBox.Show(string.Join(Environment.NewLine, result.Errors));
            else
                await InitializeAsync(id);
        }
        finally
        {
            _loading.Hide();
        }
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
