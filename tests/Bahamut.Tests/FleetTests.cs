using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Demo.Kernel;
using Bahamut.Safety.ExclusionZone;
using Bahamut.Scenario;
using Bahamut.Simulator;

namespace Bahamut.Tests;

public class FleetTests
{
    private const string Ramp = "section-5-ramp";

    // ---- Road graph ------------------------------------------------------------------------------

    [Fact]
    public void Roads_connect_known_nodes_once_and_every_node_is_reachable()
    {
        Assert.All(MineLayout.Roads, r =>
        {
            Assert.True(MineLayout.IsNode(r.A) && MineLayout.IsNode(r.B) && r.A != r.B && r.Metres > 0, r.ToString());
            Assert.Equal(r.Metres, MineLayout.RoadLength(r.B, r.A));
        });
        Assert.Equal(MineLayout.Roads.Count, MineLayout.Roads.Select(r => string.Join('|', new[] { r.A, r.B }.Order(StringComparer.Ordinal))).Distinct().Count());

        foreach (var from in MineLayout.Nodes)
        {
            foreach (var to in MineLayout.Nodes.Where(n => n != from))
            {
                Assert.NotEmpty(MineLayout.Routes(from, to));
            }
        }
    }

    [Fact]
    public void Routes_are_simple_valid_and_shortest_first()
    {
        foreach (var from in MineLayout.Nodes)
        {
            foreach (var to in MineLayout.Nodes.Where(n => n != from))
            {
                var routes = MineLayout.Routes(from, to);
                Assert.All(routes, r =>
                {
                    Assert.Equal(from, r[0]);
                    Assert.Equal(to, r[^1]);
                    Assert.Equal(r.Count, r.Distinct().Count());
                    Assert.NotNull(MineLayout.RouteLength(r));
                });
                Assert.Equal(routes.Select(r => MineLayout.RouteLength(r)).Order(), routes.Select(r => MineLayout.RouteLength(r)));
                Assert.Equal(routes.Count, routes.Select(r => string.Join('>', r)).Distinct().Count());
            }
        }

        Assert.Empty(MineLayout.Routes("section-1", "section-1"));
        Assert.Empty(MineLayout.Routes("section-1", "nowhere"));
    }

    [Fact]
    public void From_the_decline_to_section_2_the_ramp_is_shortest_and_section_1_is_next()
    {
        // Act 3 (increment 5) relies on this: the first proposal runs through the ramp, the second does not.
        var routes = MineLayout.Routes(MineLayout.Decline, "section-2");

        Assert.Equal([MineLayout.Decline, Ramp, "section-2"], routes[0]);
        Assert.Equal(1600, MineLayout.RouteLength(routes[0]));
        Assert.Equal([MineLayout.Decline, "section-1", "section-2"], routes[1]);
        Assert.Equal(1900, MineLayout.RouteLength(routes[1]));
    }

    [Fact]
    public void Road_graph_leaves_zone_adjacency_for_risk_unchanged()
    {
        Assert.Equal(["section-4"], MineLayout.Neighbours(Ramp));
        Assert.Equal(["section-3", Ramp], MineLayout.Neighbours("section-4"));
        Assert.False(MineLayout.IsKnown(MineLayout.Decline));
        Assert.False(MineLayout.IsKnown(MineLayout.Crusher));
    }

    // ---- Scenario: trucks ------------------------------------------------------------------------

    [Fact]
    public void Trucks_start_at_scenario_start_on_the_shortest_route_to_their_loading_point()
    {
        var states = ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast())
            .Where(i => i.Event?.Subject == Subjects.FleetState)
            .Select(i => (i.Event!.Id, i.SimTimeMs, State: i.Event.Read<FleetState>()))
            .ToList();

        Assert.Equal(["sim-0003", "sim-0004", "parked-0001", "extra-0001"], states.Select(s => s.Id));
        Assert.All(states, s => Assert.Equal(SimClock.Parse("T-05:00"), s.SimTimeMs));

        var a = states[0].State;
        Assert.Equal(("truck-a", TruckType.Autonomous, MineLayout.Crusher, TruckStatus.EnRoute, "section-4"), (a.TruckId, a.Type, a.Node, a.Status, a.LoadingPoint));
        Assert.Equal([MineLayout.Crusher, MineLayout.Decline, Ramp, "section-4"], a.Route);
        Assert.Null(a.CommandId);

        var b = states[1].State;
        Assert.Equal(("truck-b", TruckType.Manned), (b.TruckId, b.Type));
        Assert.Equal([MineLayout.Crusher, MineLayout.Decline, "section-1"], b.Route);

        // truck-c is parked (increment 18g): idle at the crusher until its loading point opens.
        var c = states[2].State;
        Assert.Equal(("truck-c", TruckType.Autonomous, MineLayout.Crusher, TruckStatus.Idle, "section-3"), (c.TruckId, c.Type, c.Node, c.Status, c.LoadingPoint));
        Assert.Empty(c.Route);
    }

    [Fact]
    public void A_truck_that_starts_at_its_loading_point_is_idle()
    {
        var state = CompileTrucks(new TruckDefinition { Id = "t", Type = "manned", Start = "section-2", LoadingPoint = "section-2" }).Single();

        Assert.Equal(TruckStatus.Idle, state.Status);
        Assert.Empty(state.Route);
    }

    [Theory]
    [InlineData("t", "hovercraft", "crusher", "section-4", "type")]
    [InlineData("t", "manned", "workshop", "section-4", "start")]
    [InlineData("t", "manned", "crusher", "crusher", "loading point")]
    [InlineData("", "manned", "crusher", "section-4", "unique")]
    public void Invalid_trucks_are_rejected(string id, string type, string start, string loadingPoint, string complaint)
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            CompileTrucks(new TruckDefinition { Id = id, Type = type, Start = start, LoadingPoint = loadingPoint }));

        Assert.Contains(complaint, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Duplicate_truck_ids_are_rejected()
    {
        var truck = new TruckDefinition { Id = "t", Type = "manned", Start = "crusher", LoadingPoint = "section-1" };

        Assert.Throws<InvalidOperationException>(() => CompileTrucks(truck, truck));
    }

    [Fact]
    public void Trucks_section_is_read_from_yaml()
    {
        var scenario = ScenarioLoader.Parse("""
            scenario: yaml-trucks
            start: "T-05:00"
            trucks:
              - id: truck-x
                type: autonomous
                start: decline
                loadingPoint: section-2
            """);

        var truck = Assert.Single(scenario.Trucks);
        Assert.Equal(("truck-x", "autonomous", MineLayout.Decline, "section-2"), (truck.Id, truck.Type, truck.Start, truck.LoadingPoint));
    }

    // ---- Fleet simulator -------------------------------------------------------------------------

    [Fact]
    public async Task Unapproved_commands_are_never_executed()
    {
        var (fleet, ct) = await StartedFleet();
        var proposal = Command("cmd-1", "truck-a", [MineLayout.Crusher, MineLayout.Decline, "section-1"]);

        var outputs = await fleet.HandleAsync(Event(Subjects.FleetCommandProposed, "T-04:00", "fleet-dispatch", proposal), ct);

        Assert.Empty(outputs);
        Assert.Equal([MineLayout.Crusher, MineLayout.Decline, Ramp, "section-4"], fleet.Trucks["truck-a"].Route);
        Assert.Null(fleet.Trucks["truck-a"].CommandId);
    }

    [Fact]
    public async Task An_approved_command_replaces_the_route_and_is_driven()
    {
        var (fleet, ct) = await StartedFleet();
        var command = Command("cmd-1", "truck-a", [MineLayout.Crusher, MineLayout.Decline, "section-1", "section-2"]);

        var output = Assert.Single(await fleet.HandleAsync(Event(Subjects.FleetCommandApproved, "T-05:00", "safety-envelope", command), ct));
        var state = output.Read<FleetState>();
        Assert.Equal((TruckStatus.EnRoute, "cmd-1", MineLayout.Crusher, "section-2"), (state.Status, state.CommandId, state.Node, state.LoadingPoint));
        Assert.Equal(command.Route, state.Route);

        // 3000 m to the decline, 1000 m to section-1, 900 m to section-2 at 200 m/min.
        Assert.Equal(MineLayout.Decline, (await Tick(fleet, "T+10:00", ct))["truck-a"].Node);
        Assert.Equal("section-1", (await Tick(fleet, "T+15:00", ct))["truck-a"].Node);
        var arrived = (await Tick(fleet, "T+19:30", ct))["truck-a"];
        Assert.Equal(("section-2", TruckStatus.Loading, "section-2"), (arrived.Node, arrived.Status, arrived.LoadingPoint)); // the haul cycle starts (increment 26a)
    }

    [Fact]
    public async Task A_route_that_ends_outside_a_loading_zone_keeps_the_loading_point()
    {
        var (fleet, ct) = await StartedFleet();
        await Tick(fleet, "T+11:00", ct);

        var output = Assert.Single(await fleet.HandleAsync(Event(Subjects.FleetCommandApproved, "T+12:00", "safety-envelope", Command("cmd-1", "truck-a", [MineLayout.Decline, MineLayout.Crusher])), ct));

        Assert.Equal(("section-4", MineLayout.Crusher), (output.Read<FleetState>().LoadingPoint, output.Read<FleetState>().Route[^1]));
    }

    [Fact]
    public async Task In_the_kernel_a_stopped_truck_keeps_its_loading_point()
    {
        var log = await new DemoKernel(DemoComponents.Create()).RunAsync(ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast()), TestContext.Current.CancellationToken);

        var truckA = log.Where(e => e.Subject == Subjects.FleetState).Select(e => e.Read<FleetState>()).Where(s => s.TruckId == "truck-a").ToList();
        // Act 3 ends in a stop at the decline (increment 19): a stop command keeps the loading point.
        Assert.All(truckA, s => Assert.Equal("section-4", s.LoadingPoint));
        Assert.Contains(truckA, s => s.CommandId == "fleet-dispatch-cmd-0004" && s.Route.Count == 0);

        // truck-c's stop at the crusher keeps its loading point too.
        Assert.All(log.Where(e => e.Subject == Subjects.FleetState).Select(e => e.Read<FleetState>()).Where(s => s.TruckId == "truck-c"),
            s => Assert.Equal("section-3", s.LoadingPoint));
    }

    [Theory]
    [InlineData("truck-a", "decline,section-1")]               // does not start where the truck is
    [InlineData("truck-a", "crusher,section-1")]               // no road between the two
    [InlineData("truck-z", "crusher,decline")]                 // unknown truck
    public async Task Invalid_approved_commands_are_ignored(string truckId, string route)
    {
        var (fleet, ct) = await StartedFleet();
        var before = fleet.Trucks["truck-a"];

        var outputs = await fleet.HandleAsync(Event(Subjects.FleetCommandApproved, "T-05:00", "safety-envelope", Command("cmd-x", truckId, route.Split(','))), ct);

        Assert.Empty(outputs);
        Assert.Same(before, fleet.Trucks["truck-a"]);
    }

    [Fact]
    public async Task An_approved_stop_command_keeps_the_truck_where_it_is()
    {
        var (fleet, ct) = await StartedFleet();
        await Tick(fleet, "T+11:00", ct);

        var output = Assert.Single(await fleet.HandleAsync(Event(Subjects.FleetCommandApproved, "T+12:00", "safety-envelope", Command("stop-1", "truck-a", [MineLayout.Decline])), ct));
        var stopped = output.Read<FleetState>();
        Assert.Equal((MineLayout.Decline, TruckStatus.Idle, "stop-1", "section-4"), (stopped.Node, stopped.Status, stopped.CommandId, stopped.LoadingPoint));
        Assert.Empty(stopped.Route);
        Assert.Equal(MineLayout.Decline, (await Tick(fleet, "T+40:00", ct))["truck-a"].Node);
    }

    [Fact]
    public async Task Halt_stops_only_autonomous_trucks_in_the_zone_and_they_stay_put()
    {
        var fleet = new FleetSimulator();
        var ct = TestContext.Current.CancellationToken;
        foreach (var state in CompileTrucks(
            new TruckDefinition { Id = "auto-in", Type = "autonomous", Start = "section-4", LoadingPoint = "section-2" },
            new TruckDefinition { Id = "manned-in", Type = "manned", Start = "section-4", LoadingPoint = "section-2" },
            new TruckDefinition { Id = "auto-out", Type = "autonomous", Start = "section-1", LoadingPoint = "section-2" }))
        {
            await fleet.HandleAsync(Event(Subjects.FleetState, "T+00:00", ScenarioCompiler.Source, state), ct);
        }

        var halted = await fleet.HandleAsync(Event(Subjects.FleetHalt, "T+00:00", ExclusionZoneController.ComponentName, new FleetHalt("section-4", "test")), ct);

        var state1 = Assert.Single(halted).Read<FleetState>();
        Assert.Equal(("auto-in", TruckStatus.Halted, "section-4"), (state1.TruckId, state1.Status, state1.Node));
        Assert.Empty(state1.Route);

        // A halted truck neither moves nor accepts a new route.
        var resume = Command("cmd-1", "auto-in", ["section-4", "section-3"]);
        Assert.Empty(await fleet.HandleAsync(Event(Subjects.FleetCommandApproved, "T+01:00", "safety-envelope", resume), ct));
        var later = await Tick(fleet, "T+30:00", ct);
        Assert.Equal(TruckStatus.Halted, later["auto-in"].Status);
        Assert.NotEqual(TruckStatus.Halted, later["manned-in"].Status); // the manned truck works its haul cycle (increment 26a)
    }

    [Fact]
    public async Task Only_the_scenario_registers_trucks_and_time_never_runs_backwards()
    {
        var (fleet, ct) = await StartedFleet();

        var fake = new FleetState("truck-z", TruckType.Autonomous, "section-1", TruckStatus.Idle, "section-1", []);
        Assert.Empty(await fleet.HandleAsync(Event(Subjects.FleetState, "T-05:00", "fleet-dispatch", fake), ct));
        Assert.False(fleet.Trucks.ContainsKey("truck-z"));

        await Tick(fleet, "T+11:00", ct);
        Assert.Empty(await fleet.HandleAsync(Event(Subjects.Control, "T+01:00", "presenter", new ControlCommand("noop")), ct));
        Assert.Equal(MineLayout.Decline, fleet.Trucks["truck-a"].Node);
    }

    [Fact]
    public async Task In_the_kernel_a_seismic_halt_stops_an_autonomous_truck_in_the_zone()
    {
        var scenario = new ScenarioDefinition
        {
            Scenario = "halt-in-zone",
            Start = "T-01:00", // still loading at T+00:00 (increment 26a)
            Trucks = [new() { Id = "truck-h", Type = "autonomous", Start = "section-4", LoadingPoint = "section-4" }],
            Steps = [new() { At = "T+00:00", Event = "sensor.seismic", Near = "section-4", Magnitude = 1.8 }],
        };

        var log = await new DemoKernel(DemoComponents.Create()).RunAsync(ScenarioCompiler.Compile(scenario), TestContext.Current.CancellationToken);

        // The truck starts loading where it stands (increment 26a). The halt command comes first (safety layer); the fleet executes
        // it when it is dequeued.
        var ids = log.Select(e => e.Id).ToList();
        Assert.Equal(["sim-0001", "fleet-sim-0001", "sim-0002", "exclusion-zone-0001"], ids.Take(4));
        Assert.Equal(TruckStatus.Loading, log[1].Read<FleetState>().Status);
        Assert.True(ids.IndexOf("fleet-sim-0002") > ids.IndexOf("exclusion-zone-0001"));
        var halted = log.Single(e => e.Id == "fleet-sim-0002");
        Assert.Equal(log.Single(e => e.Id == "sim-0002").SimTimeMs, halted.SimTimeMs);
        Assert.Equal(TruckStatus.Halted, halted.Read<FleetState>().Status);
    }

    [Fact]
    public async Task Live_fleet_executes_an_approved_command_from_the_bus()
    {
        await using var bus = new InMemoryEventBus();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        var fleet = new LiveWorld([new FleetSimulator()], bus, TextWriter.Null);
        var listening = fleet.ListenAsync(cts.Token);
        while (bus.SubscriberCount == 0)
        {
            await Task.Delay(10, cts.Token);
        }

        foreach (var item in ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast()).Where(i => i.Event?.Subject == Subjects.FleetState))
        {
            await bus.PublishAsync(item.Event!, cts.Token);
            await fleet.FeedAsync(item.Event!, cts.Token);
        }

        var observed = bus.SubscribeAsync(Subjects.FleetState, cts.Token).GetAsyncEnumerator(cts.Token);
        await bus.PublishAsync(Event(Subjects.FleetCommandApproved, "T-05:00", "safety-envelope", Command("cmd-1", "truck-b", [MineLayout.Crusher, MineLayout.Decline, "section-1", "section-2"])), cts.Token);

        Assert.True(await observed.MoveNextAsync());
        Assert.Equal(("truck-b", "cmd-1"), (observed.Current.Read<FleetState>().TruckId, observed.Current.Read<FleetState>().CommandId));
        Assert.Equal(FleetSimulator.ComponentName, observed.Current.Source);

        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => listening);
        await observed.DisposeAsync();
    }

    // ---- Helpers ---------------------------------------------------------------------------------

    private int sequence;

    private BusEvent Event<T>(string subject, string time, string source, T payload) =>
        BusEvent.Create($"e-{++sequence:D4}", subject, SimClock.Parse(time), source, payload);

    private static FleetCommand Command(string id, string truckId, IReadOnlyList<string> route) =>
        new(id, truckId, route, "test", "test");

    private static List<FleetState> CompileTrucks(params TruckDefinition[] trucks) =>
        [.. ScenarioCompiler.Compile(new ScenarioDefinition { Scenario = "trucks", Start = "T+00:00", Trucks = [.. trucks] })
            .Where(i => i.Event?.Subject == Subjects.FleetState)
            .Select(i => i.Event!.Read<FleetState>())];

    /// <summary>A fleet with the main scenario's trucks registered at T-05:00.</summary>
    private static async Task<(FleetSimulator Fleet, CancellationToken Ct)> StartedFleet()
    {
        var fleet = new FleetSimulator();
        var ct = TestContext.Current.CancellationToken;
        foreach (var item in ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast()).Where(i => i.Event?.Subject == Subjects.FleetState))
        {
            Assert.Empty(await fleet.HandleAsync(item.Event!, ct));
        }

        return (fleet, ct);
    }

    private async Task<IReadOnlyDictionary<string, FleetState>> Tick(FleetSimulator fleet, string time, CancellationToken ct)
    {
        await fleet.HandleAsync(Event(Subjects.CrewPosition, time, ScenarioCompiler.Source, new CrewPosition("crew-x", "section-1", 1)), ct);
        return fleet.Trucks;
    }
}
