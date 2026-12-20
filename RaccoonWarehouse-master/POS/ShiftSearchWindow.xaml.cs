using RaccoonWarehouse.Application.Service.Cashers;
using RaccoonWarehouse.Application.Service.Users;
using RaccoonWarehouse.Domain.Cashiers.DTOs;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Users.DTOs;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Navigation;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace RaccoonWarehouse.POS
{
    public partial class ShiftSearchWindow : Window
    {
        private readonly ICashierSessionService _sessionService;
        private readonly ICashierSessionSettlementService _settlementService;
        private readonly IUserService _userService;
        private readonly IUserSession _userSession;
        private readonly RaccoonWarehouse.Core.Audit.IAuditLogService _auditLogService;
        private DailySalesReport? _existingDetailsWindow;
        private bool _isBusy;

        public ShiftSearchWindow(
            ICashierSessionService sessionService,
            ICashierSessionSettlementService settlementService,
            IUserService userService,
            IUserSession userSession,
            RaccoonWarehouse.Core.Audit.IAuditLogService auditLogService)
        {
            InitializeComponent();
            UiText.ApplyWindow(this);
            UiText.ApplyTranslations(this);
            _sessionService = sessionService;
            _settlementService = settlementService;
            _userService = userService;
            _userSession = userSession;
            _auditLogService = auditLogService;
            // Administrative close of forgotten sessions: Manager, HR or Admin only.
            AdminCloseButton.Visibility = CashierSessionService.CanAdminClose(_userSession.CurrentRole)
                ? Visibility.Visible
                : Visibility.Collapsed;
            // Late cash/visa count of administratively closed sessions: same roles.
            LateCountButton.Visibility = AdminCloseButton.Visibility;
            ContentRendered += ShiftSearchWindow_ContentRendered;
        }

        public void UseExistingDetailsWindow(DailySalesReport detailsWindow)
        {
            _existingDetailsWindow = detailsWindow;
        }

        private async void ShiftSearchWindow_ContentRendered(object? sender, EventArgs e)
        {
            ContentRendered -= ShiftSearchWindow_ContentRendered;
            await LoadFiltersAndSearchAsync();
        }

        private async Task LoadFiltersAndSearchAsync()
        {
            try
            {
                var usersResult = await _userService.GetAllAsync();
                var cashiers = usersResult.Success && usersResult.Data != null
                    ? usersResult.Data
                        .Where(x => x.Role is UserRole.Casher or UserRole.Admin)
                        .OrderBy(x => x.Name)
                        .ToList()
                    : new List<UserReadDto>();

                CashierFilter.ItemsSource = cashiers;
                EmployeeFilter.ItemsSource = await _sessionService.GetSessionEmployeesAsync();
                StatusFilter.ItemsSource = Enum.GetValues<SessionStatus>();
                StatusFilter.ItemTemplate = BuildStatusTemplate();
                await SearchAsync();
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
        }

        private async void Search_Click(object sender, RoutedEventArgs e)
        {
            await SearchAsync();
        }

        private async Task SearchAsync()
        {
            if (_isBusy)
                return;

            if (DateFrom.SelectedDate.HasValue && DateTo.SelectedDate.HasValue &&
                DateFrom.SelectedDate.Value.Date > DateTo.SelectedDate.Value.Date)
            {
                MessageBox.Show(
                    UiText.T("تاريخ البداية يجب أن يكون قبل تاريخ النهاية.", "The start date must be before the end date."),
                    UiText.T("تنبيه", "Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            _isBusy = true;
            try
            {
                // Filtered in the database (no longer loads every session into memory).
                var filter = new CashierSessionSearchFilter(
                    DateFrom.SelectedDate?.Date,
                    DateTo.SelectedDate?.Date.AddDays(1).AddTicks(-1),
                    CashierFilter.SelectedValue is int cashierId ? cashierId : null,
                    StatusFilter.SelectedItem is SessionStatus status ? status : null,
                    ForgottenOnlyCheck.IsChecked == true,
                    EmployeeFilter.SelectedValue is int employeeId ? employeeId : null);

                ResultsGrid.ItemsSource = await _sessionService.SearchSessionsAsync(filter);

                var forgottenCount = await _sessionService.CountForgottenSessionsAsync();
                ForgottenOnlyCheck.Content = UiText.T($"الجلسات المنسية ({forgottenCount})", $"Forgotten sessions ({forgottenCount})");
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
            finally
            {
                _isBusy = false;
            }
        }

        private async void Clear_Click(object sender, RoutedEventArgs e)
        {
            DateFrom.SelectedDate = null;
            DateTo.SelectedDate = null;
            CashierFilter.SelectedItem = null;
            EmployeeFilter.SelectedItem = null;
            StatusFilter.SelectedItem = null;
            ForgottenOnlyCheck.IsChecked = false;
            await SearchAsync();
        }

        private async void ForgottenOnly_Changed(object sender, RoutedEventArgs e)
        {
            if (IsLoaded)
                await SearchAsync();
        }

        // Closes a forgotten session without a cash count; the real close time and the reason are required.
        private async void AdminClose_Click(object sender, RoutedEventArgs e)
        {
            if (!CashierSessionService.CanAdminClose(_userSession.CurrentRole))
                return;

            if (ResultsGrid.SelectedItem is not CashierSessionReadDto session || !session.IsForgotten)
            {
                MessageBox.Show(
                    UiText.T("اختر جلسة منسية (باللون البرتقالي) أولاً.", "Select a forgotten (orange) session first."),
                    UiText.T("تنبيه", "Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            if (await SessionAdminDialogs.RunAdminCloseAsync(
                    this, _sessionService, _auditLogService, _userSession, session.Id, session.CashierName ?? string.Empty, session.OpenedAt))
                await SearchAsync();
        }

        // Late cash/visa count for a session closed administratively; final once saved.
        private async void LateCount_Click(object sender, RoutedEventArgs e)
        {
            if (!CashierSessionService.CanAdminClose(_userSession.CurrentRole))
                return;

            if (ResultsGrid.SelectedItem is not CashierSessionReadDto session || !session.NeedsLateCount)
            {
                MessageBox.Show(
                    UiText.T("اختر جلسة مغلقة إدارياً بدون جرد أولاً.", "Select a session that was closed administratively without a count first."),
                    UiText.T("تنبيه", "Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            if (await SessionAdminDialogs.RunLateCountAsync(
                    this, _settlementService, _auditLogService, _userSession, session.Id, session.CashierName ?? string.Empty))
                await SearchAsync();
        }

        private static DataTemplate BuildStatusTemplate()
        {
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetBinding(TextBlock.TextProperty, new Binding { Converter = new SessionStatusTextConverter() });
            return new DataTemplate { VisualTree = text };
        }

        private void ResultsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            OpenSelectedShift();
        }

        private void OpenSelectedShift()
        {
            if (ResultsGrid.SelectedItem is not CashierSessionReadDto session)
            {
                MessageBox.Show(
                    UiText.T("يرجى اختيار وردية أولاً.", "Please select a shift first."),
                    UiText.T("تنبيه", "Notice"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            if (_existingDetailsWindow is { IsLoaded: true })
            {
                _existingDetailsWindow.InitializeForCashier(session.CashierId, session.Id);
                _existingDetailsWindow.Activate();
                _existingDetailsWindow.Focus();
            }
            else
            {
                WindowManager.Show<DailySalesReport>(WindowSizeType.LargeRectangle,
                    window => window.InitializeForCashier(session.CashierId, session.Id));
            }

            Close();
        }

        private void ShowError(Exception ex)
        {
            MessageBox.Show(
                $"{UiText.T("تعذر تحميل الورديات", "Failed to load shifts")}: {ex.Message}",
                UiText.T("خطأ", "Error"),
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    /// <summary>Arabic/English text for a session status.</summary>
    public sealed class SessionStatusTextConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
            => value switch
            {
                SessionStatus.Open => UiText.T("مفتوحة", "Open"),
                SessionStatus.Closed => UiText.T("مغلقة", "Closed"),
                SessionStatus.Suspended => UiText.T("معلقة", "Suspended"),
                SessionStatus.Closing => UiText.T("قيد الإغلاق", "Closing"),
                SessionStatus.Forgotten => UiText.T("منسية", "Forgotten"),
                _ => value?.ToString() ?? string.Empty
            };

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
            => Binding.DoNothing;
    }
}
