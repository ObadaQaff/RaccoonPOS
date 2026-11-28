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
using System.Windows.Input;

namespace RaccoonWarehouse.POS
{
    public partial class ShiftSearchWindow : Window
    {
        private readonly ICashierSessionService _sessionService;
        private readonly IUserService _userService;
        private List<CashierSessionReadDto> _allSessions = new();
        private DailySalesReport? _existingDetailsWindow;
        private bool _isBusy;

        public ShiftSearchWindow(ICashierSessionService sessionService, IUserService userService)
        {
            InitializeComponent();
            UiText.ApplyWindow(this);
            UiText.ApplyTranslations(this);
            _sessionService = sessionService;
            _userService = userService;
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
                StatusFilter.ItemsSource = Enum.GetValues<SessionStatus>();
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
                var result = await _sessionService.GetAllAsync();
                _allSessions = result.Success && result.Data != null
                    ? result.Data.OrderByDescending(x => x.OpenedAt).ToList()
                    : new List<CashierSessionReadDto>();

                var from = DateFrom.SelectedDate?.Date;
                var to = DateTo.SelectedDate?.Date.AddDays(1).AddTicks(-1);
                var selectedCashierId = CashierFilter.SelectedValue is int cashierId ? cashierId : (int?)null;
                var selectedStatus = StatusFilter.SelectedItem is SessionStatus status ? status : (SessionStatus?)null;

                var filtered = _allSessions.Where(session =>
                    (!from.HasValue || session.OpenedAt >= from.Value) &&
                    (!to.HasValue || session.OpenedAt <= to.Value) &&
                    (!selectedCashierId.HasValue || session.CashierId == selectedCashierId.Value) &&
                    (!selectedStatus.HasValue || session.Status == selectedStatus.Value));

                ResultsGrid.ItemsSource = filtered.ToList();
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
            StatusFilter.SelectedItem = null;
            await SearchAsync();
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
}
