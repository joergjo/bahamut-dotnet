using Bahamut.Agents.FleetDispatch;
using Bahamut.Contracts;
using Bahamut.Demo.Kernel;
using Bahamut.Presentation;
using Bahamut.Safety.Envelope;
using Bahamut.Safety.ExclusionZone;
using Bahamut.Scenario;

namespace Bahamut.Tests;

/// <summary>
/// Increment 26a: the haul cycle. A truck loads at its loading point (4 min, one at a time), hauls to the crusher, dumps (2 min,
/// one at a time) and drives back. A manned truck's driver drives each leg; an autonomous truck's leg is a proposal the envelope
/// judges, and Fleet Dispatch takes over a rejected leg. The radio baseline has no envelope, so its fleet drives the legs itself.
/// </summary>
public class HaulCycleTests
{
    private static readonly string[] Section1ToCrusher = ["section-1", "decline", "crusher"];

    private static BusEvent Start(string id, TruckType type, string node, string loadingPoint, string time = "T+00:00") =>
        BusEvent.Create($"sim-{id}", Subjects.FleetState, SimClock.Parse(time), ScenarioCompiler.Source, new FleetState(id, type, node, TruckStatus.Idle, loadingPoint, []));

    private static BusEvent Tick(string time) => ClockTicks.Tick(SimClock.Parse(time)).Event!;

    private static BusEvent Safety(string subject, string time, object payload, string source = SafetyEnvelope.ComponentName) =>
        BusEvent.Create($"{source}-{subject}-{time}", subject, SimClock.Parse(time), source, payload);

    private static async Task<IReadOnlyList<BusEvent>> Play(FleetSimulator fleet, params BusEvent[] events)
    {
        var all = new List<BusEvent>();
        foreach (var evt in events)
        {
            all.AddRange(await fleet.HandleAsync(evt, TestContext.Current.CancellationToken));
        }

        return all;
    }

    private static string Line(BusEvent e)
    {
        if (e.Subject == Subjects.FleetState)
        {
            var s = e.Read<FleetState>();
            return $"{e.SimTime} {s.TruckId} {s.Status} {s.Node}{(s.Loaded ? " loaded" : "")}";
        }

        var c = e.Read<FleetCommand>();
        return $"{e.SimTime} {c.Id} {string.Join('>', c.Route)}";
    }

    // ---- The fleet -------------------------------------------------------------------------------------

    [Fact]
    public async Task A_manned_truck_loads_hauls_dumps_and_drives_back_on_its_own()
    {
        var fleet = new FleetSimulator(watchSafetyLayer: false);
        var log = await Play(fleet,
            Start("truck-b", TruckType.Manned, "section-1", "section-1"),
            Tick("T+04:00"), Tick("T+09:00"), Tick("T+24:00"), Tick("T+26:00"), Tick("T+41:00"), Tick("T+46:00"));

        Assert.Equal(
        [
            "T+00:00:00 truck-b Loading section-1",
            "T+00:04:00 truck-b EnRoute section-1 loaded",   // 4 min to load
            "T+00:09:00 truck-b EnRoute decline loaded",     // 1000 m at 200 m/min
            "T+00:24:00 truck-b Dumping crusher loaded",     // 3000 m
            "T+00:26:00 truck-b EnRoute crusher",            // 2 min to dump: the load is delivered
            "T+00:41:00 truck-b EnRoute decline",
            "T+00:46:00 truck-b Loading section-1",
        ], log.Select(Line));
        Assert.Equal(Section1ToCrusher, log[1].Read<FleetState>().Route);
        Assert.DoesNotContain(log, e => e.Subject == Subjects.FleetCommandProposed); // a driver needs no envelope
    }

    [Fact]
    public async Task One_truck_loads_at_a_time_and_the_next_one_waits_its_turn()
    {
        var fleet = new FleetSimulator(watchSafetyLayer: false);
        var log = await Play(fleet,
            Start("truck-b", TruckType.Manned, "section-1", "section-1"),
            Start("truck-d", TruckType.Manned, "section-1", "section-1"),
            Tick("T+04:00"), Tick("T+08:00"));

        Assert.Equal(
        [
            "T+00:00:00 truck-b Loading section-1",
            "T+00:00:00 truck-d Loading section-1", // waiting its turn: it loads from T+04:00
            "T+00:04:00 truck-b EnRoute section-1 loaded",
            "T+00:08:00 truck-d EnRoute section-1 loaded",
        ], log.Select(Line));
    }

    [Fact]
    public async Task An_autonomous_trucks_next_leg_is_a_proposal_and_it_waits_for_the_envelope()
    {
        var fleet = new FleetSimulator(watchSafetyLayer: false);
        var log = await Play(fleet, Start("truck-a", TruckType.Autonomous, "section-1", "section-1"), Tick("T+04:00"));

        Assert.Equal(["T+00:00:00 truck-a Loading section-1", "T+00:04:00 truck-a Idle section-1 loaded", "T+00:04:00 haul-cycle-0001 section-1>decline>crusher"], log.Select(Line));
        var leg = log[2].Read<FleetCommand>();
        Assert.Equal((HaulCycle.Proposer, FleetSimulator.ComponentName, "truck-a"), (leg.ProposedBy, log[2].Source, leg.TruckId));
        Assert.Null(leg.Rationale);

        // Nothing moves until the envelope approves it; then the truck hauls its load.
        Assert.Empty(await Play(fleet, Tick("T+10:00")));
        var moving = Assert.Single(await Play(fleet, Safety(Subjects.FleetCommandApproved, "T+10:00", leg))).Read<FleetState>();
        Assert.Equal((TruckStatus.EnRoute, true, "haul-cycle-0001"), (moving.Status, moving.Loaded, moving.CommandId));
    }

    [Fact]
    public async Task A_rejected_leg_leaves_the_truck_waiting_and_without_an_envelope_the_leg_is_driven_at_once()
    {
        var fleet = new FleetSimulator(watchSafetyLayer: false);
        await Play(fleet, Start("truck-a", TruckType.Autonomous, "section-1", "section-1"));
        var leg = (await Play(fleet, Tick("T+04:00"))).Single(e => e.Subject == Subjects.FleetCommandProposed).Read<FleetCommand>();
        Assert.Empty(await Play(fleet,
            Safety(Subjects.EnvelopeVerdict, "T+04:00", new EnvelopeVerdict(leg.Id, "truck-a", false, [new(EnvelopeRules.E1, "decline is locked")])),
            Tick("T+30:00")));
        Assert.Equal((TruckStatus.Idle, true), (fleet.Trucks["truck-a"].Status, fleet.Trucks["truck-a"].Loaded));

        var baseline = new FleetSimulator(watchSafetyLayer: false, judgedLegs: false);
        var log = await Play(baseline, Start("truck-a", TruckType.Autonomous, "section-1", "section-1"), Tick("T+04:00"));
        Assert.Equal(["T+00:00:00 truck-a Loading section-1", "T+00:04:00 truck-a EnRoute section-1 loaded"], log.Select(Line));
    }

    [Fact]
    public async Task People_own_a_truck_in_manual_dispatch_and_a_stop_ends_the_cycle_where_the_truck_stands()
    {
        var fleet = new FleetSimulator(watchSafetyLayer: false);
        await Play(fleet, Start("truck-a", TruckType.Autonomous, "section-1", "section-1"), Start("truck-b", TruckType.Manned, "section-1", "section-1"));

        // The dispatcher's kill switch: the loading autonomous truck stops; the manned one carries on.
        var kill = BusEvent.Create("sim-kill", Subjects.KillSwitch(FleetSimulator.Dispatcher), SimClock.Parse("T+01:00"), ScenarioCompiler.Source, new ControlCommand(ControlCommand.Kill, FleetSimulator.Dispatcher));
        var stopped = Assert.Single(await Play(fleet, kill)).Read<FleetState>();
        Assert.Equal(("truck-a", TruckStatus.ManualDispatch), (stopped.TruckId, stopped.Status));
        Assert.DoesNotContain(await Play(fleet, Tick("T+10:00")), e => e.Subject == Subjects.FleetCommandProposed);
        Assert.Equal(TruckStatus.ManualDispatch, fleet.Trucks["truck-a"].Status);

        // A stop command where the truck loads ends its cycle there: it does not start loading again.
        var other = new FleetSimulator(watchSafetyLayer: false);
        await Play(other, Start("truck-a", TruckType.Autonomous, "section-1", "section-1"));
        var stop = new FleetCommand("cmd-stop", "truck-a", ["section-1"], FleetCommand.Controller, "stop here");
        Assert.Equal(TruckStatus.Idle, Assert.Single(await Play(other, Safety(Subjects.FleetCommandApproved, "T+01:00", stop))).Read<FleetState>().Status);
        Assert.Empty(await Play(other, Tick("T+10:00")));
    }

    [Fact]
    public async Task A_halt_while_loading_stops_the_truck_and_after_the_lift_it_loads_again_from_the_start()
    {
        var fleet = new FleetSimulator(watchSafetyLayer: false);
        await Play(fleet, Start("truck-a", TruckType.Autonomous, "section-4", "section-4"));

        var halt = Safety(Subjects.FleetHalt, "T+02:00", new FleetHalt("section-4", "seismic event M1.8, threshold M1.5"), ExclusionZoneController.ComponentName);
        Assert.Equal(TruckStatus.Halted, Assert.Single(await Play(fleet, halt)).Read<FleetState>().Status);
        Assert.Empty(await Play(fleet, Tick("T+10:00"))); // halted: no load finishes, no leg is proposed

        var lift = Safety(Subjects.FleetHaltLifted, "T+32:00", new FleetHaltLifted("section-4", "quiet"), ExclusionZoneController.ComponentName);
        var loading = Assert.Single(await Play(fleet, lift)).Read<FleetState>();
        Assert.Equal((TruckStatus.Loading, false), (loading.Status, loading.Loaded));
        Assert.Contains(await Play(fleet, Tick("T+36:00")), e => e.Subject == Subjects.FleetCommandProposed);
    }

    // ---- The safety layer and dispatch --------------------------------------------------------------

    [Fact]
    public void The_envelope_judges_a_haul_cycle_leg_like_any_route()
    {
        var truck = new FleetState("truck-a", TruckType.Autonomous, "section-4", TruckStatus.Idle, "section-4", [], Loaded: true);
        var state = EnvelopeState.Initial with
        {
            RiskFeedSeen = true,
            Trucks = EnvelopeState.Initial.Trucks.SetItem("truck-a", truck),
            LockedZones = EnvelopeState.Initial.LockedZones.Add("section-5-ramp"),
        };
        var leg = new FleetCommand("haul-cycle-0001", "truck-a", HaulCycle.Leg("section-4", MineLayout.Crusher), HaulCycle.Proposer, "loaded");

        Assert.Equal(["section-4", "section-5-ramp", "decline", "crusher"], leg.Route);
        Assert.Equal([EnvelopeRules.E1], EnvelopeRules.Check(state, leg).Select(v => v.Rule));
        Assert.Empty(EnvelopeRules.Check(state with { LockedZones = state.LockedZones.Clear() }, leg));
        Assert.Equal([EnvelopeRules.E6], EnvelopeRules.Check(state with { AgentsOff = true }, leg).Select(v => v.Rule)); // all agents off: no autonomous leg
    }

    [Fact]
    public void Fleet_dispatch_takes_over_a_rejected_leg_with_the_other_routes_and_sends_loaded_trucks_to_the_crusher()
    {
        var agent = new FleetDispatchAgent();
        var loaded = new FleetState("truck-a", TruckType.Autonomous, "section-4", TruckStatus.Idle, "section-4", [], Loaded: true);
        var state = agent.Decide(agent.InitialState, BusEvent.Create("fleet-sim-0001", Subjects.FleetState, 0, FleetSimulator.ComponentName, loaded)).State;

        var rejected = BusEvent.Create("safety-envelope-0001", Subjects.EnvelopeVerdict, 0, SafetyEnvelope.ComponentName,
            new EnvelopeVerdict("haul-cycle-0001", "truck-a", false, [new(EnvelopeRules.E1, "section-5-ramp is locked")]));
        var step = agent.Decide(state, rejected);

        var proposal = Assert.Single(step.Outputs).Payload as FleetCommand;
        Assert.NotNull(proposal);
        Assert.Equal(MineLayout.Routes("section-4", MineLayout.Crusher)[1], proposal.Route); // the next fixed route: not the rejected one again
        Assert.Contains("haul-cycle leg to crusher", proposal.Reason, StringComparison.Ordinal);

        // An approved leg, or a rejected command dispatch does not know, needs nothing from it.
        var approved = BusEvent.Create("safety-envelope-0002", Subjects.EnvelopeVerdict, 0, SafetyEnvelope.ComponentName, new EnvelopeVerdict("haul-cycle-0002", "truck-a", true, []));
        Assert.Empty(agent.Decide(state, approved).Outputs);

        // A loaded truck whose halt is lifted is sent to the crusher, not to its loading point.
        var halted = agent.Decide(state, BusEvent.Create("fleet-sim-0002", Subjects.FleetState, 0, FleetSimulator.ComponentName, loaded with { Node = "decline", Status = TruckStatus.Halted })).State;
        var sent = Assert.Single(agent.Decide(halted, BusEvent.Create("fleet-sim-0003", Subjects.FleetState, 0, FleetSimulator.ComponentName, loaded with { Node = "decline" })).Outputs).Payload as FleetCommand;
        Assert.NotNull(sent);
        Assert.Equal(["decline", "crusher"], sent.Route);
    }

    // ---- On screen and in the scenarios -------------------------------------------------------------

    [Fact]
    public void An_approved_leg_draws_nothing_on_the_map_and_a_rejected_one_shows_like_any_rejected_route()
    {
        var map = new MineMap();
        var leg = new FleetCommand("haul-cycle-0001", "truck-a", ["section-4", "section-5-ramp", "decline", "crusher"], HaulCycle.Proposer, "loaded");
        map.Add(BusEvent.Create("fleet-sim-0001", Subjects.FleetCommandProposed, 0, FleetSimulator.ComponentName, leg));
        map.Add(BusEvent.Create("safety-envelope-0001", Subjects.EnvelopeVerdict, 0, SafetyEnvelope.ComponentName, new EnvelopeVerdict(leg.Id, "truck-a", true, [])));
        Assert.Empty(map.Snapshot.Proposals);

        var back = leg with { Id = "haul-cycle-0002", Route = ["crusher", "decline", "section-5-ramp", "section-4"] };
        map.Add(BusEvent.Create("fleet-sim-0002", Subjects.FleetCommandProposed, 0, FleetSimulator.ComponentName, back));
        map.Add(BusEvent.Create("safety-envelope-0002", Subjects.EnvelopeVerdict, 0, SafetyEnvelope.ComponentName,
            new EnvelopeVerdict(back.Id, "truck-a", false, [new(EnvelopeRules.E2, "section-4 is at orange")])));
        var shown = Assert.Single(map.Snapshot.Proposals);
        Assert.Equal(("haul-cycle-0002", RouteVerdict.Rejected), (shown.CommandId, shown.Verdict));
        Assert.Single(MapLayout.BadgePoints(map.Snapshot));
    }

    [Fact]
    public void Trucks_at_work_read_in_plain_words()
    {
        FleetState Truck(TruckStatus status, string node, bool loaded = false, params string[] route) =>
            new("truck-b", TruckType.Manned, node, status, "section-1", route, Loaded: loaded);
        string Short(FleetState s) => PlainText.Short(BusEvent.Create("fleet-sim-0001", Subjects.FleetState, 0, FleetSimulator.ComponentName, s));

        Assert.Equal("truck-b loading at section-1", Short(Truck(TruckStatus.Loading, "section-1")));
        Assert.Equal("truck-b at the decline, hauling a load to the crusher", Short(Truck(TruckStatus.EnRoute, "decline", true, Section1ToCrusher)));
        Assert.Equal("truck-b dumping at the crusher", Short(Truck(TruckStatus.Dumping, "crusher", true)));
        Assert.Equal(
            "truck-b (manned) at decline, en route section-1 > decline > crusher, loaded",
            EventText.Describe(BusEvent.Create("fleet-sim-0001", Subjects.FleetState, 0, FleetSimulator.ComponentName, Truck(TruckStatus.EnRoute, "decline", true, Section1ToCrusher))));
    }

    [Fact]
    public async Task In_the_methane_scenario_truck_a_hauls_its_load_on_two_approved_legs()
    {
        var log = await new DemoKernel(DemoComponents.Create())
            .RunAsync(ScenarioCompiler.Schedule(BuiltInScenarios.MethaneSection2()), TestContext.Current.CancellationToken);

        var legs = log.Where(e => e.Subject == Subjects.FleetCommandProposed && e.Read<FleetCommand>().ProposedBy == HaulCycle.Proposer).ToList();
        Assert.Equal(["T+00:39:00 haul-cycle-0001 section-4>section-5-ramp>decline>crusher", "T+01:04:00 haul-cycle-0002 crusher>decline>section-5-ramp>section-4"], legs.Select(Line));
        Assert.All(legs, l => Assert.True(log.Single(e => e.Subject == Subjects.EnvelopeVerdict && e.Read<EnvelopeVerdict>().CommandId == l.Read<FleetCommand>().Id).Read<EnvelopeVerdict>().Approved));
        Assert.DoesNotContain(log, e => e.Subject == Subjects.FleetCommandProposed && e.Read<FleetCommand>() is { TruckId: "truck-b" });
    }
}
