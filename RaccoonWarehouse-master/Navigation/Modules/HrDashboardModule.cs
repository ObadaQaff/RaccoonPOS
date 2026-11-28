using RaccoonWarehouse.Application.Service.Modules;
using RaccoonWarehouse.Core.Modules;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Helpers.Localization;

namespace RaccoonWarehouse.Navigation.Modules;

public sealed class HrDashboardModule : IModuleDefinitionProvider
{
    public const string Key = ModuleStateStore.HrModuleKey;
    private readonly IModuleStateStore _state;
    private readonly IPermissionService _permissions;

    public HrDashboardModule(IModuleStateStore state, IPermissionService permissions)
    {
        _state = state;
        _permissions = permissions;
    }

    public string ModuleKey => Key;

    public Task<ModuleDefinition> GetDefinitionAsync()
    {
        if (!_state.IsEnabled(Key) || !_permissions.HasPermission("HR", PermissionLevel.View))
            return Task.FromResult(new ModuleDefinition(Key, UiText.T("\u0627\u0644\u0645\u0648\u0627\u0631\u062f \u0627\u0644\u0628\u0634\u0631\u064a\u0629", "HR"), Array.Empty<ModuleGroupDefinition>()));

        return Task.FromResult(new ModuleDefinition(Key, UiText.T("\u0627\u0644\u0645\u0648\u0627\u0631\u062f \u0627\u0644\u0628\u0634\u0631\u064a\u0629", "HR"), new[]
        {
            new ModuleGroupDefinition(UiText.T("\u0639\u0645\u0644\u064a\u0627\u062a \u0627\u0644\u0645\u0648\u0627\u0631\u062f \u0627\u0644\u0628\u0634\u0631\u064a\u0629", "HR Operations"), new[]
            {
                new ModuleActionDefinition("HR.Attendance", UiText.T("\u0627\u0644\u062d\u0636\u0648\u0631 \u0648\u0627\u0644\u0627\u0646\u0635\u0631\u0627\u0641", "Attendance")),
                new ModuleActionDefinition("HR.Leaves", UiText.T("\u0625\u062f\u0627\u0631\u0629 \u0627\u0644\u0625\u062c\u0627\u0632\u0627\u062a", "Leave Management")),
                new ModuleActionDefinition("HR.Payroll", UiText.T("\u0627\u0644\u0631\u0648\u0627\u062a\u0628 \u0627\u0644\u0634\u0647\u0631\u064a\u0629", "Payroll"))
            })
        }));
    }
}
