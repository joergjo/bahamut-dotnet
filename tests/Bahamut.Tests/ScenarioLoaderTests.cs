using Bahamut.Scenario;
using Bahamut.Simulator;

namespace Bahamut.Tests;

public class ScenarioLoaderTests
{
    [Theory]
    [InlineData(BuiltInScenarios.SeismicAfterBlastName)]
    [InlineData(BuiltInScenarios.MethaneSection2Name)]
    public void Yaml_file_matches_the_built_in_scenario(string scenario)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "scenarios", $"{scenario}.yaml");
        var fromYaml = ScenarioCompiler.Compile(ScenarioLoader.Load(path));
        var fromCode = ScenarioCompiler.Compile(BuiltInScenarios.ByName(scenario));

        static IEnumerable<string> Render(IReadOnlyList<ScheduledItem> items) =>
            items.Select(i => i.IsPause ? $"pause@{i.SimTimeMs}" : $"{i.Event!.Id}|{i.Event.Subject}|{i.SimTimeMs}|{i.Event.Payload.GetRawText()}");

        Assert.Equal(Render(fromCode), Render(fromYaml));
    }
}
