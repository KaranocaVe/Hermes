namespace Hermes.Server.Scenarios
{
    public interface IScenarioCatalog
    {
        IReadOnlyList<ScenarioDefinition> List();

        ScenarioDefinition? Get(int id);
    }
}
