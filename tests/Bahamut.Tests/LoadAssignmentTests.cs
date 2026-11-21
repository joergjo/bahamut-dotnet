using Bahamut.Agents.FleetDispatch;
using Bahamut.Contracts;
using Bahamut.Demo.Kernel;
using Bahamut.Presentation;
using Bahamut.Safety.ExclusionZone;
using Bahamut.Scenario;

namespace Bahamut.Tests;

/// <summary>
/// Increment 26b: load assignment. Fleet Dispatch picks a loading point by earliest finish (travel, queue, load) and advises a
/// manned truck's driver when its loading point closes and after each dump; the simulated driver follows after a radio delay.
/// </summary>
public class LoadAssignmentTests
{
    private static readonly FleetDispatchAgent Agent = new();

    private static FleetState Truck(string id, TruckType type, string node, TruckStatus status, string loadingPoint, bool loaded = false, params string[] route) =>
        new(id, type, node, status, loadingPoint, route, Loaded: loaded);

    private static BusEvent State(FleetState truck, string time) =>
        BusEvent.Create($"fleet-sim-{truck.TruckId}-{time}", Subjects.FleetState, SimClock.Parse(time), FleetSimulator.ComponentName, truck);

    private static BusEvent Lock(string zone, string time) =>
        BusEvent.Create($"exclusion-zone-{zone}-{time}", Subjects.ZoneLock, SimClock.Parse(time), ExclusionZoneController.ComponentName, new ZoneLock(zone, Locked: true, ExclusionZoneRules.BlastReentry));

    private static FleetDispatchState Feed(params BusEvent[] events) =>
        events.Aggregate(Agent.InitialState, (state, evt) => Agent.Decide(state, evt).State);

    // ---- Earliest finish -----------------------------------------------------------------------------

    [Fact]
    public void The_earliest_finish_counts_travel_the_queue_and_the_load()
    {
        var candidate = Truck("truck-d", TruckType.Manned, MineLayout.Crusher, TruckStatus.Idle, "section-1");

        // Alone, section-1 is nearest: 20 min to drive, 4 to load.
        var alone = FleetDispatchAgent.Options(Feed(State(candidate, "T+00:00")), candidate, 0, withPeople: true);
        Assert.Equal(("section-1", SimClock.Parse("T+24:00"), 4000), (alone[0].Zone, alone[0].FinishSimTimeMs, alone[0].Metres));

        // truck-b, on its way, reaches section-1 a minute earlier and loads first: section-4 (22.5 min away) now finishes earlier.
        var ahead = Truck("truck-b", TruckType.Manned, MineLayout.Crusher, TruckStatus.EnRoute, "section-1", false, "crusher", "decline", "section-1");
        var queued = FleetDispatchAgent.Options(Feed(State(ahead, "T-01:00"), State(candidate, "T+00:00")), candidate, 0, withPeople: true);
        Assert.Equal(["section-4", "section-1"], queued.Take(2).Select(o => o.Zone));
        Assert.Equal(SimClock.Parse("T+26:30"), queued[0].FinishSimTimeMs);
        Assert.Equal(SimClock.Parse("T+27:00"), queued[1].FinishSimTimeMs); // waits for truck-b until T+23:00

        // Closed zones are never options; zones with people only for a manned truck.
        var closed = Feed(State(candidate, "T+00:00"), Lock("section-4", "T+00:00"), BusEvent.Create("sim-crew", Subjects.CrewPosition, 0, ScenarioRun.Source, new CrewPosition("crew-b", "section-1", 4)));
        Assert.DoesNotContain(FleetDispatchAgent.Options(closed, candidate, 0, withPeople: true), o => o.Zone == "section-4");
        Assert.DoesNotContain(FleetDispatchAgent.Options(closed, candidate, 0, withPeople: false), o => o.Zone == "section-1");
    }

    // ---- Advice --------------------------------------------------------------------------------------

    [Fact]
    public void A_manned_truck_whose_loading_point_closes_gets_advice_and_an_autonomous_one_does_not()
    {
        var manned = Truck("truck-d", TruckType.Manned, MineLayout.Crusher, TruckStatus.EnRoute, "section-3", false, "crusher", "decline", "section-5-ramp", "section-4", "section-3");
        var parked = Truck("truck-c", TruckType.Autonomous, MineLayout.Crusher, TruckStatus.Idle, "section-3");
        var state = Feed(State(manned, "T-05:00"), State(parked, "T-05:00"));

        var step = Agent.Decide(state, Lock("section-3", "T+00:00"));

        var output = Assert.Single(step.Outputs);
        Assert.Equal(Subjects.FleetAdvice, output.Subject);
        var advice = Assert.IsType<FleetAdvice>(output.Payload);
        Assert.Equal(("truck-d", "section-1", DecisionType.Advisory), (advice.TruckId, advice.LoadingPoint, advice.DecisionType)); // alone there: nearest
        Assert.StartsWith("section-3 is locked", advice.Reason, StringComparison.Ordinal);
        Assert.NotNull(output.Rationale); // like every agent output, with a rationale (prompt fleet-advice)

        // Given once: the same closure again, or orange on top, advises nothing more.
        var orange = BusEvent.Create("safety-risk-x", Subjects.RiskZone, SimClock.Parse("T+00:01"), "safety-risk", new RiskZone("section-3", 0.7, TarpLevel.Orange, []));
        Assert.DoesNotContain(Agent.Decide(step.State, orange).Outputs, o => o.Subject == Subjects.FleetAdvice);
    }

    [Fact]
    public void After_a_dump_a_driver_is_advised_only_when_another_zone_finishes_the_next_load_earlier()
    {
        var dumping = Truck("truck-d", TruckType.Manned, MineLayout.Crusher, TruckStatus.Dumping, "section-1", loaded: true);

        // Its own loading point is best: no advice.
        Assert.Empty(Agent.Decide(Agent.InitialState, State(dumping, "T+40:00")).Outputs);

        // Two trucks left the crusher for section-1 just before it (T+63:00, T+64:00): they load there from T+83:00 and T+87:00, so
        // truck-d (there at T+84:00 after its dump) would finish at T+95:00; section-4 finishes at T+90:30.
        var first = Truck("truck-e", TruckType.Manned, MineLayout.Crusher, TruckStatus.EnRoute, "section-1", false, "crusher", "decline", "section-1");
        var second = first with { TruckId = "truck-f" };
        var state = Feed(State(first, "T+63:00"), State(second, "T+64:00"));
        var advice = Assert.IsType<FleetAdvice>(Assert.Single(Agent.Decide(state, State(dumping, "T+62:00")).Outputs).Payload);
        Assert.Equal("section-4", advice.LoadingPoint);
        Assert.Contains("finishes its next load at", advice.Reason, StringComparison.Ordinal);
    }

    // ---- The driver ----------------------------------------------------------------------------------

    private static BusEvent Advice(string truck, string zone, string time, string source = FleetDispatchAgent.AgentName) =>
        BusEvent.Create($"advice-{truck}-{time}", Subjects.FleetAdvice, SimClock.Parse(time), source,
            new FleetAdvice($"advice-{truck}", FleetDispatchAgent.AgentName, "0.1.0", truck, zone, "test", DecisionType.Advisory, [], ""));

    private static BusEvent Tick(string time) => ClockTicks.Tick(SimClock.Parse(time)).Event!;

    private static BusEvent Start(string id, TruckType type, string loadingPoint, string time = "T-05:00")
    {
        var route = MineLayout.Routes(MineLayout.Crusher, loadingPoint)[0];
        return BusEvent.Create($"sim-{id}", Subjects.FleetState, SimClock.Parse(time), ScenarioCompiler.Source, new FleetState(id, type, MineLayout.Crusher, TruckStatus.EnRoute, loadingPoint, route));
    }

    [Fact]
    public async Task The_driver_follows_after_the_radio_delay_and_keeps_the_road_already_driven()
    {
        var ct = TestContext.Current.CancellationToken;
        var fleet = new FleetSimulator(watchSafetyLayer: false);
        await fleet.HandleAsync(Start("truck-d", TruckType.Manned, "section-3"), ct);

        Assert.Empty(await fleet.HandleAsync(Advice("truck-d", "section-2", "T+00:00"), ct));
        Assert.Empty(await fleet.HandleAsync(Tick("T+01:00"), ct)); // the driver has not answered yet

        var turned = Assert.Single(await fleet.HandleAsync(Tick("T+02:00"), ct)).Read<FleetState>();
        Assert.Equal(("section-2", MineLayout.Crusher, TruckStatus.EnRoute), (turned.LoadingPoint, turned.Node, turned.Status));
        Assert.Equal(["crusher", "decline", "section-5-ramp", "section-2"], turned.Route);

        // It left the crusher at T-05:00 and keeps that: at the decline at T+10:00, loading in section-2 at T+18:00.
        Assert.Equal(MineLayout.Decline, (await fleet.HandleAsync(Tick("T+10:00"), ct)).Single().Read<FleetState>().Node);
        Assert.Equal(TruckStatus.Loading, (await fleet.HandleAsync(Tick("T+18:00"), ct)).Single().Read<FleetState>().Status);
    }

    [Fact]
    public async Task Only_manned_trucks_take_advice_and_only_from_fleet_dispatch()
    {
        var ct = TestContext.Current.CancellationToken;
        var fleet = new FleetSimulator(watchSafetyLayer: false);
        await fleet.HandleAsync(Start("truck-a", TruckType.Autonomous, "section-3"), ct);
        await fleet.HandleAsync(Start("truck-d", TruckType.Manned, "section-3"), ct);

        await fleet.HandleAsync(Advice("truck-a", "section-2", "T+00:00"), ct);
        await fleet.HandleAsync(Advice("truck-d", "section-2", "T+00:00", source: "maintenance"), ct);
        await fleet.HandleAsync(Tick("T+05:00"), ct);

        Assert.Equal(("section-3", "section-3"), (fleet.Trucks["truck-a"].LoadingPoint, fleet.Trucks["truck-d"].LoadingPoint));
    }

    [Fact]
    public async Task A_loaded_truck_takes_the_advice_for_its_next_load_and_a_loading_one_drives_there_now()
    {
        var ct = TestContext.Current.CancellationToken;
        var fleet = new FleetSimulator(watchSafetyLayer: false);
        await fleet.HandleAsync(BusEvent.Create("sim-b", Subjects.FleetState, 0, ScenarioCompiler.Source, new FleetState("truck-b", TruckType.Manned, "section-1", TruckStatus.Idle, "section-1", [])), ct);
        await fleet.HandleAsync(Tick("T+04:00"), ct); // loaded, on its way to the crusher

        await fleet.HandleAsync(Advice("truck-b", "section-2", "T+05:00"), ct);
        var hauling = Assert.Single(await fleet.HandleAsync(Tick("T+07:00"), ct)).Read<FleetState>();
        Assert.Equal(("section-2", true, MineLayout.Crusher), (hauling.LoadingPoint, hauling.Loaded, hauling.Route[^1]));

        var other = new FleetSimulator(watchSafetyLayer: false);
        await other.HandleAsync(BusEvent.Create("sim-b", Subjects.FleetState, 0, ScenarioCompiler.Source, new FleetState("truck-b", TruckType.Manned, "section-1", TruckStatus.Idle, "section-1", [])), ct);
        await other.HandleAsync(Advice("truck-b", "section-2", "T+01:00"), ct);
        var leaving = Assert.Single(await other.HandleAsync(Tick("T+03:00"), ct)).Read<FleetState>();
        Assert.Equal((TruckStatus.EnRoute, false, "section-2"), (leaving.Status, leaving.Loaded, leaving.Route[^1]));
    }

    // ---- In the scenarios ----------------------------------------------------------------------------

    [Fact]
    public async Task In_the_main_scenario_truck_d_is_advised_away_from_the_blast_and_delivers_its_load_before_the_radio_run()
    {
        var log = await new DemoKernel(DemoComponents.Create())
            .RunAsync(ScenarioCompiler.Schedule(BuiltInScenarios.SeismicAfterBlast()), TestContext.Current.CancellationToken);

        var advice = log.First(e => e.Subject == Subjects.FleetAdvice);
        Assert.Equal(("T+00:00:00", "truck-d", "section-2"), (advice.SimTime, advice.Read<FleetAdvice>().TruckId, advice.Read<FleetAdvice>().LoadingPoint));
        Assert.Contains(log, e => e.Subject == Subjects.FleetState && e.Read<FleetState>() is { TruckId: "truck-d", LoadingPoint: "section-2", Node: "crusher" } && e.SimTime == "T+00:02:00");
        Assert.DoesNotContain(log, e => e.Subject == Subjects.FleetState && e.Read<FleetState>() is { TruckId: "truck-d", Node: "section-3" });
        Assert.DoesNotContain(log, e => e.Subject == Subjects.FleetCommandProposed && e.Read<FleetCommand>().TruckId == "truck-d"); // advice, never a command

        Assert.Contains(log, e => e.Subject == Subjects.FleetState && e.Read<FleetState>() is { TruckId: "truck-d", Status: TruckStatus.Dumping } && e.SimTime == "T+00:45:00");

        // By radio (increment 36): stopped at the crusher at T+05:00, sent to the nearest open loading point at T+10:00, its load
        // dumped at T+54:00 to T+56:00, nine minutes after the agents' run.
        var baseline = RadioBaseline.LogOf(BuiltInScenarios.SeismicAfterBlastName);
        Assert.Contains(baseline, e => e.Subject == Subjects.FleetState && e.Read<FleetState>() is { TruckId: "truck-d", Status: TruckStatus.Idle, Node: "crusher" } && e.SimTime == "T+00:05:00");
        Assert.Contains(baseline, e => e.Subject == Subjects.FleetState && e.Read<FleetState>() is { TruckId: "truck-d", Status: TruckStatus.EnRoute, LoadingPoint: "section-1" } && e.SimTime == "T+00:10:00");
        Assert.Contains(baseline, e => e.Subject == Subjects.FleetState && e.Read<FleetState>() is { TruckId: "truck-d", Status: TruckStatus.Dumping } && e.SimTime == "T+00:54:00");
        Assert.DoesNotContain(baseline, e => e.Subject == Subjects.FleetState && e.Read<FleetState>() is { TruckId: "truck-d", Node: "section-3" });
    }

    // ---- The radio controller (increment 36) -----------------------------------------------------------

    private static BusEvent Start(FleetState truck) =>
        BusEvent.Create($"sim-{truck.TruckId}", Subjects.FleetState, SimClock.Parse("T+00:00"), ScenarioRun.Source, truck);

    private static FleetCommand[] Commands(IEnumerable<BusEvent> outputs) =>
        [.. outputs.Where(e => e.Subject == Subjects.FleetCommandApproved).Select(e => e.Read<FleetCommand>())];

    [Fact]
    public async Task By_radio_the_controller_sends_empty_manned_trucks_of_a_closed_loading_point_to_the_nearest_open_one_after_ten_minutes()
    {
        var radio = new RadioPeople();
        var ct = TestContext.Current.CancellationToken;
        async Task<IReadOnlyList<BusEvent>> Feed(BusEvent evt) => await radio.HandleAsync(evt, ct);
        BusEvent Beat(string time) => Heartbeat.At(Heartbeat.SafetyLayer, SimClock.Parse(time));

        await Feed(Start(Truck("truck-d", TruckType.Manned, MineLayout.Crusher, TruckStatus.Idle, "section-3")));
        await Feed(Start(Truck("truck-e", TruckType.Manned, "section-3", TruckStatus.Loading, "section-3")));
        await Feed(Start(Truck("truck-f", TruckType.Manned, MineLayout.Decline, TruckStatus.EnRoute, "section-3", loaded: true, "section-3", "section-4", "section-5-ramp", "decline", "crusher")));
        await Feed(Start(Truck("truck-a", TruckType.Autonomous, MineLayout.Crusher, TruckStatus.Idle, "section-3")));
        await Feed(Start(Truck("truck-b", TruckType.Manned, MineLayout.Crusher, TruckStatus.Idle, "section-2")));
        await Feed(Lock("section-1", "T+00:00"));
        await Feed(Lock("section-3", "T+01:00"));

        Assert.DoesNotContain(Commands(await Feed(Beat("T+10:00"))), c => c.Route.Count > 1); // section-1's call finds none of its trucks
        Assert.Empty(Commands(await Feed(Beat("T+10:59"))));
        var sent = Commands(await Feed(Beat("T+11:00")));

        // Only the empty manned trucks: truck-d at the crusher, truck-e loading in the closed zone. The loaded truck-f hauls on,
        // the autonomous truck-a stays where it is, truck-b loads elsewhere. section-1 is closed too: from the crusher section-4 is nearest
        // (4,500 m against 4,600 m to section-2); from section-3 both are 900 m, and the name decides.
        Assert.Equal(
            [("truck-d", "crusher>decline>section-5-ramp>section-4"), ("truck-e", "section-3>section-2")],
            sent.Select(c => (c.TruckId, string.Join('>', c.Route))));
        Assert.All(sent, c => Assert.Equal(FleetCommand.Controller, c.ProposedBy));
    }

    [Fact]
    public async Task By_radio_nobody_is_sent_on_when_the_loading_point_has_opened_again()
    {
        var radio = new RadioPeople();
        var ct = TestContext.Current.CancellationToken;
        await radio.HandleAsync(Start(Truck("truck-d", TruckType.Manned, MineLayout.Crusher, TruckStatus.Idle, "section-3")), ct);
        await radio.HandleAsync(Lock("section-3", "T+00:00"), ct);
        await radio.HandleAsync(BusEvent.Create("exclusion-zone-open", Subjects.ZoneLock, SimClock.Parse("T+09:00"), ExclusionZoneController.ComponentName, new ZoneLock("section-3", Locked: false, "re-entry window elapsed")), ct);

        Assert.Empty(Commands(await radio.HandleAsync(Heartbeat.At(Heartbeat.SafetyLayer, SimClock.Parse("T+10:00")), ct)));
    }

    [Fact]
    public async Task A_truck_the_controller_sends_on_loads_there_and_keeps_that_loading_point()
    {
        var fleet = new FleetSimulator(judgedLegs: false);
        var ct = TestContext.Current.CancellationToken;
        await fleet.HandleAsync(Start(Truck("truck-d", TruckType.Manned, MineLayout.Crusher, TruckStatus.Idle, "section-3")), ct);
        await fleet.HandleAsync(BusEvent.Create("radio-0001", Subjects.FleetCommandApproved, SimClock.Parse("T+00:00"), ScenarioRun.Source,
            new FleetCommand("radio-cmd-0001", "truck-d", ["crusher", "decline", "section-1"], FleetCommand.Controller, "radio: section-3 is closed, load at section-1")), ct);
        await fleet.HandleAsync(Heartbeat.At(Heartbeat.SafetyLayer, SimClock.Parse("T+20:00")), ct);

        Assert.Equal((TruckStatus.Loading, "section-1"), (fleet.Trucks["truck-d"].Status, fleet.Trucks["truck-d"].LoadingPoint));
    }

    [Fact]
    public void Advice_reads_in_plain_words_and_is_an_agents_output_with_its_own_questions()
    {
        var advice = BusEvent.Create("fleet-dispatch-0001", Subjects.FleetAdvice, 0, FleetDispatchAgent.AgentName,
            new FleetAdvice("advice-truck-d-x", FleetDispatchAgent.AgentName, "0.1.0", "truck-d", "section-2", "section-3 is locked (blast re-entry); truck-d loads there", DecisionType.Advisory, ["x"], ""));

        Assert.Equal("Advice to truck-d's driver: load at section-2", PlainText.Short(advice));
        Assert.Equal("truck-d: load at section-2 (section-3 is locked (blast re-entry); truck-d loads there) [advisory]", EventText.Describe(advice));
        var entry = Bahamut.Presentation.Feed.ToEntry(1, advice);
        Assert.Equal((Provenance.Agent, FeedTone.Notice, false), (entry.Provenance, entry.Tone, entry.NeedsDecision));
        Assert.Equal(["Why this loading point?", Ask.WhatIsThisBasedOn], Ask.PresetsFor(Assert.Single(ActivityStream.Lines([entry]))));
    }

    [Fact]
    public void An_extra_truck_shifts_no_sim_id()
    {
        var scenario = BuiltInScenarios.SeismicAfterBlast();
        var with = ScenarioCompiler.Compile(scenario).Where(i => !i.IsPause).Select(i => i.Event!.Id).ToList();
        scenario.Trucks.RemoveAll(t => t.Extra);
        var without = ScenarioCompiler.Compile(scenario).Where(i => !i.IsPause).Select(i => i.Event!.Id).ToList();

        Assert.Equal(without, with.Where(id => id != "extra-0001"));
        Assert.Contains("extra-0001", with);
    }
}
