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

    private BusEvent Verdict(string time, MaintenanceWindow window, params RuleViolation[] violations) =>
        Event(Subjects.MaintenanceVerdict, time, new MaintenanceVerdict(window.Id, window.Equipment, window.Zone, window.StartSimTimeMs, violations.Length == 0, violations), "safety-envelope");

    private BusEvent Cancel(string time, string windowId, string source = "inbox") =>
        Event(Subjects.HumanCommand, time, new HumanCommand(HumanCommand.CancelBooking, "safety-officer", Item: windowId), source);

    private static List<MaintenanceWindow> Windows(IEnumerable<BusEvent> events) =>
        [.. AgentReplay.Run(new MaintenanceAgent(), events)
            .Where(o => o.Subject == Subjects.MaintenanceWindowProposed)
            .Select(o => (MaintenanceWindow)o.Payload)];

    // ---- Normal window -----------------------------------------------------------------------------

    [Fact]
    public void Rising_vibration_books_a_window_at_the_next_shift_change_on_its_own()
    {
        var window = Assert.Single(Windows([Risk("T+00:00", TarpLevel.Yellow), Crew("T-05:00", "section-4"), Vibration("T+11:30")]));

        Assert.Equal(("fan-4b", "section-4", false), (window.Equipment, window.Zone, window.BroughtForward));
        Assert.Equal(SimClock.Parse("T+08:00:00"), window.StartSimTimeMs);
        Assert.Equal(SimClock.Parse("T+10:00:00"), window.EndSimTimeMs);
        Assert.Equal(DecisionType.Autonomous, window.DecisionType); // increment 23: the agent books it, the envelope checks it
        Assert.Null(window.Supersedes);
        Assert.Equal(Hashing.Sha256Of(window with { InputHash = "" }), window.InputHash);
    }

    [Fact]
    public void A_booking_waits_until_Safety_Risk_has_rated_the_zone()
    {
        // The envelope judges the booking on Safety Risk's levels, so the agent books only once it knows them too.
        Assert.Empty(Windows([Crew("T-05:00", "section-4"), Vibration("T+04:00")]));

        var window = Assert.Single(Windows([Crew("T-05:00", "section-4"), Vibration("T+04:00"), Risk("T+04:00", TarpLevel.Yellow)]));
        Assert.Equal(DecisionType.Autonomous, window.DecisionType);
        Assert.Equal(2, window.Evidence.Count); // the vibration and the rating
    }

    [Fact]
    public void A_booking_the_envelope_rejects_goes_to_a_person_instead()
    {
        var events = new List<BusEvent> { Risk("T+00:00", TarpLevel.Yellow), Vibration("T+11:30") };
        var booking = Assert.Single(Windows(events));
        events.Add(Verdict("T+11:30", booking, new RuleViolation("E8", "section-4 is locked")));

        var windows = Windows(events);
        Assert.Equal([DecisionType.Autonomous, DecisionType.HumanDecision], windows.Select(w => w.DecisionType));
        Assert.Equal((booking.StartSimTimeMs, booking.Id), (windows[1].StartSimTimeMs, windows[1].Supersedes));
        Assert.Contains("section-4 is locked", windows[1].Reason, StringComparison.Ordinal);
    }

    private BusEvent Withdrawn(string time, MaintenanceWindow window, string source = "safety-envelope") =>
        Event(Subjects.MaintenanceWindowWithdrawn, time, new MaintenanceWithdrawal(window.Id, window.Equipment, window.Zone, window.StartSimTimeMs, [new RuleViolation("E8", "section-4 is locked")]), source);

    [Fact]
    public void A_booking_the_envelope_withdraws_goes_to_a_person()
    {
        // Increment 34: the envelope takes a booking back when its zone is locked; the same window goes to a person.
        var events = new List<BusEvent> { Crew("T-05:00", "section-4"), Risk("T+00:00", TarpLevel.Yellow), Vibration("T+11:30") };
        var booking = Assert.Single(Windows(events));
        events.Add(Verdict("T+11:30", booking));
        events.Add(Withdrawn("T+13:00", booking, source: "fleet-dispatch")); // not the envelope: ignored
        events.Add(Withdrawn("T+13:00", booking with { Id = "maint-other" })); // not this booking: ignored
        Assert.Single(Windows(events));

        events.Add(Withdrawn("T+14:00", booking));
        var windows = Windows(events);
        Assert.Equal([DecisionType.Autonomous, DecisionType.HumanDecision], windows.Select(w => w.DecisionType));
        Assert.Equal((booking.StartSimTimeMs, booking.EndSimTimeMs, booking.Id, false), (windows[1].StartSimTimeMs, windows[1].EndSimTimeMs, windows[1].Supersedes, windows[1].BroughtForward));
        Assert.Contains("took back the agent's booking (section-4 is locked)", windows[1].Reason, StringComparison.Ordinal);
        Assert.Equal(events[^1].Id, windows[1].Evidence[^1]);

        // No longer booked: a person's cancel and a second withdrawal change nothing.
        events.Add(Cancel("T+15:00", booking.Id));
        events.Add(Withdrawn("T+16:00", booking));
        Assert.Equal(2, Windows(events).Count);
    }

    [Fact]
    public void A_person_can_cancel_a_booking_after_rejecting_its_repair()
    {
        // The brought-forward repair takes the fan's latest proposal; the booking keeps its own id (increment 34).
        var events = new List<BusEvent> { Risk("T+00:00", TarpLevel.Yellow), Vibration("T+11:30") };
        var booking = Assert.Single(Windows(events));
        events.Add(Verdict("T+11:30", booking));
        events.Add(Risk("T+12:00", TarpLevel.Orange));
        Assert.True(Windows(events)[1].BroughtForward);
        events.Add(Cancel("T+20:00", booking.Id));
        events.Add(Withdrawn("T+21:00", booking));

        Assert.Equal(2, Windows(events).Count); // cancelled, so the withdrawal hands nothing to a person
    }

    [Fact]
    public void An_approved_booking_stands_and_a_person_can_cancel_it()
    {
        var events = new List<BusEvent> { Crew("T-05:00", "section-4"), Risk("T+00:00", TarpLevel.Yellow), Vibration("T+11:30") };
        var booking = Assert.Single(Windows(events));
        events.Add(Verdict("T+11:30", booking));
        events.Add(Cancel("T+12:00", booking.Id, source: "fleet-dispatch")); // not a person: ignored
        events.Add(Risk("T+12:00", TarpLevel.Orange));
        events.Add(Crew("T+15:00", "section-1"));

        // Still booked, so the repair in the orange, empty zone is proposed to a person and would replace the booking.
        var windows = Windows(events);
        Assert.Equal(2, windows.Count);
        Assert.Equal((DecisionType.HumanDecision, booking.Id), (windows[1].DecisionType, windows[1].Supersedes));

        // Cancelled by a person before section-4 empties: nothing more for this fan.
        events.Insert(4, Cancel("T+12:00", booking.Id));
        Assert.Single(Windows(events));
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
        Assert.Empty(Windows([Risk("T+00:00", TarpLevel.Yellow), Vibration("T+11:30", trend: "steady")]));
        Assert.Single(Windows([Risk("T+00:00", TarpLevel.Yellow), Crew("T-05:00", "section-4"), Vibration("T+11:30"), Vibration("T+11:45")]));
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
            Risk("T+00:00", TarpLevel.Yellow),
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
        Assert.Equal(4, forward.Evidence.Count); // vibration, the yellow rating it was booked on, the orange assessment, the crew movement
    }

    [Theory]
    [InlineData(TarpLevel.Yellow, 0)]   // empty but only yellow
    [InlineData(TarpLevel.Orange, 6)]   // orange but people present
    public void Window_stays_put_unless_the_zone_is_both_orange_and_empty(TarpLevel level, int headcount)
    {
        var windows = Windows([Crew("T-05:00", "section-4", headcount), Risk("T+00:00", TarpLevel.Yellow), Vibration("T+11:30"), Risk("T+12:00", level)]);

        Assert.False(Assert.Single(windows).BroughtForward);
    }

    [Fact]
    public void Red_counts_as_orange_or_above_and_another_zone_does_not_matter()
    {
        Assert.Equal(2, Windows([Vibration("T+11:30"), Risk("T+12:00", TarpLevel.Red)]).Count);
        Assert.Single(Windows([Risk("T+00:00", TarpLevel.Yellow), Vibration("T+11:30"), Risk("T+12:00", TarpLevel.Orange, zone: "section-2")]));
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
        Assert.Equal(("template", "maintenance/v4"), (forward.Rationale?.Model, forward.Rationale?.PromptVersion));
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
        var request = recorder.Requests.Single(r => r.PromptVersion == "maintenance/v4" && r.FallbackText.Contains("moves to now", StringComparison.Ordinal));

        Assert.StartsWith("maint-fan-4b-", window.Supersedes, StringComparison.Ordinal);
        Assert.Contains("it would replace the window booked for the next shift change", request.Prompt, StringComparison.Ordinal);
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
