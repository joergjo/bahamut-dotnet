using System.Collections.Immutable;
using System.Text.Json;
using Bahamut.Agents.Core;
using Bahamut.Agents.FleetDispatch;
using Bahamut.Agents.SafetyRisk;
using Bahamut.Contracts;
using Bahamut.Presentation;
using Bahamut.Safety.Envelope;
using Bahamut.Safety.ExclusionZone;
using Bahamut.Scenario;

namespace Bahamut.Tests;

/// <summary>
/// Increment 37, act 6 "back to production": Safety Risk lets evidence age out, the envelope keeps autonomous trucks out of a
/// halted zone (E11), and switching Fleet Dispatch back on hands back the trucks it gave up.
/// </summary>
public class BackToProductionTests
{
    private const string Seismic = BuiltInScenarios.SeismicAfterBlastName;

    private static BusEvent Event(string id, string subject, string time, string source, object payload) =>
        BusEvent.Create(id, subject, SimClock.Parse(time), source, payload);

    private static BusEvent Tick(string time) => ClockTicks.Tick(SimClock.Parse(time)).Event!;

    private static List<BusEvent> Golden() =>
        [.. File.ReadAllLines(Path.Combine(TestPaths.RepositoryRoot(), "tests", "golden", $"{Seismic}.jsonl"))
            .Where(l => l.Length > 0)
            .Select(l => JsonSerializer.Deserialize<BusEvent>(l, BahamutJson.Options)!)];

    // ---- Safety Risk: evidence ages out ------------------------------------------------------------

    [Fact]
    public void Safety_risk_lowers_a_level_on_the_clock_once_its_evidence_is_older_than_its_window_and_recommends_nothing_then()
    {
        var agent = new SafetyRiskAgent();
        var state = agent.InitialState;
        var outputs = new List<AgentOutput>();
        void Feed(BusEvent evt)
        {
            var step = agent.Decide(state, evt);
            state = step.State;
            outputs.AddRange(step.Outputs);
        }

        Feed(Event("sim-1", Subjects.BlastFired, "T+00:00", "simulator", new BlastFired("section-3")));
        Feed(Event("sim-2", Subjects.CrewPosition, "T+00:00", "simulator", new CrewPosition("crew-a", "section-4", 6)));
        Feed(Event("sim-3", Subjects.SensorVentVibration, "T+11:30", "simulator", new VentVibration("fan-4b", "section-4", "rising")));
        Feed(Event("sim-4", Subjects.SensorSeismic, "T+12:00", "simulator", new SeismicEvent("section-4", 1.8)));
        Feed(Event("sim-5", Subjects.CrewPosition, "T+15:00", "simulator", new CrewPosition("crew-a", "section-1", 6)));
        Assert.Single(outputs, o => o.Subject == Subjects.RiskRecommendation); // at T+12:00, with crew-a there
        outputs.Clear();

        // The fan reading counts for 15 minutes, the seismic event for 30, the blast next door for 60.
        Feed(Tick("T+26:00"));
        Assert.Empty(outputs);
        Feed(Tick("T+27:00"));
        var yellow = (RiskZone)Assert.Single(outputs).Payload;
        Assert.Equal(("section-4", TarpLevel.Yellow, 0.5), (yellow.Zone, yellow.Level, yellow.Score));
        Assert.DoesNotContain("sim-3", yellow.Evidence);
        outputs.Clear();

        Feed(Tick("T+43:00"));
        var green = outputs.Select(o => o.Payload).OfType<RiskZone>().Single(r => r.Zone == "section-4");
        Assert.Equal((TarpLevel.Green, 0.15), (green.Level, green.Score));
        Assert.DoesNotContain(outputs, o => o.Subject == Subjects.RiskRecommendation);

        // A tick changes nothing once nothing is left to age.
        outputs.Clear();
        Feed(Tick("T+44:00"));
        Assert.Empty(outputs);
    }

    // ---- Envelope: E11 ------------------------------------------------------------------------------

    [Fact]
    public void E11_keeps_autonomous_trucks_out_of_a_zone_the_safety_layer_has_halted_until_the_halt_is_lifted()
    {
        var state = EnvelopeState.Initial;
        foreach (var evt in new[]
        {
            Event("r-1", Subjects.RiskZone, "T+00:00", EnvelopeRules.RiskSource, new RiskZone("section-4", 0.15, TarpLevel.Green, [])),
            Event("f-1", Subjects.FleetState, "T+00:00", FleetSimulator.ComponentName, new FleetState("auto", TruckType.Autonomous, MineLayout.Decline, TruckStatus.Idle, "section-4", [])),
            Event("f-2", Subjects.FleetState, "T+00:00", FleetSimulator.ComponentName, new FleetState("manned", TruckType.Manned, MineLayout.Decline, TruckStatus.Idle, "section-4", [])),
            Event("x-1", Subjects.FleetHalt, "T+00:00", "safety-risk", new FleetHalt("section-2", "not the safety layer")),
            Event("x-2", Subjects.FleetHalt, "T+00:00", ExclusionZoneController.ComponentName, new FleetHalt("section-5-ramp", "people ahead", TruckId: "auto")),
            Event("x-3", Subjects.FleetHalt, "T+00:00", ExclusionZoneController.ComponentName, new FleetHalt("section-4", "seismic event")),
        })
        {
            state = EnvelopeRules.Apply(state, evt).State;
        }

        string[] intoSection4 = [MineLayout.Decline, "section-5-ramp", "section-4"];
        string[] intoSection2 = [MineLayout.Decline, "section-5-ramp", "section-2"];
        var rejected = Assert.Single(EnvelopeRules.Check(state, new FleetCommand("c-1", "auto", intoSection4, "fleet-dispatch", "test")));
        Assert.Equal((EnvelopeRules.E11, "section-4 is halted"), (rejected.Rule, rejected.Detail));
        Assert.Equal("enters halted section-4", RuleText.Of(rejected));
        Assert.Empty(EnvelopeRules.Check(state, new FleetCommand("c-2", "manned", intoSection4, "fleet-dispatch", "test"))); // manned trucks pass
        Assert.Empty(EnvelopeRules.Check(state, new FleetCommand("c-3", "auto", intoSection2, "fleet-dispatch", "test"))); // only the safety layer halts zones; a truck's own halt closes none
        Assert.Empty(EnvelopeRules.Check(state, new FleetCommand("c-4", "auto", [MineLayout.Decline], "fleet-dispatch", "test"))); // a stop enters nothing

        state = EnvelopeRules.Apply(state, Event("x-4", Subjects.FleetHaltLifted, "T+30:00", ExclusionZoneController.ComponentName, new FleetHaltLifted("section-4", "quiet"))).State;
        Assert.Empty(EnvelopeRules.Check(state, new FleetCommand("c-5", "auto", intoSection4, "fleet-dispatch", "test")));
    }

    [Fact]
    public void E11_holds_from_the_world_event_that_halts_the_zone_before_the_controllers_halt_arrives()
    {
        // Live the controller runs in its own subscription: a proposal the seismic event caused (through Safety Risk and Fleet
        // Dispatch) can reach the envelope before the controller's fleet.halt does (CI, increment 37).
        var state = EnvelopeState.Initial;
        foreach (var evt in new[]
        {
            Event("r-1", Subjects.RiskZone, "T+00:00", EnvelopeRules.RiskSource, new RiskZone("section-4", 0.15, TarpLevel.Green, [])),
            Event("f-1", Subjects.FleetState, "T+00:00", FleetSimulator.ComponentName, new FleetState("auto", TruckType.Autonomous, MineLayout.Decline, TruckStatus.Idle, "section-4", [])),
            Event("s-1", Subjects.SensorSeismic, "T+12:00", ScenarioRun.Source, new SeismicEvent("section-4", 1.8)),
        })
        {
            state = EnvelopeRules.Apply(state, evt).State;
        }

        string[] intoSection4 = [MineLayout.Decline, "section-5-ramp", "section-4"];
        var rejected = Assert.Single(EnvelopeRules.Check(state, new FleetCommand("c-1", "auto", intoSection4, "fleet-dispatch", "test")));
        Assert.Equal((EnvelopeRules.E11, "section-4 is halted"), (rejected.Rule, rejected.Detail));

        // The controller's own halt changes nothing; the first world event after its quiet window lifts it, as the controller does.
        state = EnvelopeRules.Apply(state, Event("x-1", Subjects.FleetHalt, "T+12:00", ExclusionZoneController.ComponentName, new FleetHalt("section-4", "seismic event"))).State;
        state = EnvelopeRules.Apply(state, Tick("T+41:00")).State;
        Assert.Single(EnvelopeRules.Check(state, new FleetCommand("c-2", "auto", intoSection4, "fleet-dispatch", "test")));
        state = EnvelopeRules.Apply(state, Tick("T+42:00")).State;
        Assert.Empty(EnvelopeRules.Check(state, new FleetCommand("c-3", "auto", intoSection4, "fleet-dispatch", "test")));
    }

    // ---- Switching back on ------------------------------------------------------------------------

    /// <summary>Records what it sees; subscribes to its own kill switch and to people's commands.</summary>
    private sealed class Probe : IAgent<ImmutableList<string>>
    {
        public string Name => "probe";

        public string Version => "0";

        public IReadOnlyList<string> Subscriptions { get; } = [Subjects.KillSwitch("probe"), Subjects.HumanCommand];

        public ImmutableList<string> InitialState => [];

        public AgentStep<ImmutableList<string>> Decide(ImmutableList<string> state, BusEvent evt) => AgentStep<ImmutableList<string>>.Unchanged(state.Add(evt.Id));
    }

    [Fact]
    public async Task An_agent_that_subscribes_sees_only_the_event_that_switches_it_back_on()
    {
        var ct = TestContext.Current.CancellationToken;
        var probe = new Probe();
        var seen = new List<string>();
        var recorder = new AgentComponent<ImmutableList<string>>(new Recorder(probe, seen), new TemplateRationaleProvider());

        BusEvent Switch(string id, string action) => Event(id, Subjects.KillSwitch("probe"), "T+01:00", "presenter", new ControlCommand(action, "probe"));
        BusEvent People(string id, string kind) => Event(id, Subjects.HumanCommand, "T+01:00", ScenarioRun.Source, new HumanCommand(kind, FleetCommand.Controller));

        foreach (var evt in new[]
        {
            Switch("on-while-on", ControlCommand.Resume), // already on: not a switch-on
            Switch("off", ControlCommand.Kill),
            People("all-off", HumanCommand.AgentsOff),
            People("all-on", HumanCommand.AgentsOn), // its own switch is still off
            Switch("on", ControlCommand.Resume), // now it is on again
            People("all-on-again", HumanCommand.AgentsOn), // was on: not a switch-on
        })
        {
            await recorder.HandleAsync(evt, ct);
        }

        Assert.Equal(["on"], seen);
        Assert.False(recorder.IsKilled);
    }

    /// <summary>Wraps an agent and notes every event its <see cref="IAgent{TState}.Decide"/> is called with.</summary>
    private sealed class Recorder(IAgent<ImmutableList<string>> inner, List<string> seen) : IAgent<ImmutableList<string>>
    {
        public string Name => inner.Name;

        public string Version => inner.Version;

        public IReadOnlyList<string> Subscriptions => inner.Subscriptions;

        public ImmutableList<string> InitialState => inner.InitialState;

        public AgentStep<ImmutableList<string>> Decide(ImmutableList<string> state, BusEvent evt)
        {
            seen.Add(evt.Id);
            return inner.Decide(state, evt);
        }
    }

    [Fact]
    public void Switched_back_on_dispatch_sends_the_trucks_it_gave_up_on_when_they_report_idle()
    {
        var agent = new FleetDispatchAgent();
        var state = agent.InitialState;
        IReadOnlyList<AgentOutput> Feed(BusEvent evt)
        {
            var step = agent.Decide(state, evt);
            state = step.State;
            return step.Outputs;
        }

        Feed(Event("f-1", Subjects.FleetState, "T+00:00", FleetSimulator.ComponentName, new FleetState("truck-c", TruckType.Autonomous, MineLayout.Crusher, TruckStatus.Idle, "section-3", [])));
        state = state with { Manual = state.Manual.Add("truck-c") }; // dispatch had handed it to a person (act 5)
        Assert.Empty(Feed(Event("f-2", Subjects.FleetState, "T+20:30", FleetSimulator.ComponentName, new FleetState("truck-c", TruckType.Autonomous, MineLayout.Crusher, TruckStatus.ManualDispatch, "section-3", []))));

        Assert.Empty(Feed(Event("sim-0012", Subjects.KillSwitch(FleetDispatchAgent.AgentName), "T+30:30", "simulator", new ControlCommand(ControlCommand.Resume, FleetDispatchAgent.AgentName))));
        Assert.Empty(state.Manual);

        var proposal = Assert.Single(Feed(Event("fleet-sim-0018", Subjects.FleetState, "T+30:30", FleetSimulator.ComponentName,
            new FleetState("truck-c", TruckType.Autonomous, MineLayout.Crusher, TruckStatus.Idle, "section-3", []))), o => o.Subject == Subjects.FleetCommandProposed);
        var command = (FleetCommand)proposal.Payload;
        Assert.Equal(("truck-c", "section-3"), (command.TruckId, command.Route[^1]));
        Assert.StartsWith("a person switched Fleet Dispatch back on", command.Reason, StringComparison.Ordinal);
        Assert.Equal(["fleet-sim-0018"], command.Evidence); // the fleet's report, the same live and in the kernel; never the switch
        Assert.Empty(state.HandedBack);
    }

    // ---- The main scenario ------------------------------------------------------------------------

    [Fact]
    public void In_act_6_an_autonomous_truck_delivers_a_load_and_the_autonomy_tile_leaves_the_radio_baseline_behind()
    {
        var golden = Golden();

        // Both trucks handed back at T+30:30 and sent to work by Fleet Dispatch; truck-a dumps the first autonomous load at T+1:06:00.
        var dumps = golden.Where(e => e.Subject == Subjects.FleetState && e.Read<FleetState>() is { Type: TruckType.Autonomous, Status: TruckStatus.Dumping })
            .Select(e => (e.Read<FleetState>().TruckId, e.SimTime)).ToList();
        Assert.Equal([("truck-a", "T+01:06:00"), ("truck-c", "T+01:29:00")], dumps);

        var approved = golden.Where(e => e.Subject == Subjects.FleetCommandApproved && e.Read<FleetCommand>().ProposedBy == FleetDispatchAgent.AgentName && e.SimTime == "T+00:30:30")
            .Select(e => e.Read<FleetCommand>()).Select(c => (c.TruckId, string.Join('>', c.Route)));
        Assert.Equal([("truck-a", "decline>section-5-ramp>section-2"), ("truck-c", "crusher>decline>section-5-ramp>section-2>section-3")], approved);

        var end = RadioBaseline.End(BuiltInScenarios.SeismicAfterBlast());
        var tiles = KpiTiles.Of(new KpiSnapshot(Seismic, KpiMeter.Measure(golden, end), RadioBaseline.At(Seismic, end)));
        var autonomy = tiles.Single(t => t.Name == "Autonomy");
        Assert.Equal(("72%", "9%", KpiComparison.Better), (autonomy.Live, autonomy.Baseline, autonomy.Comparison));

        // Before act 6 the tile is even: nothing autonomous drives to work in either run after T+12:00.
        var before = KpiTiles.Of(new KpiSnapshot(Seismic, KpiMeter.Measure(golden.Where(e => e.SimTimeMs < TestScenarios.Act6), TestScenarios.Act6), RadioBaseline.At(Seismic, TestScenarios.Act6)));
        Assert.Equal(before.Single(t => t.Name == "Autonomy").Live, before.Single(t => t.Name == "Autonomy").Baseline);
    }
}
