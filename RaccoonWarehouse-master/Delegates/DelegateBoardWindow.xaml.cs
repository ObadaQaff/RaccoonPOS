using RaccoonWarehouse.Application.Service.Delegates;
using RaccoonWarehouse.Helpers.Localization;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

using RaccoonWarehouse.Helpers;
namespace RaccoonWarehouse.Delegates
{
    public partial class DelegateBoardWindow : Window
    {
        private static readonly Brush OverLimitBrush = new SolidColorBrush(Color.FromRgb(0xFD, 0xE2, 0xE2));
        private readonly IDelegateOperationsService _operations;

        public DelegateBoardWindow(IDelegateOperationsService operations)
        {
            _operations = operations;
            InitializeComponent();
            UiText.ApplyWindow(this);
            DayPicker.SelectedDate = DateTime.Today;
            Loaded += async (_, _) => await ReloadAsync();
        }

        private async Task ReloadAsync()
        {
            try
            {
                var rows = await BusyGuard.RunAsync(this, () => _operations.GetBoardAsync(DayPicker.SelectedDate ?? DateTime.Today));
                BoardGrid.ItemsSource = rows;
                SummaryText.Text = $"المندوبون: {rows.Count}  —  زيارات: {rows.Sum(r => r.Visits)} من {rows.Sum(r => r.PlannedVisits)}  —  "
                    + $"طلبيات: {rows.Sum(r => r.Orders)} بقيمة {rows.Sum(r => r.OrdersTotal):0.000}  —  تحصيل: {rows.Sum(r => r.Collected):0.000}  —  "
                    + $"نقد بالعهدة: {rows.Sum(r => r.CustodyCash):0.000}";
            }
            catch (Exception ex)
            {
                MessageBox.Show(UiText.T("تعذر تحميل اللوحة: ", "Failed to load the board: ") + ex.Message);
            }
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e) => await ReloadAsync();

        private void BoardGrid_LoadingRow(object? sender, DataGridRowEventArgs e)
        {
            // Rows are recycled, so always set or clear.
            if (e.Row.Item is DelegateBoardRow { OverLimit: true }) e.Row.Background = OverLimitBrush;
            else e.Row.ClearValue(BackgroundProperty);
        }
    }
}
