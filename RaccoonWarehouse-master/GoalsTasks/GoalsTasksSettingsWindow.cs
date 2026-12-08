using RaccoonWarehouse.Core.Modules;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Helpers.Localization;
using System.Windows;
using System.Windows.Controls;

namespace RaccoonWarehouse.GoalsTasks;

public sealed class GoalsTasksSettingsWindow : Window
{
    public GoalsTasksSettingsWindow(IModuleStateStore modules, IPermissionService permissions)
    {
        WorkUi.Prepare(this, UiText.T("إعدادات الأهداف والمهام", "Goals & Tasks Settings")); var panel = WorkUi.Form(this);
        panel.Children.Add(new TextBlock { Text = UiText.T("طبّق تحديث قاعدة البيانات واضبط صلاحيات الموظفين قبل تفعيل الوحدة.", "Apply the database update and configure employee permissions before enabling the module."), TextWrapping = TextWrapping.Wrap });
        var enabled = WorkUi.Field(panel, UiText.T("حالة الوحدة", "Module status"), new CheckBox
        { Content = UiText.T("تفعيل الأهداف والمهام", "Enable Goals & Tasks"), IsChecked = modules.IsEnabled("GoalsTasks") });
        WorkUi.Button(panel, UiText.T("حفظ", "Save"), async () =>
        {
            if (!permissions.HasPermission("Settings.ModuleManagement", PermissionLevel.Admin)) throw new RaccoonWarehouse.Domain.GoalsTasks.WorkValidationException("AccessDenied");
            await modules.SetEnabledAsync("GoalsTasks", enabled.IsChecked == true); DialogResult = true;
        }, this);
    }
}
