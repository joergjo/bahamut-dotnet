using Bahamut.Scenario;
using Bahamut.Simulator;

namespace Bahamut.Tests;

public class ScenarioLoaderTests
{
    [Fact]
    public void Yaml_file_matches_the_scenario_used_in_agent_tests()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "scenarios", "seismic-after-blast.yaml");
        var fromYaml = ScenarioCompiler.Compile(ScenarioLoader.Load(path));
        var fromCode = ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast());

        static IEnumerable<string> Render(IReadOnlyList<ScheduledItem> items) =>
            items.Select(i => i.IsPause ? $"pause@{i.SimTimeMs}" : $"{i.Event!.Id}|{i.Event.Subject}|{i.SimTimeMs}|{i.Event.Payload.GetRawText()}");

        Assert.Equal(Render(fromCode), Render(fromYaml));
    }
}
