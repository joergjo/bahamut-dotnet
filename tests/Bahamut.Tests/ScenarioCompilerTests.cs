using Bahamut.Contracts;
using Bahamut.Scenario;

namespace Bahamut.Tests;

public class ScenarioCompilerTests
{
    [Fact]
    public void Compiles_crews_then_trucks_then_steps_in_time_order()
    {
        var items = ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast());

        Assert.Equal(13, items.Count);
        Assert.Equal(
            [Subjects.CrewPosition, Subjects.CrewPosition, Subjects.FleetState, Subjects.FleetState, Subjects.BlastFired],
            items.Take(5).Select(i => i.Event!.Subject));
        Assert.All(items.Take(4), i => Assert.Equal(SimClock.Parse("T-05:00"), i.SimTimeMs));
        Assert.True(items.Zip(items.Skip(1)).All(p => p.First.SimTimeMs <= p.Second.SimTimeMs));
    }

    [Fact]
    public void Ids_are_sequential_and_skip_pauses()
    {
        var ids = ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast())
            .Where(i => !i.IsPause)
            .Select(i => i.Event!.Id)
            .ToList();

        Assert.Equal(Enumerable.Range(1, 10).Select(n => $"sim-{n:D4}"), ids);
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
