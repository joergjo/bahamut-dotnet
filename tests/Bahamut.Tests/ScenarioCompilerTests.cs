using Bahamut.Contracts;
using Bahamut.Scenario;

namespace Bahamut.Tests;

public class ScenarioCompilerTests
{
    [Fact]
    public void Compiles_crews_first_then_steps_in_time_order()
    {
        var items = ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast());

        Assert.Equal(9, items.Count);
        Assert.Equal(Subjects.CrewPosition, items[0].Event!.Subject);
        Assert.Equal(SimClock.Parse("T-05:00"), items[0].SimTimeMs);
        Assert.Equal(Subjects.BlastFired, items[2].Event!.Subject);
        Assert.True(items.Zip(items.Skip(1)).All(p => p.First.SimTimeMs <= p.Second.SimTimeMs));
    }

    [Fact]
    public void Ids_are_sequential_and_skip_pauses()
    {
        var ids = ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast())
            .Where(i => !i.IsPause)
            .Select(i => i.Event!.Id)
            .ToList();

        Assert.Equal(new[] { "sim-0001", "sim-0002", "sim-0003", "sim-0004", "sim-0005", "sim-0006", "sim-0007" }, ids);
    }

    [Fact]
    public void Same_scenario_compiles_to_identical_events()
    {
        static string Render() => string.Join("\n", ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast())
            .Where(i => !i.IsPause)
            .Select(i => $"{i.Event!.Id}|{i.Event.Subject}|{i.SimTimeMs}|{i.Event.Payload.GetRawText()}"));

        Assert.Equal(Render(), Render());
    }

    [Fact]
    public void Unknown_zone_is_rejected_with_the_step()
    {
        var scenario = BuiltInScenarios.SeismicAfterBlast();
        scenario.Steps[0].Zone = "section-9";

        var ex = Assert.Throws<InvalidOperationException>(() => ScenarioCompiler.Compile(scenario));
        Assert.Contains("step 1", ex.Message);
    }
}
