using RaccoonWarehouse.Application.Service.Settings;
using RaccoonWarehouse.Core.Modules;
using RaccoonWarehouse.Helpers.Localization;

namespace RaccoonWarehouse.Navigation.Modules;

/// <summary>Sidebar module for delegates and distributors. Empty while the delegate system is switched off.</summary>
public sealed class DelegatesDashboardModule : IModuleDefinitionProvider
{
    public const string Key = "Delegates";
    private readonly IDelegateFeatureService _delegateFeatureService;
    public DelegatesDashboardModule(IDelegateFeatureService delegateFeatureService)
    {
        _delegateFeatureService = delegateFeatureService;
    }
    public string ModuleKey => Key;
    public async Task<ModuleDefinition> GetDefinitionAsync()
    {
        var title = UiText.T("المندوبون والموزعون", "Delegates and Distributors");
        if (!await _delegateFeatureService.IsEnabledAsync())
            return new ModuleDefinition(Key, title, Array.Empty<ModuleGroupDefinition>());
        return new ModuleDefinition(Key, title, new[]
        {
            new ModuleGroupDefinition(UiText.T("الإعداد", "Setup"), new[]
            {
                new ModuleActionDefinition("Delegates.List", UiText.T("إدارة المندوبين", "Manage Delegates")),
                new ModuleActionDefinition("Delegates.Customers", UiText.T("توزيع العملاء على المندوبين", "Delegate Customers")),
                new ModuleActionDefinition("Delegates.Regions", UiText.T("مناطق المبيعات", "Sales Regions")),
                new ModuleActionDefinition("Delegates.Profiles", UiText.T("قوالب المندوبين", "Delegate Templates"))
            }),
            new ModuleGroupDefinition(UiText.T("العمليات", "Operations"), new[]
            {
                new ModuleActionDefinition("Delegates.Orders", UiText.T("طلبيات المندوبين", "Delegate Orders")),
                new ModuleActionDefinition("Delegates.Collections", UiText.T("تحصيلات وعهدة المندوبين", "Delegate Collections")),
                new ModuleActionDefinition("Delegates.Returns", UiText.T("مرتجعات المندوبين", "Delegate Returns")),
                new ModuleActionDefinition("Delegates.Van", UiText.T("مخزون سيارات المندوبين", "Van Stock"))
            }),
            new ModuleGroupDefinition(UiText.T("المتابعة", "Monitoring"), new[]
            {
                new ModuleActionDefinition("Delegates.Board", UiText.T("لوحة متابعة المندوبين", "Delegates Board")),
                new ModuleActionDefinition("Delegates.Performance", UiText.T("أداء وعمولات المندوبين", "Delegate Performance")),
                new ModuleActionDefinition("Delegates.VisitsReport", UiText.T("سجل زيارات المندوبين", "Delegate Visits Log")),
                new ModuleActionDefinition("Delegates.SalesReport", UiText.T("مبيعات المندوبين التفصيلية", "Delegate Sales Details"))
            })
        });
    }
}
