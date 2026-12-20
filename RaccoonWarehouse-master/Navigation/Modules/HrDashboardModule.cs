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
            }),
            // Shown on the reports page (HR category), like the other reports.
            new ModuleGroupDefinition(UiText.T("\u0627\u0644\u062a\u0642\u0627\u0631\u064a\u0631", "Reports"), new[]
            {
                new ModuleActionDefinition(HrReportKeys.Attendance, UiText.T("\u062a\u0642\u0631\u064a\u0631 \u0627\u0644\u062d\u0636\u0648\u0631 \u0648\u0627\u0644\u0627\u0646\u0635\u0631\u0627\u0641", "Attendance report")),
                new ModuleActionDefinition(HrReportKeys.Absence, UiText.T("\u0645\u0644\u062e\u0635 \u0627\u0644\u063a\u064a\u0627\u0628 \u0648\u0627\u0644\u062a\u0623\u062e\u064a\u0631", "Absence & tardiness summary")),
                new ModuleActionDefinition(HrReportKeys.Leaves, UiText.T("\u062a\u0642\u0631\u064a\u0631 \u0627\u0644\u0625\u062c\u0627\u0632\u0627\u062a", "Leave report")),
                new ModuleActionDefinition(HrReportKeys.Sessions, UiText.T("\u0627\u0644\u062c\u0644\u0633\u0627\u062a \u062d\u0633\u0628 \u0627\u0644\u0645\u0648\u0638\u0641", "Sessions by employee"))
            })
        }));
    }
}

/// <summary>Action keys of the HR reports (all start with "Reports." so the reports page lists them).</summary>
public static class HrReportKeys
{
    public const string Attendance = "Reports.HR.Attendance";
    public const string Absence = "Reports.HR.Absence";
    public const string Leaves = "Reports.HR.Leaves";
    public const string Sessions = "Reports.HR.Sessions";

    public static bool IsHrReport(string actionKey) => actionKey.StartsWith("Reports.HR.", StringComparison.Ordinal);
}
