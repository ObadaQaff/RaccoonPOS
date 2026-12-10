using Microsoft.Extensions.DependencyInjection;
using RaccoonWarehouse.Application.Service.AuthService;
using RaccoonWarehouse.Application.Service.Audit;
using RaccoonWarehouse.Application.Service.Cashers;
using RaccoonWarehouse.Application.Service.FinancialTransactions;
using RaccoonWarehouse.Application.Service.HR;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Domain.Cashiers.DTOs;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;

namespace RaccoonWarehouse.Auth
{
    public partial class LoginWindow : Window
    {
        private readonly IServiceProvider _serviceProvider;
        private readonly ICashierSessionService _cashierSessionService;
        private readonly IUserSession _userSession;
        private readonly IAuthService _authService;
        private readonly RaccoonWarehouse.Core.Audit.IAuditLogService _auditLogService;
        private readonly IPermissionService _permissionService;
        private readonly IHrService _hrService;
        private bool _loginInProgress;

        public LoginWindow(
            IServiceProvider serviceProvider,
            ICashierSessionService cashierSessionService,
            IUserSession userSession,
            IAuthService authService,
            IFinancialTransactionService financialTransactionService,
            RaccoonWarehouse.Core.Audit.IAuditLogService auditLogService,
            IPermissionService permissionService,
            IHrService hrService)
        {
            InitializeComponent();
            _serviceProvider = serviceProvider;
            _cashierSessionService = cashierSessionService;
            _userSession = userSession;
            _authService = authService;
            _auditLogService = auditLogService;
            _permissionService = permissionService;
            _hrService = hrService;
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            UsernameTextBox.Focus();

            var storyboard = new Storyboard();

            var opacityAnim = new DoubleAnimation
            {
                From = 0,
                To = 1,
                Duration = TimeSpan.FromMilliseconds(300)
            };

            Storyboard.SetTarget(opacityAnim, Card);
            Storyboard.SetTargetProperty(opacityAnim, new PropertyPath(Border.OpacityProperty));
            storyboard.Children.Add(opacityAnim);

            var scaleXAnim = new DoubleAnimation
            {
                From = 0.95,
                To = 1,
                Duration = TimeSpan.FromMilliseconds(300)
            };

            Storyboard.SetTarget(scaleXAnim, Card);
            Storyboard.SetTargetProperty(
                scaleXAnim,
                new PropertyPath("RenderTransform.(ScaleTransform.ScaleX)")
            );
            storyboard.Children.Add(scaleXAnim);

            var scaleYAnim = new DoubleAnimation
            {
                From = 0.95,
                To = 1,
                Duration = TimeSpan.FromMilliseconds(300)
            };

            Storyboard.SetTarget(scaleYAnim, Card);
            Storyboard.SetTargetProperty(
                scaleYAnim,
                new PropertyPath("RenderTransform.(ScaleTransform.ScaleY)")
            );
            storyboard.Children.Add(scaleYAnim);

            storyboard.Begin();
        }

        private async void Login_Click(object sender, RoutedEventArgs e)
        {
            if (_loginInProgress)
                return;

            ErrorText.Visibility = Visibility.Collapsed;

            var username = UsernameTextBox.Text.Trim();
            var password = PasswordBox.Visibility == Visibility.Visible
                ? PasswordBox.Password
                : PasswordTextBox.Text;

            if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
            {
                ShowError("Please enter username and password");
                return;
            }

            _loginInProgress = true;
            SetLoading(true);

            try
            {
                var auth = await _authService.AuthenticateAsync(username, password);
                if (!auth.Success)
                {
                    ShowError(auth.Message);
                    return;
                }

                var user = auth.User;
                if (user == null)
                {
                    ShowError("Authenticated user was not returned.");
                    return;
                }

                _userSession.SetCurrentUser(user);
                await _permissionService.LoadForUserAsync(user.Id);
                await _auditLogService.WriteAsync(new RaccoonWarehouse.Core.Audit.AuditEvent("Login"));

                var openSession = await _cashierSessionService.GetOpenSessionByCashierAsync(user.Id);
                var closingSession = openSession == null
                    ? await _cashierSessionService.GetClosingSessionByCashierAsync(user.Id)
                    : null;
                CashierSessionReadDto session;

                if (openSession == null && closingSession == null)
                {
                    var startWin = _serviceProvider.GetRequiredService<StartCashierSessionWindow>();
                    var ok = startWin.ShowDialog();

                    if (ok != true)
                    {
                        _userSession.EndSession();
                        _permissionService.Clear();
                        ShowError("Cashier session start was canceled.");
                        return;
                    }

                    session = _userSession.CurrentCashierSession!;
                }
                else
                {
                    session = openSession ?? closingSession!;
                    session.CashierName = user.Name;
                    _userSession.AttachCashierSession(session);
                }

                try
                {
                    var attendanceResult = await _hrService.RecordLoginAttendanceAsync(user.Id);
                    if (!attendanceResult.Success)
                        MessageBox.Show(UiText.T("لم يتم تسجيل الحضور: الحساب غير مرتبط بموظف نشط.", "Attendance was not recorded because this account is not linked to an active employee."), UiText.T("تنبيه الحضور", "Attendance warning"), MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                catch (Exception attendanceException) { System.Diagnostics.Debug.WriteLine($"Automatic login attendance failed: {attendanceException.Message}"); }

                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                _userSession.EndSession();
                _permissionService.Clear();
                MessageBox.Show(
                    $"An unexpected error occurred.\n{ex.Message}",
                    "Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                _loginInProgress = false;
                SetLoading(false);
            }
        }

        private void SetLoading(bool isLoading)
        {
            LoginProgress.Visibility = isLoading ? Visibility.Visible : Visibility.Collapsed;
            LoginText.Text = isLoading ? "Signing in..." : "LOGIN";
            LoginButton.IsEnabled = !isLoading;
        }

        private void ShowError(string message)
        {
            ErrorText.Text = message;
            ErrorText.Visibility = Visibility.Visible;
        }

        private void EnterToLogin(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (ReferenceEquals(sender, UsernameTextBox))
                _ = IdentifyUserAsync();
            else
                Login_Click(null!, null!);
        }

        private async Task IdentifyUserAsync()
        {
            var identifier = UsernameTextBox.Text.Trim();
            var user = await _authService.FindUserAsync(identifier);
            if (user == null)
            {
                UserNameHint.Visibility = Visibility.Collapsed;
                ShowError("User not found.");
                return;
            }

            UserNameHint.Text = $"User: {user.Name}";
            UserNameHint.Visibility = Visibility.Visible;
            ErrorText.Visibility = Visibility.Collapsed;
            PasswordBox.Focus();
        }

        private void TogglePassword(object sender, RoutedEventArgs e)
        {
            if (PasswordBox.Visibility == Visibility.Visible)
            {
                PasswordTextBox.Text = PasswordBox.Password;
                PasswordBox.Visibility = Visibility.Collapsed;
                PasswordTextBox.Visibility = Visibility.Visible;
            }
            else
            {
                PasswordBox.Password = PasswordTextBox.Text;
                PasswordTextBox.Visibility = Visibility.Collapsed;
                PasswordBox.Visibility = Visibility.Visible;
            }
        }

        private void Exit_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
