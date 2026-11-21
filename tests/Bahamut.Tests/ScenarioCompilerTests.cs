using Bahamut.Contracts;
using Bahamut.Scenario;

namespace Bahamut.Tests;

public class ScenarioCompilerTests
{
    [Fact]
    public void Compiles_crews_then_trucks_then_steps_in_time_order()
    {
        var items = ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast());

        Assert.Equal(17, items.Count); // with truck-d (increment 26b) and act 6's pause and switch (increment 37)
        Assert.Equal(
            [Subjects.CrewPosition, Subjects.CrewPosition, Subjects.FleetState, Subjects.FleetState, Subjects.FleetState, Subjects.FleetState, Subjects.BlastFired],
            items.Take(7).Select(i => i.Event!.Subject));
        Assert.All(items.Take(6), i => Assert.Equal(SimClock.Parse("T-05:00"), i.SimTimeMs));
        Assert.True(items.Zip(items.Skip(1)).All(p => p.First.SimTimeMs <= p.Second.SimTimeMs));
    }

    [Fact]
    public void Ids_are_sequential_and_skip_pauses_and_parked_trucks()
    {
        var ids = ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast())
            .Where(i => !i.IsPause)
            .Select(i => i.Event!.Id)
            .ToList();

        // truck-c is parked (increment 18g) and truck-d an extra truck (increment 26b): their start states have ids of their own,
        // after the other start events.
        Assert.Equal(["sim-0001", "sim-0002", "sim-0003", "sim-0004", "parked-0001", "extra-0001", .. Enumerable.Range(5, 8).Select(n => $"sim-{n:D4}")], ids);
    }

    [Fact]
    public void A_chapter_caption_moves_before_its_pause_and_names_what_it_holds()
    {
        var scenario = BuiltInScenarios.SeismicAfterBlast();
        var pause = scenario.Steps.FindIndex(s => s.Pause);
        scenario.Steps.Insert(pause + 1, new ScenarioStep { At = scenario.Steps[pause].At, Caption = "Act 3", Holds = ["fleet-dispatch"] });

        var items = ScenarioCompiler.Compile(scenario, captions: true).Where(i => i.SimTimeMs == SimClock.Parse("T+12:00")).ToList();
        Assert.Equal(["sim-0007", "caption: Act 2", "caption: Act 3 holds fleet-dispatch", "pause"], items.Select(Describe));

        // Without captions the chapter is not there and the scripted events are the same.
        Assert.Equal(
            ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast()).Select(i => i.Event?.Id),
            ScenarioCompiler.Compile(scenario).Select(i => i.Event?.Id));

        static string Describe(ScheduledItem item) => item switch
        {
            { IsPause: true } => "pause",
            { IsCaption: true } when item.Event!.Read<SimCaption>() is var c => $"caption: {c.Text}{(c.IsChapter ? $" holds {string.Join(",", c.Holds!)}" : "")}",
            _ => item.Event!.Id,
        };
    }

    [Theory]
    [InlineData(false, new[] { "fleet-dispatch" })] // not after a pause
    [InlineData(true, new string[0])]                // holds nothing
    public void A_chapter_follows_a_pause_at_the_same_time_and_holds_something(bool afterPause, string[] holds)
    {
        var scenario = BuiltInScenarios.SeismicAfterBlast();
        var at = afterPause ? scenario.Steps.FindIndex(s => s.Pause) + 1 : 1;
        scenario.Steps.Insert(at, new ScenarioStep { At = scenario.Steps[at - 1].At, Caption = "Act 3", Holds = [.. holds] });

        var ex = Assert.Throws<InvalidOperationException>(() => ScenarioCompiler.Compile(scenario, captions: true));
        Assert.Contains("chapter", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_survey_report_is_a_world_event_that_defaults_to_cleared()
    {
        var report = ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast()).Single(i => i.Event?.Subject == Subjects.SurveyReport);

        Assert.Equal(("sim-0010", SimClock.Parse("T+20:00"), StepActor.World), (report.Event!.Id, report.SimTimeMs, report.Actor));
        Assert.Equal(new SurveyReport("section-3", SurveyReport.Cleared), report.Event.Read<SurveyReport>());

        var scenario = BuiltInScenarios.SeismicAfterBlast();
        scenario.Steps.Single(s => s.Event == "survey.report").Status = null;
        Assert.Equal(SurveyReport.Cleared, ScenarioCompiler.Compile(scenario).Single(i => i.Event?.Subject == Subjects.SurveyReport).Event!.Read<SurveyReport>().Status);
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
