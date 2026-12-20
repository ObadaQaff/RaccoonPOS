using RaccoonWarehouse.Core.Modules;
using RaccoonWarehouse.Helpers.Localization;

namespace RaccoonWarehouse.Navigation.Modules;

public sealed class UsersDashboardModule : IModuleDefinitionProvider
{
    public const string Key = "Users";
    public string ModuleKey => Key;
    public Task<ModuleDefinition> GetDefinitionAsync()
    {
        var actions = new List<ModuleActionDefinition>
        {
            new("Users.Create", UiText.T("إضافة مستخدم جديد", "Create User")),
            new("Users.List", UiText.T("إستعلام او تعديل مستخدم", "Manage Users"))
        };
        return Task.FromResult(new ModuleDefinition(Key, UiText.T("المستخدمون", "Users"), new[] { new ModuleGroupDefinition(UiText.T("إدارة المستخدمين", "User Management"), actions) }));
    }
}
