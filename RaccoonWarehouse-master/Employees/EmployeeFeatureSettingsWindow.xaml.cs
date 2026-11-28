using RaccoonWarehouse.Application.Service.Modules;
using RaccoonWarehouse.Core.Modules;
using RaccoonWarehouse.Helpers.Localization;
using System.Windows;

namespace RaccoonWarehouse.Employees;

public partial class EmployeeFeatureSettingsWindow : Window
{
    private readonly IModuleStateStore _modules;

    public EmployeeFeatureSettingsWindow(IModuleStateStore modules)
    {
        _modules = modules;
        InitializeComponent();
        Loaded += (_, _) => Enabled.IsChecked = _modules.IsEnabled(ModuleStateStore.EmployeesModuleKey);
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await _modules.SetEnabledAsync(ModuleStateStore.EmployeesModuleKey, Enabled.IsChecked == true);
            MessageBox.Show(UiText.T(
                "تم حفظ إعدادات الموظفين. أعد فتح لوحة التحكم لتحديث القوائم.",
                "Employee settings saved. Reopen the dashboard to refresh the navigation."));
            Close();
        }
        catch (InvalidOperationException ex)
        {
            MessageBox.Show(
                ex.Message.Contains("Disable HR", StringComparison.OrdinalIgnoreCase)
                    ? UiText.T(
                        "لا يمكن تعطيل الموظفين قبل تعطيل الموارد البشرية أولاً.",
                        "Disable HR before disabling Employees.")
                    : ex.Message,
                UiText.T("تعذر حفظ الإعدادات", "Unable to save settings"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
