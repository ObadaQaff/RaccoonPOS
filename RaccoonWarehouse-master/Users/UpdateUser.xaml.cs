using AutoMapper;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Common.Loading;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Users.DTOs;
using RaccoonWarehouse.Helpers.Localization;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;

using RaccoonWarehouse.Application.Service.Delegates;
namespace RaccoonWarehouse
{
    public partial class UpdateUser : Window
    {
        private UserWriteDto _user;
        private readonly IUserService _userService;
        private readonly IUserSession _userSession;
        private readonly ILoadingService _loadingService;

        public int UserId { get; private set; }
        private readonly IDelegateSetupService _delegateSetup;
        private readonly IPermissionService _permissions;
        private UserRole _originalRole;

        public UpdateUser(
            IUserService userService,
            IMapper mapper,
            IUserSession userSession,
            ILoadingService loadingService,
            IDelegateSetupService delegateSetup,
            IPermissionService permissions)
        {
            _delegateSetup = delegateSetup;
            _permissions = permissions;
            _userService = userService;
            _userSession = userSession;
            _loadingService = loadingService;


            InitializeComponent();
            UiText.ApplyWindow(this);
            _user = new UserWriteDto();
            CreditStatus.ItemsSource = Enum.GetValues(typeof(RaccoonWarehouse.Domain.Enums.CreditStatus));
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            await Task.CompletedTask;
        }

        public async Task Initialize(int userId)
        {
            UserId = userId;
            UserIdText.Text = $"#{userId}";
            await LoadUserAsync(userId);
        }

        private async Task LoadUserAsync(int userId)
        {
            _loadingService.Show();
            try
            {
                var result = await _userService.GetWriteDtoByIdAsync(userId);
                if (!result.Success || result.Data == null)
                {
                    MessageBox.Show(UiText.T("The user was not found.", "The user was not found."));
                    Close();
                    return;
                }

                _user = result.Data;
                _originalRole = _user.Role;
                UserNumberInput.Text = _user.UserNumber.ToString(CultureInfo.InvariantCulture);
                FullName.Text = _user.Name;
                PhoneNumber.Text = _user.PhoneNumber;
                Password.Password = _user.Password;
                ConfirmPassword.Password = _user.Password;
                BankName.Text = _user.BankName;
                BankAccountNumber.Text = _user.BankAccountNumber;
                BankIban.Text = _user.BankIban;
                BankSwiftCode.Text = _user.BankSwiftCode;
                CreditLimit.Text = _user.CreditLimit.ToString("0.00");
                CreditDays.Text = _user.CreditDays.ToString();
                CurrentBalance.Text = _user.CurrentBalance.ToString("0.00");
                CreditStatus.SelectedItem = _user.CreditStatus;
                // An account that already has a hidden type keeps it in the list.
                Role.ItemsSource = Enum.GetValues<UserRole>()
                    .Where(role => RaccoonWarehouse.Domain.Settings.BusinessProfile.IsRoleOffered(role) || role == _user.Role)
                    .ToArray();
                Role.SelectedItem = _user.Role;
                await SalesRegionOption.FillAsync(_delegateSetup, SalesRegionCombo, SalesRegionPanel, _user.SalesRegionId);
            }
            finally
            {
                _loadingService.Hide();
            }
        }

        private async void Update_User(object sender, RoutedEventArgs e)
        {
            if (!int.TryParse(UserNumberInput.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var userNumber) || userNumber <= 0)
            {
                MessageBox.Show(UiText.Translate("أدخل رقم مستخدم صحيحًا أكبر من صفر."));
                UserNumberInput.Focus();
                return;
            }

            _loadingService.Show();
            try
            {if (string.IsNullOrWhiteSpace(FullName.Text) || string.IsNullOrWhiteSpace(Password.Password))
                {
                    MessageBox.Show(UiText.T("Please fill in at least the name and password.", "Please fill in at least the name and password."));
                    return;
                }

                if (Password.Password != ConfirmPassword.Password)
                {
                    MessageBox.Show(UiText.T("Password confirmation does not match.", "Password confirmation does not match."));
                    ConfirmPassword.Focus();
                    return;
                }

                if (Role.SelectedItem is not UserRole selectedRole)
                {
                    MessageBox.Show(UiText.T("Please choose an account type.", "Please choose an account type."));
                    return;
                }

                if (!UserPartyPermissions.Can(_permissions, _originalRole, PermissionOperation.Edit)
                    || (selectedRole != _originalRole && !UserPartyPermissions.Can(_permissions, selectedRole, PermissionOperation.Edit)))
                {
                    UserPartyPermissions.ShowDenied();
                    return;
                }

                _user.UserNumber = userNumber;
                _user.Name = FullName.Text.Trim();
                _user.PhoneNumber = string.IsNullOrWhiteSpace(PhoneNumber.Text) ? null : PhoneNumber.Text.Trim();
                _user.Password = Password.Password;
                _user.Role = selectedRole;
                _user.BankName = string.IsNullOrWhiteSpace(BankName.Text) ? null : BankName.Text.Trim();
                _user.BankAccountNumber = string.IsNullOrWhiteSpace(BankAccountNumber.Text) ? null : BankAccountNumber.Text.Trim();
                _user.BankIban = string.IsNullOrWhiteSpace(BankIban.Text) ? null : BankIban.Text.Trim();
                _user.BankSwiftCode = string.IsNullOrWhiteSpace(BankSwiftCode.Text) ? null : BankSwiftCode.Text.Trim();
                _user.CreditLimit = decimal.TryParse(CreditLimit.Text, NumberStyles.Any, CultureInfo.CurrentCulture, out var creditLimit)
                    ? creditLimit
                    : 0m;
                _user.CreditDays = int.TryParse(CreditDays.Text, out var creditDays) ? creditDays : 0;
                // Panel hidden (no regions, or the list failed to load) = keep the stored region as it is.
                if (SalesRegionPanel.Visibility == Visibility.Visible)
                    _user.SalesRegionId = SalesRegionOption.SelectedFor(SalesRegionCombo, selectedRole);
                if (CreditStatus.SelectedItem is RaccoonWarehouse.Domain.Enums.CreditStatus selectedCreditStatus)
                {
                    _user.CreditStatus = selectedCreditStatus;
                }

                var result = await _userService.UpdateAsync(_user);
                if (!result.Success)
                {
                    _loadingService.Hide();
                    MessageBox.Show(result.Message == UserService.UserNumberUnavailableMessage
                        ? UiText.Translate("رقم المستخدم مستخدم لحساب آخر.")
                        : result.Message);
                    return;
                }

                _loadingService.Hide();
                MessageBox.Show(UiText.T("The user was updated successfully.", "The user was updated successfully."));
                Close();
            }
            catch (System.Exception ex)
            {
                _loadingService.Hide();
                MessageBox.Show(ex.Message);
            }
            finally
            {
                _loadingService.Hide();
            }
        }

        private void BackBtn_Click(object sender, RoutedEventArgs e)
        {
            _loadingService.Show();
            _loadingService.Hide();
            Close();
        }
    }
}
