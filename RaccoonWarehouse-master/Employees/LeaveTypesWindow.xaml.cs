using RaccoonWarehouse.Application.Service.HR;
using RaccoonWarehouse.Domain.HR;
using RaccoonWarehouse.Helpers.Localization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RaccoonWarehouse.Employees;

public partial class LeaveTypesWindow : Window
{
    private readonly IHrService _hr;
    public LeaveTypesWindow(IHrService hr) { _hr = hr; InitializeComponent(); TitleText.Text = UiText.T("أنواع الإجازات", "Leave types"); SubtitleText.Text = UiText.T("أضف أنواع الإجازات وحدد الرصيد والحالة.", "Add leave types and define balance and status."); AddButton.Content = UiText.T("إضافة نوع", "Add type"); }
    private async void LoadedHandler(object sender, RoutedEventArgs e) => await LoadAsync();
    private async Task LoadAsync() { TypesGrid.ItemsSource = await _hr.GetLeaveTypesAsync(false); }
    private async void Add_Click(object sender, RoutedEventArgs e) => await EditAsync(null);
    private async void Grid_DoubleClick(object sender, MouseButtonEventArgs e) { if (TypesGrid.SelectedItem is LeaveType type) await EditAsync(type); }
    private async Task EditAsync(LeaveType? type)
    {
        var id = type?.Id ?? 0;
        var name = new TextBox { Text = type?.Name ?? string.Empty, Style = (Style)FindResource("AppTextInputStyle") };
        var balanceBox = new TextBox { Text = (type?.DefaultAnnualBalance ?? 0).ToString("0.#"), Style = (Style)FindResource("AppTextInputStyle") };
        var paid = new CheckBox { IsChecked = type?.IsPaid ?? true, Content = UiText.T("إجازة مدفوعة", "Paid leave"), Margin = new Thickness(0, 10, 0, 0) };
        var active = new CheckBox { IsChecked = type?.IsActive ?? true, Content = UiText.T("نشط", "Active"), Margin = new Thickness(0, 8, 0, 0) };
        var panel = new StackPanel { Margin = new Thickness(14) }; panel.Children.Add(new TextBlock { Text = UiText.T("اسم النوع", "Type name") }); panel.Children.Add(name); panel.Children.Add(new TextBlock { Text = UiText.T("الرصيد السنوي", "Annual balance"), Margin = new Thickness(0,10,0,0) }); panel.Children.Add(balanceBox); panel.Children.Add(paid); panel.Children.Add(active);
        var dialog = new Window { Title = UiText.T("نوع الإجازة", "Leave type"), Width = 420, Height = 360, Owner = this, FlowDirection = FlowDirection.RightToLeft, Content = panel };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left }; var save = new Button { Content = UiText.T("حفظ", "Save"), Style = (Style)FindResource("AppHeroButtonStyle"), Width = 100, Margin = new Thickness(0,12,8,0) }; var cancel = new Button { Content = UiText.T("إلغاء", "Cancel"), Style = (Style)FindResource("AppSecondaryButtonStyle"), Width = 100, Margin = new Thickness(0,12,0,0) }; buttons.Children.Add(save); buttons.Children.Add(cancel); panel.Children.Add(buttons);
        cancel.Click += (_, _) => dialog.Close(); save.Click += async (_, _) => { if (!decimal.TryParse(balanceBox.Text, out var balance)) balance = 0; var result = await _hr.SaveLeaveTypeAsync(new LeaveTypeEditDto { Id = id, Name = name.Text, IsPaid = paid.IsChecked == true, DefaultAnnualBalance = balance, IsActive = active.IsChecked == true }); if (!result.Success) { MessageBox.Show(dialog, string.Join(Environment.NewLine, result.Errors)); return; } dialog.DialogResult = true; dialog.Close(); }; dialog.ShowDialog(); await LoadAsync();
    }
}
