using RaccoonWarehouse.Application.Service.Delegates;
using RaccoonWarehouse.Application.Service.Employees;
using RaccoonWarehouse.Application.Service.Settings;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Application.Service.Warehouses;
using RaccoonWarehouse.Domain.Delegates.DTOs;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Users.DTOs;
using RaccoonWarehouse.Helpers.Localization;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

using RaccoonWarehouse.Helpers;
namespace RaccoonWarehouse.Delegates
{
    /// <summary>One window for create and edit. Initialize(null) = new delegate.</summary>
    public partial class DelegateEditWindow : Window
    {
        /// <summary>One region/zone in the multi-select list.</summary>
        public sealed class RegionCheckItem
        {
            public int Id { get; set; }
            public string Name { get; set; } = string.Empty;
            public bool IsChecked { get; set; }
        }

        private List<RegionCheckItem> _regionItems = new();

        private sealed record LookupItem(int Id, string Name)
        {
            public override string ToString() => Name;
        }

        private readonly IDelegateService _delegateService;
        private readonly IDelegateSetupService _setupService;
        private readonly IDelegateFeatureService _featureService;
        private readonly IEmployeeService _employeeService;
        private readonly IWarehouseService _warehouseService;
        private readonly IUserService _userService;

        private int? _delegateId;
        private DateTime _createdDate = DateTime.Now;
        private List<DelegateProfileDto> _profiles = new();
        private DelegateSystemSettings _settings = new();

        public DelegateEditWindow(IDelegateService delegateService, IDelegateSetupService setupService,
            IDelegateFeatureService featureService, IEmployeeService employeeService,
            IWarehouseService warehouseService, IUserService userService)
        {
            _delegateService = delegateService;
            _setupService = setupService;
            _featureService = featureService;
            _employeeService = employeeService;
            _warehouseService = warehouseService;
            _userService = userService;

            InitializeComponent();
            UiText.ApplyWindow(this);
        }

        public async void Initialize(int? delegateId)
        {
            _delegateId = delegateId;
            HeaderText.Text = delegateId is null ? UiText.T("مندوب جديد", "New delegate") : UiText.T("تعديل مندوب", "Edit delegate");
            Title = HeaderText.Text;

            try
            {
                await LoadLookupsAsync();
                if (delegateId is int id)
                {
                    await LoadDelegateAsync(id);
                }
                else
                {
                    StatusComboBox.SelectedValue = (int)DelegateStatus.Active;
                    InternalRadio.IsChecked = true;
                }

                UpdateKindVisibility();
                UpdateCapabilityWarnings();
            }
            catch (Exception ex)
            {
                MessageBox.Show(UiText.T("تعذر تحميل بيانات المندوب: ", "Failed to load the delegate: ") + ex.Message);
                Close();
            }
        }

        private async Task LoadLookupsAsync()
        {
            _settings = await BusyGuard.RunAsync(this, () => _featureService.GetSettingsAsync());

            StatusComboBox.ItemsSource = new List<LookupItem>
            {
                new((int)DelegateStatus.Active, "نشط"),
                new((int)DelegateStatus.Inactive, "غير نشط"),
                new((int)DelegateStatus.Suspended, "موقوف")
            };

            // Zones first, each followed by its regions (the service returns them in that order).
            var regions = await BusyGuard.RunAsync(this, () => _setupService.GetRegionsAsync(includeInactive: true));
            _regionItems = regions.Select(r => new RegionCheckItem
            {
                Id = r.Id,
                Name = (r.ChildCount > 0 ? "زون " + r.Name : r.ParentName != null ? $"{r.Name} ({r.ParentName})" : r.Name)
                       + (r.IsActive ? "" : " (معطّلة)")
            }).ToList();
            RegionsList.ItemsSource = _regionItems;
            NoRegionsText.Visibility = _regionItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            _profiles = await BusyGuard.RunAsync(this, () => _setupService.GetProfilesAsync());
            SetItems(ProfileComboBox, _profiles.Select(p => new LookupItem(p.Id, p.Name)), "اختر قالباً");

            var employees = await BusyGuard.RunAsync(this, () => _employeeService.SearchAsync(null, EmployeeStatus.Active));
            SetItems(EmployeeComboBox, employees.OrderBy(e => e.FullName)
                .Select(e => new LookupItem(e.Id, string.IsNullOrWhiteSpace(e.JobTitle) ? e.FullName : $"{e.FullName} - {e.JobTitle}")), "بدون موظف");

            var users = (await BusyGuard.RunAsync(this, () => _userService.GetAllAsync())).Data ?? new();
            SetItems(UserComboBox, users.OrderBy(u => u.Name).Select(u => new LookupItem(u.Id, u.Name)), "بدون مستخدم");
            SetItems(ExternalPartyComboBox, users
                .Where(u => u.Role is UserRole.Customer or UserRole.Supplier)
                .OrderBy(u => u.Name)
                .Select(u => new LookupItem(u.Id, $"{u.Name} ({(u.Role == UserRole.Supplier ? "مورد" : "عميل")})")), "بدون حساب");

            var warehouses = (await BusyGuard.RunAsync(this, () => _warehouseService.GetAllAsync())).Data ?? new();
            SetItems(VanWarehouseComboBox, warehouses.OrderBy(w => w.Name).Select(w => new LookupItem(w.Id, w.Name)), "بدون سيارة");
            var plans = await BusyGuard.RunAsync(this, () => _setupService.GetCommissionPlanLookupAsync());
            SetItems(CommissionPlanComboBox, plans.Select(p => new LookupItem(p.Id, p.FullName)), "بدون عمولة");

            var discount = _settings.DefaultMaxDiscountPercent.ToString("0.##", CultureInfo.InvariantCulture);
            var custody = _settings.DefaultCashCustodyLimit == 0 ? "بدون حد" : _settings.DefaultCashCustodyLimit.ToString("0.##", CultureInfo.InvariantCulture);
            DefaultsHintText.Text = $"اترك الخصم أو العهدة فارغاً لاستخدام إعداد النظام: خصم {discount}% ، عهدة {custody}.";
        }

        private async Task LoadDelegateAsync(int id)
        {
            var result = await BusyGuard.RunAsync(this, () => _delegateService.GetByIdAsync(id));
            if (!result.Success || result.Data == null)
                throw new InvalidOperationException(result.Message ?? "Delegate not found.");

            var d = result.Data;
            _createdDate = d.CreatedDate;

            CodeTextBox.Text = d.Code;
            FullNameTextBox.Text = d.FullName;
            PhoneTextBox.Text = d.PhoneNumber;
            AltPhoneTextBox.Text = d.AlternatePhoneNumber;
            StatusComboBox.SelectedValue = (int)d.Status;
            HireDatePicker.SelectedDate = d.HireDate;
            NotesTextBox.Text = d.Notes;

            InternalRadio.IsChecked = !d.IsExternal;
            ExternalRadio.IsChecked = d.IsExternal;

            // Keep links that are not in the active lists (inactive employee etc.) so saving does not drop them.
            Select(EmployeeComboBox, d.EmployeeId, d.EmployeeName);
            Select(ExternalPartyComboBox, d.ExternalPartyId, d.ExternalPartyName);
            Select(UserComboBox, d.UserId, d.UserName);
            // Rows saved before several regions existed only have the single RegionId.
            var regionIds = d.RegionIds.Count > 0 ? d.RegionIds : d.RegionId is int one ? new List<int> { one } : new List<int>();
            foreach (var item in _regionItems)
                item.IsChecked = regionIds.Contains(item.Id);
            RegionsList.Items.Refresh();
            Select(ProfileComboBox, d.ProfileId, null);
            Select(VanWarehouseComboBox, d.VanWarehouseId, d.VanWarehouseName);
            Select(CommissionPlanComboBox, d.CommissionPlanId, d.CommissionPlanName);

            CanPreSellCheck.IsChecked = d.CanPreSell;
            CanVanSellCheck.IsChecked = d.CanVanSell;
            CanDeliverCheck.IsChecked = d.CanDeliver;
            CanCollectCheck.IsChecked = d.CanCollect;
            CanReturnCheck.IsChecked = d.CanReturn;
            CanAddCustomersCheck.IsChecked = d.CanAddCustomers;

            VehiclePlateTextBox.Text = d.VehiclePlate;
            MaxDiscountTextBox.Text = d.MaxDiscountPercent?.ToString("0.##", CultureInfo.InvariantCulture);
            CustodyLimitTextBox.Text = d.CashCustodyLimit?.ToString("0.##", CultureInfo.InvariantCulture);
        }

        private void ApplyProfile_Click(object sender, RoutedEventArgs e)
        {
            var profile = _profiles.FirstOrDefault(p => p.Id == SelectedId(ProfileComboBox));
            if (profile == null)
            {
                MessageBox.Show(UiText.T("اختر قالباً أولاً.", "Choose a template first."));
                return;
            }

            CanPreSellCheck.IsChecked = profile.CanPreSell;
            CanVanSellCheck.IsChecked = profile.CanVanSell;
            CanDeliverCheck.IsChecked = profile.CanDeliver;
            CanCollectCheck.IsChecked = profile.CanCollect;
            CanReturnCheck.IsChecked = profile.CanReturn;
            CanAddCustomersCheck.IsChecked = profile.CanAddCustomers;
            MaxDiscountTextBox.Text = profile.MaxDiscountPercent?.ToString("0.##", CultureInfo.InvariantCulture);
            CustodyLimitTextBox.Text = profile.CashCustodyLimit?.ToString("0.##", CultureInfo.InvariantCulture);
        }

        private void Kind_Checked(object sender, RoutedEventArgs e) => UpdateKindVisibility();

        private void Capability_Changed(object sender, RoutedEventArgs e) => UpdateCapabilityWarnings();

        private void VanWarehouse_Changed(object sender, SelectionChangedEventArgs e) => UpdateCapabilityWarnings();

        private void UpdateKindVisibility()
        {
            if (EmployeePanel == null || ExternalPartyPanel == null || ExternalRadio == null) return;
            var external = ExternalRadio.IsChecked == true;
            EmployeePanel.Visibility = external ? Visibility.Collapsed : Visibility.Visible;
            ExternalPartyPanel.Visibility = external ? Visibility.Visible : Visibility.Collapsed;
        }

        private void UpdateCapabilityWarnings()
        {
            if (CapabilityWarningText == null || CanPreSellCheck == null || CanVanSellCheck == null || VanWarehouseComboBox == null) return;

            var warnings = new List<string>();
            if (CanPreSellCheck.IsChecked == true && !_settings.AllowPreSale)
                warnings.Add("الطلبيات المسبقة موقوفة حالياً من إعدادات النظام؛ تُحفظ الصلاحية ولا تعمل حتى تفعيلها.");
            if (CanVanSellCheck.IsChecked == true && !_settings.AllowVanSale)
                warnings.Add("البيع من السيارة موقوف حالياً من إعدادات النظام؛ تُحفظ الصلاحية ولا تعمل حتى تفعيله.");
            if (CanVanSellCheck.IsChecked == true && SelectedId(VanWarehouseComboBox) is null)
                warnings.Add("البيع من السيارة يحتاج اختيار مستودع السيارة.");

            CapabilityWarningText.Text = string.Join(Environment.NewLine, warnings);
            CapabilityWarningText.Visibility = warnings.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            if (!TryParseOptional(MaxDiscountTextBox.Text, out var maxDiscount) ||
                !TryParseOptional(CustodyLimitTextBox.Text, out var custodyLimit))
            {
                MessageBox.Show(UiText.T("أدخل رقماً صحيحاً في حقلي الخصم والعهدة أو اتركهما فارغين.", "Enter valid numbers for discount and custody, or leave them empty."));
                return;
            }

            var dto = new DelegateUpdateDto
            {
                Id = _delegateId ?? 0,
                Code = CodeTextBox.Text.Trim(),
                FullName = FullNameTextBox.Text.Trim(),
                PhoneNumber = PhoneTextBox.Text.Trim(),
                AlternatePhoneNumber = AltPhoneTextBox.Text.Trim(),
                Status = StatusComboBox.SelectedValue is int s ? (DelegateStatus)s : DelegateStatus.Active,
                HireDate = HireDatePicker.SelectedDate,
                Notes = NotesTextBox.Text.Trim(),
                IsExternal = ExternalRadio.IsChecked == true,
                EmployeeId = SelectedId(EmployeeComboBox),
                ExternalPartyId = SelectedId(ExternalPartyComboBox),
                UserId = SelectedId(UserComboBox),
                RegionIds = _regionItems.Where(x => x.IsChecked).Select(x => x.Id).ToList(),
                ProfileId = SelectedId(ProfileComboBox),
                CanPreSell = CanPreSellCheck.IsChecked == true,
                CanVanSell = CanVanSellCheck.IsChecked == true,
                CanDeliver = CanDeliverCheck.IsChecked == true,
                CanCollect = CanCollectCheck.IsChecked == true,
                CanReturn = CanReturnCheck.IsChecked == true,
                CanAddCustomers = CanAddCustomersCheck.IsChecked == true,
                VanWarehouseId = SelectedId(VanWarehouseComboBox),
                VehiclePlate = VehiclePlateTextBox.Text,
                MaxDiscountPercent = maxDiscount,
                CashCustodyLimit = custodyLimit,
                CommissionPlanId = SelectedId(CommissionPlanComboBox),
                CreatedDate = _createdDate,
                UpdatedDate = DateTime.Now
            };

            SaveButton.IsEnabled = false;
            try
            {
                string? error;
                if (_delegateId is null)
                {
                    var created = await BusyGuard.RunAsync(this, () => _delegateService.CreateAsync(dto));
                    error = created.Success ? null : created.Message ?? string.Empty;
                }
                else
                {
                    var updated = await BusyGuard.RunAsync(this, () => _delegateService.UpdateAsync(dto));
                    error = updated.Success ? null : updated.Message ?? string.Empty;
                }

                if (error != null)
                {
                    MessageBox.Show(string.IsNullOrWhiteSpace(error) ? UiText.T("تعذر حفظ المندوب.", "Failed to save the delegate.") : error);
                    return;
                }

                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(UiText.T("تعذر حفظ المندوب: ", "Failed to save the delegate: ") + ex.Message);
            }
            finally
            {
                SaveButton.IsEnabled = true;
            }
        }

        private const string DefaultLoginPassword = "1234";

        // Creates a phone-only login (role Delegate) with the default password and selects it for this delegate.
        // The rep signs in to the dashboard with the user number and changes the password there.
        private async void CreateLoginUser_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedId(UserComboBox) is not null)
            {
                MessageBox.Show(UiText.T("المندوب مرتبط بمستخدم دخول. اختر «بدون مستخدم» أولاً لإنشاء حساب جديد.", "This delegate already has a login user. Choose no user first to create a new one."));
                return;
            }

            var name = FullNameTextBox.Text.Trim();
            if (name.Length == 0)
            {
                MessageBox.Show(UiText.T("أدخل اسم المندوب أولاً.", "Enter the delegate name first."));
                FullNameTextBox.Focus();
                return;
            }

            var button = (Button)sender;
            button.IsEnabled = false;
            try
            {
                var phone = PhoneTextBox.Text.Trim();
                var created = await BusyGuard.RunAsync(this, () => _userService.CreateAsync(new UserWriteDto
                {
                    Name = name,
                    PhoneNumber = phone.Length == 0 ? null : phone,
                    Role = UserRole.Delegate,
                    Password = DefaultLoginPassword,
                    UpdatedDate = DateTime.Now
                }));
                if (!created.Success || created.Data == null)
                {
                    MessageBox.Show(string.IsNullOrWhiteSpace(created.Message) ? UiText.T("تعذر إنشاء حساب الدخول.", "Failed to create the login user.") : created.Message);
                    return;
                }

                if (UserComboBox.ItemsSource is List<LookupItem> list)
                {
                    list.Add(new LookupItem(created.Data.Id, created.Data.Name));
                    UserComboBox.Items.Refresh();
                }
                UserComboBox.SelectedValue = created.Data.Id;

                MessageBox.Show(UiText.T(
                    $"تم إنشاء حساب الدخول.\nرقم الدخول: {created.Data.UserNumber}\nكلمة المرور: {DefaultLoginPassword}\n\nيغيّر المندوب كلمة المرور من «حسابي» في بوابة التلفون. اضغط «حفظ» لإتمام ربط الحساب بالمندوب.",
                    $"Login user created.\nLogin number: {created.Data.UserNumber}\nPassword: {DefaultLoginPassword}\n\nThe rep changes the password from My account in the phone portal. Press Save to link the account to the delegate."));
            }
            catch (Exception ex)
            {
                MessageBox.Show(UiText.T("تعذر إنشاء حساب الدخول: ", "Failed to create the login user: ") + (ex.InnerException?.Message ?? ex.Message));
            }
            finally
            {
                button.IsEnabled = true;
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        // ---------- helpers ----------
        private static void SetItems(ComboBox combo, IEnumerable<LookupItem> items, string noneText)
        {
            var list = new List<LookupItem> { new(0, noneText) };
            list.AddRange(items);
            combo.ItemsSource = list;
            combo.SelectedIndex = 0;
        }

        private static void Select(ComboBox combo, int? id, string? name)
        {
            if (id is not int value || value <= 0)
            {
                combo.SelectedIndex = 0;
                return;
            }

            if (combo.ItemsSource is List<LookupItem> list && list.All(x => x.Id != value))
            {
                if (name == null)
                {
                    combo.SelectedIndex = 0;   // e.g. deleted template: just show "none"
                    return;
                }

                list.Add(new LookupItem(value, name + " (غير نشط)"));
                combo.Items.Refresh();
            }

            combo.SelectedValue = value;
        }

        private static int? SelectedId(ComboBox combo) =>
            combo.SelectedValue is int id && id > 0 ? id : null;

        private static bool TryParseOptional(string? text, out decimal? value)
        {
            value = null;
            if (string.IsNullOrWhiteSpace(text)) return true;
            if (decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ||
                decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out v))
            {
                value = v;
                return true;
            }

            return false;
        }
    }
}
