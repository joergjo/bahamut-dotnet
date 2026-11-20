using Bahamut.Agents.Core;
using Bahamut.Agents.Maintenance;
using Bahamut.Contracts;
using Bahamut.Demo.Kernel;
using Bahamut.Scenario;

namespace Bahamut.Tests;

public class MaintenanceTests
{
    private int sequence;

    private BusEvent Event<T>(string subject, string time, T payload, string source = "simulator") =>
        BusEvent.Create($"e-{++sequence:D4}", subject, SimClock.Parse(time), source, payload);

    private BusEvent Vibration(string time, string trend = "rising", string fan = "fan-4b", string zone = "section-4") =>
        Event(Subjects.SensorVentVibration, time, new VentVibration(fan, zone, trend));

    private BusEvent Risk(string time, TarpLevel level, string zone = "section-4") =>
        Event(Subjects.RiskZone, time, new RiskZone(zone, 0.5, level, []), "safety-risk");

    private BusEvent Crew(string time, string zone, int headcount = 6) =>
        Event(Subjects.CrewPosition, time, new CrewPosition("crew-a", zone, headcount));

    private static List<MaintenanceWindow> Windows(IEnumerable<BusEvent> events) =>
        [.. AgentReplay.Run(new MaintenanceAgent(), events)
            .Where(o => o.Subject == Subjects.MaintenanceWindowProposed)
            .Select(o => (MaintenanceWindow)o.Payload)];

    // ---- Normal window -----------------------------------------------------------------------------

    [Fact]
    public void Rising_vibration_proposes_a_window_at_the_next_shift_change()
    {
        var window = Assert.Single(Windows([Crew("T-05:00", "section-4"), Vibration("T+11:30")]));

        Assert.Equal(("fan-4b", "section-4", false), (window.Equipment, window.Zone, window.BroughtForward));
        Assert.Equal(SimClock.Parse("T+08:00:00"), window.StartSimTimeMs);
        Assert.Equal(SimClock.Parse("T+10:00:00"), window.EndSimTimeMs);
        Assert.Equal(DecisionType.HumanDecision, window.DecisionType);
        Assert.Null(window.Supersedes);
        Assert.Equal(Hashing.Sha256Of(window with { InputHash = "" }), window.InputHash);
    }

    [Theory]
    [InlineData("T-05:00", "T+00:00:00")]
    [InlineData("T+00:00", "T+08:00:00")]
    [InlineData("T+07:59:59", "T+08:00:00")]
    [InlineData("T+08:00:00", "T+16:00:00")]
    public void Next_shift_change_is_strictly_later(string now, string expected) =>
        Assert.Equal(SimClock.Parse(expected), ShiftCalendar.NextChange(SimClock.Parse(now)));

    [Fact]
    public void Steady_vibration_and_repeated_rising_readings_propose_nothing_new()
    {
        Assert.Empty(Windows([Vibration("T+11:30", trend: "steady")]));
        Assert.Single(Windows([Crew("T-05:00", "section-4"), Vibration("T+11:30"), Vibration("T+11:45")]));
    }

    // ---- Brought forward ---------------------------------------------------------------------------

    [Fact]
    public void Orange_and_empty_at_the_time_of_the_reading_brings_the_window_forward_at_once()
    {
        var windows = Windows([Risk("T+05:00", TarpLevel.Orange), Vibration("T+11:30")]);

        Assert.Equal([false, true], windows.Select(w => w.BroughtForward));
        Assert.Equal(SimClock.Parse("T+11:30"), windows[1].StartSimTimeMs);
        Assert.Equal(windows[0].Id, windows[1].Supersedes);
    }

    [Fact]
    public void Window_moves_forward_once_the_crew_has_left_an_orange_zone()
    {
        var windows = Windows(
        [
            Crew("T-05:00", "section-4"),
            Vibration("T+11:30"),
            Risk("T+12:00", TarpLevel.Orange),   // people still there: not yet
            Crew("T+15:00", "section-1"),          // now empty
            Crew("T+16:00", "section-1"),          // no second move
        ]);

        Assert.Equal(2, windows.Count);
        var forward = windows[1];
        Assert.True(forward.BroughtForward);
        Assert.Equal((SimClock.Parse("T+15:00"), SimClock.Parse("T+02:15:00")), (forward.StartSimTimeMs, forward.EndSimTimeMs));
        Assert.Equal(windows[0].Id, forward.Supersedes);
        Assert.Equal(3, forward.Evidence.Count); // vibration, the orange assessment, the crew movement
    }

    [Theory]
    [InlineData(TarpLevel.Yellow, 0)]   // empty but only yellow
    [InlineData(TarpLevel.Orange, 6)]   // orange but people present
    public void Window_stays_put_unless_the_zone_is_both_orange_and_empty(TarpLevel level, int headcount)
    {
        var windows = Windows([Crew("T-05:00", "section-4", headcount), Vibration("T+11:30"), Risk("T+12:00", level)]);

        Assert.False(Assert.Single(windows).BroughtForward);
    }

    [Fact]
    public void Red_counts_as_orange_or_above_and_another_zone_does_not_matter()
    {
        Assert.Equal(2, Windows([Vibration("T+11:30"), Risk("T+12:00", TarpLevel.Red)]).Count);
        Assert.Single(Windows([Vibration("T+11:30"), Risk("T+12:00", TarpLevel.Orange, zone: "section-2")]));
    }

    // ---- Main scenario -----------------------------------------------------------------------------

    [Fact]
    public async Task In_the_main_scenario_the_window_is_brought_forward_right_after_crew_a_has_withdrawn()
    {
        var log = await new DemoKernel(DemoComponents.Create())
            .RunAsync(ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast()), TestContext.Current.CancellationToken);

        var proposals = log.Where(e => e.Subject == Subjects.MaintenanceWindowProposed).ToList();
        Assert.Equal([SimClock.Parse("T+11:30"), SimClock.Parse("T+15:00")], proposals.Select(e => e.SimTimeMs));

        var withdrawal = log.Single(e => e.Subject == Subjects.CrewPosition && e.Read<CrewPosition>() is { CrewId: "crew-a", Zone: "section-1" });
        Assert.True(log.ToList().IndexOf(proposals[1]) > log.ToList().IndexOf(withdrawal));

        var forward = proposals[1].Read<MaintenanceWindow>();
        Assert.True(forward.BroughtForward);
        Assert.Contains(withdrawal.Id, forward.Evidence);
        Assert.Equal(("template", "maintenance/v3"), (forward.Rationale?.Model, forward.Rationale?.PromptVersion));
        Assert.Equal("fitter", forward.RequiredQualification);
    }

    [Fact]
    public async Task A_brought_forward_window_names_the_one_it_replaces_in_words_not_by_id()
    {
        // Increment 27a: the control room shows the rationale, so its facts carry no id; the payload keeps the id.
        var recorder = new RecordingRationale();
        var log = await new DemoKernel(DemoComponents.Create(recorder))
            .RunAsync(ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast()), TestContext.Current.CancellationToken);

        var window = log.Select(e => e.Subject == Subjects.MaintenanceWindowProposed ? e.Read<MaintenanceWindow>() : null).Single(w => w is { BroughtForward: true })!;
        var request = recorder.Requests.Single(r => r.PromptVersion == "maintenance/v3" && r.FallbackText.Contains("moves to now", StringComparison.Ordinal));

        Assert.StartsWith("maint-fan-4b-", window.Supersedes, StringComparison.Ordinal);
        Assert.Contains("it replaces the window planned for the next shift change", request.Prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("maint-", request.Prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("maint-", request.FallbackText, StringComparison.Ordinal);
    }

    private sealed class RecordingRationale : IRationaleProvider
    {
        public List<RationaleRequest> Requests { get; } = [];

        public Task<Rationale> GetAsync(RationaleRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return new TemplateRationaleProvider().GetAsync(request, cancellationToken);
        }
    }

    [Fact]
    public void Maintenance_decisions_replay_identically()
    {
        static string Run() => System.Text.Json.JsonSerializer.Serialize(
            AgentReplay.Run(new MaintenanceAgent(), ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast()).Where(i => !i.IsPause).Select(i => i.Event!))
                .Select(o => o.Payload).ToList(),
            BahamutJson.Options);

        Assert.Equal(Run(), Run());
    }
}
