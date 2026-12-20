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
            ApplyTexts();
        }

        private void ApplyTexts()
        {
            SubText.Text = UiText.T("سجّل الدخول للمتابعة", "Sign in to continue");
            UserLabel.Text = UiText.T("اسم المستخدم", "Username");
            PassLabel.Text = UiText.T("كلمة المرور", "Password");
            LoginText.Text = UiText.T("دخول", "Login");
            CapsText.Text = UiText.T("زر Caps Lock مفعّل", "Caps Lock is on");
            ExitButton.ToolTip = UiText.T("خروج", "Exit");

            var version = typeof(LoginWindow).Assembly.GetName().Version;
            VersionText.Text = version == null ? string.Empty : $"v{version.ToString(3)}";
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
                ShowError(UiText.T("أدخل اسم المستخدم وكلمة المرور.", "Please enter username and password."));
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
                    ShowError(UiText.T("لم يتم إرجاع بيانات المستخدم.", "Authenticated user was not returned."));
                    return;
                }

                // The Delegate role is a phone-only login (dashboard rep portal).
                if (user.Role == RaccoonWarehouse.Domain.Enums.UserRole.Delegate)
                {
                    ShowError(UiText.T("حساب المندوب للتلفون فقط ولا يدخل برنامج POS.", "Sales rep accounts are for the phone portal only."));
                    return;
                }

                _userSession.SetCurrentUser(user);
                await _permissionService.LoadForUserAsync(user.Id);
                await _auditLogService.WriteAsync(new RaccoonWarehouse.Core.Audit.AuditEvent("Login"));

                // A session left open longer than the limit becomes Forgotten (a Manager/HR/Admin closes it later),
                // so today's sales start in a new session instead of mixing with the old day.
                var forgotten = await _cashierSessionService.MarkForgottenIfStaleAsync(user.Id);
                if (forgotten != null)
                {
                    MessageBox.Show(
                        UiText.T(
                            $"جلستك المفتوحة من {forgotten.OpenedAt.ToString("dd/MM/yyyy hh:mm tt", System.Globalization.CultureInfo.InvariantCulture)} تجاوزت {CashierSessionService.ForgottenAfterHours} ساعة، فانتقلت إلى الجلسات المنسية.\nسيغلقها المدير أو الموارد البشرية. ابدأ جلسة جديدة الآن.",
                            $"Your session opened on {forgotten.OpenedAt.ToString("dd/MM/yyyy hh:mm tt", System.Globalization.CultureInfo.InvariantCulture)} was open for more than {CashierSessionService.ForgottenAfterHours} hours and moved to forgotten sessions.\nA Manager or HR will close it. Start a new session now."),
                        UiText.T("جلسة منسية", "Forgotten session"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }

                var openSession = await _cashierSessionService.GetOpenSessionByCashierAsync(user.Id);
                var closingSession = openSession == null
                    ? await _cashierSessionService.GetClosingSessionByCashierAsync(user.Id)
                    : null;
                CashierSessionReadDto session;

                if (openSession == null && closingSession == null)
                {
                    var startWin = global::RaccoonWarehouse.Navigation.ScopedWindowFactory.Create<StartCashierSessionWindow>();
                    var ok = startWin.ShowDialog();

                    if (ok != true)
                    {
                        _userSession.EndSession();
                        _permissionService.Clear();
                        ShowError(UiText.T("تم إلغاء بدء جلسة الصيدلاني.", "Pharmacist session start was canceled."));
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
                    // Own scope = own DbContext, so attendance never collides with another
                    // operation running on the shared login/dashboard context.
                    await using var attendanceScope = _serviceProvider.CreateAsyncScope();
                    var attendanceResult = await attendanceScope.ServiceProvider
                        .GetRequiredService<IHrService>()
                        .RecordLoginAttendanceAsync(user.Id);
                    if (!attendanceResult.Success)
                        MessageBox.Show(UiText.T("لم يتم تسجيل الحضور: الحساب غير مرتبط بموظف نشط.", "Attendance was not recorded because this account is not linked to an active employee."), UiText.T("تنبيه الحضور", "Attendance warning"), MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                catch (Exception attendanceException)
                {
                    System.Diagnostics.Debug.WriteLine($"Automatic login attendance failed: {attendanceException.Message}");
                    MessageBox.Show(
                        UiText.T("تعذر تسجيل الحضور: ", "Attendance could not be recorded: ") + attendanceException.Message,
                        UiText.T("تنبيه الحضور", "Attendance warning"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }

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
            LoginText.Text = isLoading
                ? UiText.T("جارٍ تسجيل الدخول...", "Signing in...")
                : UiText.T("دخول", "Login");
            LoginButton.IsEnabled = !isLoading;
            BrandLogo.SetBusy(isLoading); // the logo spins while the sign-in is being checked
        }

        private void ShowError(string message)
        {
            ErrorText.Text = message;
            ErrorText.Visibility = Visibility.Visible;
            CapsText.Visibility = Visibility.Collapsed;
        }

        // Caps Lock warning under the password field; an error message takes its place when shown.
        private void Password_KeyStateChanged(object sender, RoutedEventArgs e)
        {
            CapsText.Visibility = ErrorText.Visibility != Visibility.Visible && Keyboard.IsKeyToggled(Key.CapsLock)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void Password_LostFocus(object sender, RoutedEventArgs e)
        {
            CapsText.Visibility = Visibility.Collapsed;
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
                ShowError(UiText.T("المستخدم غير موجود.", "User not found."));
                return;
            }

            UserNameHint.Text = UiText.T($"المستخدم: {user.Name}", $"User: {user.Name}");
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
