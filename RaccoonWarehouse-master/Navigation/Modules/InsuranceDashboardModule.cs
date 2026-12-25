using RaccoonWarehouse.Core.Modules;
using RaccoonWarehouse.Helpers.Localization;
using RaccoonWarehouse.Insurance;

namespace RaccoonWarehouse.Navigation.Modules;

public sealed class InsuranceDashboardModule : IModuleDefinitionProvider
{
    public string ModuleKey => "Insurance";
    public Task<ModuleDefinition> GetDefinitionAsync()
    {
        // Insurance is a pharmacy feature: other activities get an empty module, so its pages
        // and its reports category disappear.
        if (!RaccoonWarehouse.Domain.Settings.BusinessProfile.OffersInsurance)
            return Task.FromResult(new ModuleDefinition(ModuleKey, UiText.T("التأمين", "Insurance"), Array.Empty<ModuleGroupDefinition>()));

        var actions = new[]
        {
            new ModuleActionDefinition("Insurance.Companies", UiText.T("شركات التأمين", "Insurance Companies")),
            new ModuleActionDefinition("Insurance.Claims", UiText.T("مطالبات التأمين", "Insurance Claims")),
            new ModuleActionDefinition("Insurance.Settlements", UiText.T("تسويات التأمين", "Insurance Settlements")),
            new ModuleActionDefinition("Insurance.Setup", UiText.T("إعدادات التأمين", "Insurance Setup"))
        };
        var reports = new[]
        {
            InsuranceReportKeys.Sales, InsuranceReportKeys.Companies, InsuranceReportKeys.Aging,
            InsuranceReportKeys.Rejections, InsuranceReportKeys.Payments
        }.Select(key => new ModuleActionDefinition(key, InsuranceReportKeys.Title(key))).ToArray();
        return Task.FromResult(new ModuleDefinition(ModuleKey, UiText.T("التأمين", "Insurance"), new[] { new ModuleGroupDefinition(UiText.T("إدارة التأمين", "Insurance Management"), actions), new ModuleGroupDefinition(UiText.T("تقارير التأمين", "Insurance reports"), reports) }));
    }
}
