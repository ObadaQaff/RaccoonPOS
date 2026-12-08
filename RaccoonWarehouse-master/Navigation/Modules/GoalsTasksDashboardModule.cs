using RaccoonWarehouse.Core.Modules;
using RaccoonWarehouse.Helpers.Localization;

namespace RaccoonWarehouse.Navigation.Modules;

public sealed class GoalsTasksDashboardModule : IModuleDefinitionProvider
{
    public const string Key = "GoalsTasks";
    public string ModuleKey => Key;
    public Task<ModuleDefinition> GetDefinitionAsync() => Task.FromResult(new ModuleDefinition(Key,
        UiText.T("الأهداف والمهام", "Goals & Tasks"), new[]
        {
            new ModuleGroupDefinition(UiText.T("إدارة العمل", "Work Management"), new[]
            {
                new ModuleActionDefinition("GoalsTasks.Goals", UiText.T("الأهداف", "Goals")),
                new ModuleActionDefinition("GoalsTasks.TeamTasks", UiText.T("مهام الفريق", "Team Tasks")),
                new ModuleActionDefinition("GoalsTasks.MyTasks", UiText.T("مهامي", "My Tasks"))
            })
        }));
}
