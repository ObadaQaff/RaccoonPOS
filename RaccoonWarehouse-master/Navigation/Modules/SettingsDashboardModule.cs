using RaccoonWarehouse.Core.Modules;
using RaccoonWarehouse.Helpers.Localization;

namespace RaccoonWarehouse.Navigation.Modules
{
    public sealed class SettingsDashboardModule : IModuleDefinitionProvider
    {
        public const string Key = "Settings";

        public string ModuleKey => Key;

        public Task<ModuleDefinition> GetDefinitionAsync()
        {
            return Task.FromResult(
                new ModuleDefinition(
                    Key,
                    UiText.T("الإعدادات", "Settings"),
                    new[]
                    {
                        new ModuleGroupDefinition(
                            UiText.T("إعدادات الوحدات", "Unit Settings"),
                            new[]
                            {
                                new ModuleActionDefinition("Units.Create", "إضافة وحدة جديدة"),
                                new ModuleActionDefinition("Units.List", "إستعلام او تعديل وحدة")
                            }),
                        new ModuleGroupDefinition(
                            UiText.T("إعدادات الوحدات الوظيفية", "Module Settings"),
                            new[]
                            {
                                new ModuleActionDefinition("Settings.BusinessProfile", UiText.T("إعداد النشاط", "Business profile")),
                                new ModuleActionDefinition("Settings.Delegates", "إعدادات نظام المندوبين"),
                                new ModuleActionDefinition("Settings.Accounting", "إعدادات نظام المحاسبة"),
                                new ModuleActionDefinition("Settings.Employees", "إعدادات نظام الموظفين"),
                                new ModuleActionDefinition("Settings.GoalsTasks", UiText.T("إعدادات الأهداف والمهام", "Goals & Tasks Settings")),
                                new ModuleActionDefinition("Settings.Hr", "إعدادات الموارد البشرية"),
                                new ModuleActionDefinition("Settings.Permissions", "إدارة مجموعات الصلاحيات"),
                                new ModuleActionDefinition("Settings.InventoryCosting", UiText.T("إعدادات المخزون", "Inventory settings")),
                                new ModuleActionDefinition("Settings.Warehouses", UiText.T("إعدادات المستودعات", "Warehouse settings")),
                                new ModuleActionDefinition("Settings.RefundCode", UiText.T("إعدادات رمز المرتجع", "Refund Code Settings")),
                                new ModuleActionDefinition("Settings.DocumentBranding", UiText.T("إعدادات الطباعة وهوية المنشأة", "Printing and business identity")),
                                new ModuleActionDefinition("Settings.JoFotara", UiText.T("إعدادات جوافوترة", "JoFotara Settings")),
                                new ModuleActionDefinition("Settings.PosRowColors", UiText.T("ألوان صفوف نقطة البيع", "POS Row Colors")),
                                new ModuleActionDefinition("Settings.Notifications", UiText.T("إعدادات الإشعارات", "Notification Settings")),
                                new ModuleActionDefinition("Settings.Language", UiText.T("إعدادات اللغة", "Language Settings"))
                            }),
                        new ModuleGroupDefinition(
                            UiText.T("المراجعة", "Audit"),
                            new[]
                            {
                                new ModuleActionDefinition("Settings.AuditLogs", UiText.T("سجل مراجعة النظام", "System audit log"))
                            }),
                        new ModuleGroupDefinition(
                            UiText.T("تبديل قاعدة البيانات", "Database Switching"),
                            new[]
                            {
                                new ModuleActionDefinition("Settings.SwitchDatabase", UiText.T("تبديل قاعدة البيانات", "Switch Database"))
                            }),
                        new ModuleGroupDefinition(
                            "Dashboard Appearance",
                            new[]
                            {
                                new ModuleActionDefinition("Settings.DashboardAppearance", "Dashboard appearance / تخصيص لوحة التحكم")
                            })
                    }));
        }
    }
}
