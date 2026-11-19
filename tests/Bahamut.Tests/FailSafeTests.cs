using System.Collections.Immutable;
using Bahamut.Agents.FleetDispatch;
using Bahamut.Agents.SafetyRisk;
using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Demo.Kernel;
using Bahamut.Presentation;
using Bahamut.Safety.Envelope;
using Bahamut.Scenario;

namespace Bahamut.Tests;

/// <summary>Increment 20: fail-safe on a switched-off or silent Safety Risk agent and on a missing safety heartbeat.</summary>
public class FailSafeTests
{
    private int sequence;

    private BusEvent Event<T>(string subject, string time, string source, T payload) =>
        BusEvent.Create($"e-{++sequence:D4}", subject, SimClock.Parse(time), source, payload);

    private BusEvent Tick(string time) => Event(Subjects.SimTick, time, ScenarioCompiler.Source, new SimTick());

    private static BusEvent RiskHeartbeat(string time) => Heartbeat.At(EnvelopeRules.RiskSource, SimClock.Parse(time));

    private BusEvent KillSwitch(string agent, string action, string time) =>
        Event(Subjects.KillSwitch(agent), time, "presenter", new ControlCommand(action, agent));

    private static ScheduledItem Item(BusEvent evt) => new(evt.SimTimeMs, evt, null);

    private static List<ScheduledItem> MainSchedule() => [.. ScenarioCompiler.Schedule(BuiltInScenarios.SeismicAfterBlast())];

    private static void Insert(List<ScheduledItem> items, ScheduledItem item)
    {
        var at = items.FindIndex(i => i.SimTimeMs > item.SimTimeMs);
        items.Insert(at < 0 ? items.Count : at, item);
    }

    private static Task<IReadOnlyList<BusEvent>> Run(IReadOnlyList<ScheduledItem> items, IEnumerable<IEventComponent>? components = null) =>
        new DemoKernel(components ?? DemoComponents.Create()).RunAsync(items, TestContext.Current.CancellationToken);

    // ---- Contracts -----------------------------------------------------------------------------------

    [Fact]
    public void The_envelope_trusts_the_levels_of_the_safety_risk_agent()
    {
        Assert.Equal(SafetyRiskAgent.AgentName, EnvelopeRules.RiskSource);
    }

    [Fact]
    public void A_heartbeat_names_its_component_and_tick()
    {
        var heartbeat = Heartbeat.At(Heartbeat.SafetyLayer, SimClock.Parse("T+03:00"));

        Assert.Equal(("safety-layer-heartbeat-T+00:03:00", "bahamut.heartbeat.safety-layer", Heartbeat.SafetyLayer), (heartbeat.Id, heartbeat.Subject, heartbeat.Source));
        Assert.Equal(Heartbeat.SafetyLayer, heartbeat.Read<Heartbeat>().Component);
        Assert.True(Subjects.IsHeartbeat(heartbeat.Subject));
        Assert.False(Subjects.IsHeartbeat(Subjects.SimTick));
    }

    [Fact]
    public async Task Every_agent_that_is_switched_on_and_the_safety_layer_answer_a_tick_with_a_heartbeat()
    {
        var components = DemoComponents.Create();
        var ct = TestContext.Current.CancellationToken;
        var killed = components.Single(c => c.Name == FleetDispatchAgent.AgentName);
        await killed.HandleAsync(KillSwitch(FleetDispatchAgent.AgentName, ControlCommand.Kill, "T+00:30"), ct);

        var tick = Tick("T+01:00");
        var heartbeats = new List<string>();
        foreach (var component in components)
        {
            heartbeats.AddRange((await component.HandleAsync(tick, ct)).Where(e => Subjects.IsHeartbeat(e.Subject)).Select(e => e.Source));
        }

        Assert.Equal([Heartbeat.SafetyLayer, "safety-risk", "maintenance", "shift-planning"], heartbeats);
    }

    // ---- Envelope: untrusted risk levels -------------------------------------------------------------

    private static EnvelopeState EnvelopeWorld() =>
        EnvelopeState.Initial with
        {
            RiskFeedSeen = true,
            Trucks = ImmutableSortedDictionary.CreateRange(StringComparer.Ordinal, new Dictionary<string, FleetState>
            {
                ["auto"] = new("auto", TruckType.Autonomous, MineLayout.Decline, TruckStatus.Idle, "section-2", []),
                ["manned"] = new("manned", TruckType.Manned, MineLayout.Decline, TruckStatus.Idle, "section-1", []),
            }),
        };

    private static FleetCommand Drive(string truck, string proposedBy = FleetDispatchAgent.AgentName) =>
        new($"{truck}-{proposedBy}", truck, [MineLayout.Decline, "section-1"], proposedBy, "test");

    private static FleetCommand Stop(string truck) => new($"{truck}-stop", truck, [MineLayout.Decline], FleetDispatchAgent.AgentName, "test");

    private static EnvelopeState Apply(EnvelopeState state, params BusEvent[] events) =>
        events.Aggregate(state, (s, e) => EnvelopeRules.Apply(s, e).State);

    [Fact]
    public void A_switched_off_safety_risk_agent_makes_e4_reject_every_autonomous_route_but_not_stops_or_manned_trucks()
    {
        var state = Apply(EnvelopeWorld(), KillSwitch("safety-risk", ControlCommand.Kill, "T+20:30"));

        var dispatch = EnvelopeRules.Check(state, Drive("auto"));
        Assert.Equal([EnvelopeRules.E4], dispatch.Select(v => v.Rule));
        Assert.Equal("safety-risk is switched off, so its risk levels cannot be trusted", dispatch[0].Detail);
        Assert.Equal([EnvelopeRules.E4], EnvelopeRules.Check(state, Drive("auto", FleetCommand.Controller)).Select(v => v.Rule)); // a person too
        Assert.Empty(EnvelopeRules.Check(state, Stop("auto")));
        Assert.Empty(EnvelopeRules.Check(state, Drive("manned")));

        // Resume: its next heartbeat (or any output) is a sign of life; the levels count again.
        state = Apply(state, KillSwitch("safety-risk", ControlCommand.Resume, "T+21:00"));
        Assert.Empty(EnvelopeRules.Check(state, Drive("auto")));
    }

    [Fact]
    public void A_silent_safety_risk_agent_is_untrusted_on_the_third_tick_without_a_sign_of_life_until_it_speaks_again()
    {
        var state = Apply(EnvelopeWorld(), RiskHeartbeat("T+01:00"), Tick("T+02:00"), Tick("T+03:00"));
        Assert.Empty(EnvelopeRules.Check(state, Drive("auto"))); // two heartbeats missed are tolerated

        state = Apply(state, Tick("T+04:00"));
        var verdict = EnvelopeRules.Check(state, Drive("auto"));
        Assert.Equal([EnvelopeRules.E4], verdict.Select(v => v.Rule));
        Assert.Equal("no sign of life from safety-risk since T+00:01:00, so its risk levels cannot be trusted", verdict[0].Detail);
        Assert.Empty(EnvelopeRules.Check(state, Stop("auto")));
        Assert.Empty(EnvelopeRules.Check(state, Drive("manned")));

        // Any event from the agent counts, a risk level as well as a heartbeat.
        var level = BusEvent.Create("safety-risk-0001", Subjects.RiskZone, SimClock.Parse("T+04:30"), EnvelopeRules.RiskSource,
            new RiskZone("section-4", 0.1, TarpLevel.Green, []));
        Assert.Empty(EnvelopeRules.Check(Apply(state, level), Drive("auto")));
        Assert.Empty(EnvelopeRules.Check(Apply(state, RiskHeartbeat("T+05:00")), Drive("auto")));
    }

    [Fact]
    public void Other_agents_heartbeats_do_not_count_for_safety_risk()
    {
        var state = Apply(
            EnvelopeWorld(),
            Tick("T+01:00"), Heartbeat.At("maintenance", SimClock.Parse("T+01:00")),
            Tick("T+02:00"), Heartbeat.At(Heartbeat.SafetyLayer, SimClock.Parse("T+02:00")),
            Tick("T+03:00"));

        Assert.Equal("no sign of life from safety-risk, so its risk levels cannot be trusted", Assert.Single(EnvelopeRules.Check(state, Drive("auto"))).Detail);
    }

    // ---- Fleet simulator: missing safety heartbeat ---------------------------------------------------

    private async Task<(FleetSimulator Fleet, List<FleetState> States)> FleetAt(params BusEvent[] events)
    {
        var fleet = new FleetSimulator();
        var states = new List<FleetState>();
        foreach (var evt in events)
        {
            states.AddRange((await fleet.HandleAsync(evt, TestContext.Current.CancellationToken)).Select(e => e.Read<FleetState>()));
        }

        return (fleet, states);
    }

    private BusEvent Initial(FleetState state) => Event(Subjects.FleetState, "T+00:00", ScenarioCompiler.Source, state);

    private BusEvent SafetyHeartbeat(string time) => Heartbeat.At(Heartbeat.SafetyLayer, SimClock.Parse(time));

    [Fact]
    public async Task Autonomous_trucks_stop_on_the_third_tick_without_a_safety_heartbeat_and_wait_when_it_returns()
    {
        var auto = new FleetState("auto", TruckType.Autonomous, MineLayout.Crusher, TruckStatus.EnRoute, "section-1", [MineLayout.Crusher, MineLayout.Decline, "section-1"]);
        var parked = new FleetState("parked", TruckType.Autonomous, MineLayout.Crusher, TruckStatus.Idle, "section-3", []);
        var manned = new FleetState("manned", TruckType.Manned, MineLayout.Crusher, TruckStatus.EnRoute, "section-1", [MineLayout.Crusher, MineLayout.Decline, "section-1"]);

        var (fleet, states) = await FleetAt(Initial(auto), Initial(parked), Initial(manned), Tick("T+01:00"), SafetyHeartbeat("T+01:00"), Tick("T+02:00"), Tick("T+03:00"));
        Assert.DoesNotContain(states, s => s.Status == TruckStatus.FailSafe); // two missed heartbeats are tolerated

        var stopped = (await fleet.HandleAsync(Tick("T+04:00"), TestContext.Current.CancellationToken)).Select(e => e.Read<FleetState>()).ToList();
        Assert.Equal([("auto", TruckStatus.FailSafe), ("parked", TruckStatus.FailSafe)], stopped.Select(s => (s.TruckId, s.Status)));
        Assert.All(stopped, s => Assert.Empty(s.Route));
        Assert.Equal(TruckStatus.EnRoute, fleet.Trucks["manned"].Status); // manned trucks carry on

        // While stopped, approved commands are ignored, and further ticks change nothing.
        var command = new FleetCommand("cmd-1", "parked", [MineLayout.Crusher, MineLayout.Decline], FleetDispatchAgent.AgentName, "test");
        Assert.DoesNotContain(await fleet.HandleAsync(Event(Subjects.FleetCommandApproved, "T+04:30", "safety-envelope", command), TestContext.Current.CancellationToken),
            e => e.Read<FleetState>().TruckId == "parked");
        Assert.DoesNotContain(await fleet.HandleAsync(Tick("T+05:00"), TestContext.Current.CancellationToken), e => e.Read<FleetState>().Type == TruckType.Autonomous);

        // The heartbeat returns: the trucks are idle where they stopped, waiting to be sent.
        var back = (await fleet.HandleAsync(SafetyHeartbeat("T+06:00"), TestContext.Current.CancellationToken)).Select(e => e.Read<FleetState>()).ToList();
        Assert.Equal([("auto", TruckStatus.Idle), ("parked", TruckStatus.Idle)], back.Where(s => s.Type == TruckType.Autonomous).Select(s => (s.TruckId, s.Status)));
        var moved = (await fleet.HandleAsync(Event(Subjects.FleetCommandApproved, "T+06:30", "safety-envelope", command with { Id = "cmd-2" }), TestContext.Current.CancellationToken))
            .Select(e => e.Read<FleetState>()).Single(s => s.TruckId == "parked");
        Assert.Equal(TruckStatus.EnRoute, moved.Status);
    }

    [Fact]
    public async Task The_fail_safe_leaves_halted_trucks_halted_and_returns_handed_over_trucks_to_manual_dispatch()
    {
        var halted = new FleetState("halted", TruckType.Autonomous, "section-4", TruckStatus.Idle, "section-4", []);
        var handed = new FleetState("handed", TruckType.Autonomous, MineLayout.Crusher, TruckStatus.Idle, "section-3", []);
        var (fleet, _) = await FleetAt(
            Initial(halted), Initial(handed),
            Event(Subjects.FleetHalt, "T+00:30", "exclusion-zone", new FleetHalt("section-4", "seismic event")),
            Tick("T+01:00"), Tick("T+02:00"), Tick("T+03:00"));
        Assert.Equal((TruckStatus.Halted, TruckStatus.FailSafe), (fleet.Trucks["halted"].Status, fleet.Trucks["handed"].Status));

        // Fleet dispatch is switched off during the fail-safe stop: the truck belongs to people when the heartbeat returns.
        await fleet.HandleAsync(KillSwitch(FleetSimulator.Dispatcher, ControlCommand.Kill, "T+03:30"), TestContext.Current.CancellationToken);
        await fleet.HandleAsync(SafetyHeartbeat("T+04:00"), TestContext.Current.CancellationToken);

        Assert.Equal((TruckStatus.Halted, TruckStatus.ManualDispatch), (fleet.Trucks["halted"].Status, fleet.Trucks["handed"].Status));
    }

    [Fact]
    public async Task Without_the_watch_a_missing_heartbeat_stops_nothing()
    {
        var fleet = new FleetSimulator(watchSafetyLayer: false);
        var ct = TestContext.Current.CancellationToken;
        await fleet.HandleAsync(Initial(new FleetState("auto", TruckType.Autonomous, MineLayout.Crusher, TruckStatus.Idle, "section-3", [])), ct);
        foreach (var minute in Enumerable.Range(1, 10))
        {
            await fleet.HandleAsync(Tick($"T+{minute:D2}:00"), ct);
        }

        Assert.Equal(TruckStatus.Idle, fleet.Trucks["auto"].Status);
    }

    // ---- Kernel ----------------------------------------------------------------------------------------

    /// <summary>A component whose heartbeats are lost between two times (a dead or cut-off safety host).</summary>
    private sealed class Silenced(IEventComponent inner, long from, long until) : IEventComponent
    {
        public string Name => inner.Name;

        public async Task<IReadOnlyList<BusEvent>> HandleAsync(BusEvent evt, CancellationToken cancellationToken)
        {
            var outputs = await inner.HandleAsync(evt, cancellationToken);
            return evt.SimTimeMs >= from && evt.SimTimeMs < until ? [.. outputs.Where(e => !Subjects.IsHeartbeat(e.Subject))] : outputs;
        }
    }

    [Theory]
    [InlineData("seismic-after-blast")]
    [InlineData("methane-section-2")]
    public async Task Nothing_fails_safe_in_a_normal_run_and_the_kernel_logs_no_heartbeat(string scenario)
    {
        var log = await Run(ScenarioCompiler.Schedule(BuiltInScenarios.ByName(scenario)));

        Assert.DoesNotContain(log, e => Subjects.IsHeartbeat(e.Subject));
        Assert.DoesNotContain(log, e => e.Subject == Subjects.FleetState && e.Read<FleetState>().Status == TruckStatus.FailSafe);
        Assert.DoesNotContain(log, e => e.Subject == Subjects.EnvelopeVerdict && e.Read<EnvelopeVerdict>().Violations.Any(v => v.Rule == EnvelopeRules.E4));
    }

    [Fact]
    public async Task Kernel_a_dead_safety_host_stops_the_autonomous_truck_and_dispatch_sends_it_on_when_the_heartbeat_returns()
    {
        var components = DemoComponents.Create()
            .Select(c => c.Name == Heartbeat.SafetyLayer ? new Silenced(c, SimClock.Parse("T+02:00"), SimClock.Parse("T+07:00")) : c);

        var log = await Run(MainSchedule(), components);
        var truckA = log.Where(e => e.Subject == Subjects.FleetState && e.Read<FleetState>().TruckId == "truck-a").ToList();

        // Heartbeats at T+02:00 and T+03:00 are missed; the tick at T+04:00 stops truck-a (truck-c, parked, too).
        var stop = truckA.First(e => e.Read<FleetState>().Status == TruckStatus.FailSafe);
        Assert.Equal(SimClock.Parse("T+04:00"), stop.SimTimeMs);
        Assert.Equal(TruckStatus.FailSafe, log.Single(e => e.SimTimeMs == stop.SimTimeMs && e.Subject == Subjects.FleetState && e.Read<FleetState>().TruckId == "truck-c").Read<FleetState>().Status);
        Assert.DoesNotContain(log, e => e.Subject == Subjects.FleetState && e.Read<FleetState>().TruckId == "truck-b" && e.Read<FleetState>().Status == TruckStatus.FailSafe);

        // It stays where it is until the heartbeat returns at T+07:00, then it is idle and dispatch sends it on.
        var back = truckA.First(e => e.SimTimeMs > stop.SimTimeMs);
        Assert.Equal((SimClock.Parse("T+07:00"), TruckStatus.Idle, stop.Read<FleetState>().Node), (back.SimTimeMs, back.Read<FleetState>().Status, back.Read<FleetState>().Node));
        var proposal = log.First(e => e.Subject == Subjects.FleetCommandProposed && e.Read<FleetCommand>().TruckId == "truck-a");
        Assert.Equal(back.SimTimeMs, proposal.SimTimeMs);
        Assert.Contains("the safety layer is back after a fail-safe stop of truck-a", proposal.Read<FleetCommand>().Reason, StringComparison.Ordinal);
        Assert.Equal([back.Id], proposal.Read<FleetCommand>().Evidence);
    }

    [Fact]
    public async Task Kernel_switching_off_safety_risk_after_the_show_makes_the_envelope_reject_a_dispatch_by_hand_until_it_is_back()
    {
        // The storyboard's optional act 5 beat: the presenter switches off Safety Risk, the controller dispatches truck-a from
        // the decline back to the crusher by hand, the envelope fails safe; after Safety Risk is back on (and has ticked once),
        // the same route passes.
        var items = MainSchedule();
        var route = new[] { MineLayout.Decline, MineLayout.Crusher };
        Insert(items, Item(KillSwitch("safety-risk", ControlCommand.Kill, "T+21:30")));
        Insert(items, Item(Event(Subjects.FleetCommandProposed, "T+22:30", "inbox", new FleetCommand("inbox-dispatch-0001", "truck-a", route, FleetCommand.Controller, "by hand"))));
        Insert(items, Item(KillSwitch("safety-risk", ControlCommand.Resume, "T+23:30")));
        Insert(items, Item(Event(Subjects.FleetCommandProposed, "T+24:30", "inbox", new FleetCommand("inbox-dispatch-0002", "truck-a", route, FleetCommand.Controller, "by hand"))));

        var log = await Run(items);
        var verdicts = log.Where(e => e.Subject == Subjects.EnvelopeVerdict).Select(e => e.Read<EnvelopeVerdict>()).Where(v => v.CommandId.StartsWith("inbox-", StringComparison.Ordinal)).ToList();

        Assert.Equal(2, verdicts.Count);
        Assert.False(verdicts[0].Approved);
        Assert.Equal([EnvelopeRules.E4], verdicts[0].Violations.Select(v => v.Rule));
        Assert.Equal("cannot be checked: Safety Risk is switched off", RuleText.Of(verdicts[0].Violations[0]));
        Assert.True(verdicts[1].Approved);
        Assert.Contains(log, e => e.Subject == Subjects.FleetState && e.SimTimeMs == SimClock.Parse("T+24:30") &&
            e.Read<FleetState>() is { TruckId: "truck-a", Status: TruckStatus.EnRoute });
    }

    // ---- Presentation --------------------------------------------------------------------------------

    [Fact]
    public void Heartbeats_are_neither_feed_rows_nor_steps_and_a_fail_safe_stop_reads_plainly()
    {
        var feed = new Feed();
        Assert.Null(feed.Add(Heartbeat.At("safety-risk", 0)));
        Assert.False(RevealQueue.Counts(Heartbeat.At("safety-risk", 0)));
        Assert.False(RevealQueue.IsStep(Heartbeat.At(Heartbeat.SafetyLayer, 0)));
        Assert.Equal("heartbeat of safety-layer", EventText.Describe(Heartbeat.At(Heartbeat.SafetyLayer, 0)));

        var stopped = BusEvent.Create("fleet-sim-0009", Subjects.FleetState, 0, FleetSimulator.ComponentName,
            new FleetState("truck-a", TruckType.Autonomous, MineLayout.Decline, TruckStatus.FailSafe, "section-4", []));
        Assert.Equal("truck-a stopped at the decline: no signal from the safety layer", PlainText.Short(stopped));
        Assert.Equal(FeedTone.Warning, Feed.ToEntry(1, stopped).Tone);
        Assert.Equal("cannot be checked: no sign of life from Safety Risk",
            RuleText.Of(new RuleViolation(EnvelopeRules.E4, "no sign of life from safety-risk since T+00:01:00, so its risk levels cannot be trusted")));
    }
}
