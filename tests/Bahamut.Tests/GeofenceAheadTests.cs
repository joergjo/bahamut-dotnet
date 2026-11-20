using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Demo.Kernel;
using Bahamut.Presentation;
using Bahamut.Safety.ExclusionZone;
using Bahamut.Scenario;

namespace Bahamut.Tests;

/// <summary>
/// Increment 33: the people geofence ahead of the truck (rule X6 ahead). An autonomous truck whose next node is a zone with
/// people is halted where it is, also on a start plan the envelope never judged, and also when a crew enters that zone while
/// the truck is on its way; the halt is that truck's own and lifted when the people have gone.
/// </summary>
public class GeofenceAheadTests
{
    private static readonly string[] ToSection4 = ["crusher", "decline", "section-5-ramp", "section-4"];

    private static BusEvent Truck(string time, string node, TruckStatus status, IReadOnlyList<string> route, TruckType type = TruckType.Autonomous, string id = "truck-a") =>
        BusEvent.Create($"fleet-sim-{id}-{time}", Subjects.FleetState, SimClock.Parse(time), FleetSimulator.ComponentName, new FleetState(id, type, node, status, "section-4", route));

    private static BusEvent Crew(string time, string zone, int headcount = 6) =>
        BusEvent.Create($"sim-crew-{time}-{zone}", Subjects.CrewPosition, SimClock.Parse(time), ScenarioRun.Source, new CrewPosition("crew-a", zone, headcount));

    private static List<BusEvent> Play(params BusEvent[] events)
    {
        var state = ExclusionZoneState.Initial;
        var outputs = new List<BusEvent>();
        foreach (var evt in events)
        {
            (state, var published) = ExclusionZoneRules.Apply(state, evt);
            outputs.AddRange(published.Select((o, i) => BusEvent.Create($"exclusion-zone-{evt.Id}-{i}", o.Subject, evt.SimTimeMs, ExclusionZoneController.ComponentName, o.Payload)));
        }

        return outputs;
    }

    [Fact]
    public void A_truck_heading_into_a_zone_with_people_is_halted_where_it_is_until_they_have_gone()
    {
        var outputs = Play(
            Crew("T+00:00", "section-4"),
            Truck("T+00:00", "crusher", TruckStatus.EnRoute, ToSection4), // the next node is the decline: nothing yet
            Truck("T+15:00", "decline", TruckStatus.EnRoute, ToSection4), // the ramp: still nothing
            Truck("T+19:30", "section-5-ramp", TruckStatus.EnRoute, ToSection4), // section-4 ahead has people
            Truck("T+19:30", "section-5-ramp", TruckStatus.Halted, []),
            Crew("T+25:00", "section-1"));

        var halt = Assert.Single(outputs, e => e.Subject == Subjects.FleetHalt).Read<FleetHalt>();
        Assert.Equal(new FleetHalt("section-5-ramp", "people ahead in section-4", "truck-a"), halt);
        var lift = Assert.Single(outputs, e => e.Subject == Subjects.FleetHaltLifted);
        Assert.Equal(new FleetHaltLifted("section-5-ramp", "no people in section-4 any more", "truck-a"), lift.Read<FleetHaltLifted>());
        Assert.Equal(SimClock.Parse("T+25:00"), lift.SimTimeMs);
    }

    [Fact]
    public void A_crew_entering_the_zone_ahead_halts_the_truck_on_its_way_and_manned_or_idle_trucks_are_left_alone()
    {
        var outputs = Play(
            Truck("T+00:00", "decline", TruckStatus.EnRoute, ["decline", "section-1", "section-2"]),
            Truck("T+00:00", "crusher", TruckStatus.EnRoute, ["crusher", "decline", "section-1"], TruckType.Manned, "truck-b"),
            Truck("T+00:00", "section-5-ramp", TruckStatus.Idle, [], id: "truck-c"),
            Crew("T+02:00", "section-1"));

        var halt = Assert.Single(outputs);
        Assert.Equal(new FleetHalt("decline", "people ahead in section-1", "truck-a"), halt.Read<FleetHalt>());
        Assert.Equal(SimClock.Parse("T+02:00"), halt.SimTimeMs);
    }

    [Fact]
    public async Task The_fleet_stops_only_the_named_truck_and_the_zone_is_not_closed()
    {
        var fleet = new FleetSimulator(watchSafetyLayer: false);
        var ct = TestContext.Current.CancellationToken;
        await fleet.HandleAsync(BusEvent.Create("sim-0001", Subjects.FleetState, 0, ScenarioCompiler.Source, new FleetState("truck-a", TruckType.Autonomous, "decline", TruckStatus.Idle, "section-4", [])), ct);
        await fleet.HandleAsync(BusEvent.Create("sim-0002", Subjects.FleetState, 0, ScenarioCompiler.Source, new FleetState("truck-c", TruckType.Autonomous, "decline", TruckStatus.Idle, "section-3", [])), ct);

        var halt = BusEvent.Create("exclusion-zone-0001", Subjects.FleetHalt, 0, ExclusionZoneController.ComponentName, new FleetHalt("decline", "people ahead in section-1", "truck-a"));
        var halted = Assert.Single(await fleet.HandleAsync(halt, ct)).Read<FleetState>();
        Assert.Equal(("truck-a", TruckStatus.Halted), (halted.TruckId, halted.Status));
        Assert.Equal(TruckStatus.Idle, fleet.Trucks["truck-c"].Status);

        var lift = BusEvent.Create("exclusion-zone-0002", Subjects.FleetHaltLifted, 0, ExclusionZoneController.ComponentName, new FleetHaltLifted("decline", "no people in section-1 any more", "truck-a"));
        Assert.Equal(TruckStatus.Idle, Assert.Single(await fleet.HandleAsync(lift, ct)).Read<FleetState>().Status);

        // A truck's halt closes no zone: not on the map, not for the success measures; it is rule X6 in plain words.
        var map = new MineMap();
        map.Add(BusEvent.Create("exclusion-zone-0003", Subjects.FleetHalt, 0, ExclusionZoneController.ComponentName, new FleetHalt("section-5-ramp", "people ahead in section-4", "truck-a")));
        Assert.DoesNotContain(map.Snapshot.Zones, z => z.Halted);
        var meter = new KpiMeter();
        meter.Add(Crew("T+00:00", "section-5-ramp", 2));
        meter.Add(BusEvent.Create("exclusion-zone-0003", Subjects.FleetHalt, 0, ExclusionZoneController.ComponentName, new FleetHalt("section-5-ramp", "people ahead in section-4", "truck-a")));
        Assert.Equal(0, meter.At(SimClock.Parse("T+10:00")).ExposureMinutes);
        Assert.Equal("X6", Origins.SafetyRuleOf(halt));
        Assert.Equal("truck-a stopped before section-1 (people there)", PlainText.Short(halt));
        Assert.Equal("truck-a may drive on (people gone)", PlainText.Short(lift));
        Assert.Equal("HALT truck-a at decline (people ahead in section-1)", EventText.Describe(halt));
    }

    /// <summary>Every fixed route between any two nodes, with one crew in every zone, there from the start or entering later.</summary>
    public static TheoryData<string> Starts() => [.. MineLayout.Nodes];

    [Theory]
    [MemberData(nameof(Starts))]
    public async Task No_autonomous_truck_ever_enters_a_zone_with_people(string from)
    {
        var ct = TestContext.Current.CancellationToken;
        var runs = 0;
        foreach (var to in MineLayout.Nodes.Where(n => n != from))
        {
            foreach (var route in MineLayout.Routes(from, to))
            {
                var minutes = (int)Math.Ceiling(MineLayout.RouteLength(route)!.Value / (double)MineLayout.TruckMetresPerMinute);
                foreach (var zone in MineLayout.Zones.Where(z => z != from))
                {
                    for (var entry = -1; entry <= minutes; entry++)
                    {
                        await PlayOne(route, zone, entry, ct);
                        runs++;
                    }
                }
            }
        }

        Assert.True(runs > 0);
    }

    // One truck on its start plan from T+00:00 and one crew in a zone (entry -1: before the truck's plan, at the same time).
    private static async Task PlayOne(IReadOnlyList<string> route, string zone, int entry, CancellationToken ct)
    {
        var plan = BusEvent.Create("sim-truck", Subjects.FleetState, 0, ScenarioCompiler.Source, new FleetState("truck-a", TruckType.Autonomous, route[0], TruckStatus.EnRoute, route[^1], route));
        var crewAt = SimClock.Minutes(Math.Max(entry, 0));
        var crew = new ScheduledItem(crewAt, BusEvent.Create("sim-crew", Subjects.CrewPosition, crewAt, ScenarioRun.Source, new CrewPosition("crew-a", zone, 3)), null);
        List<ScheduledItem> script = entry < 0 ? [crew, new(0, plan, null)] : [new(0, plan, null), crew];
        IReadOnlyList<IEventComponent> components = [new FleetSimulator(), new ExclusionZoneController(), new HeartbeatComponent(Heartbeat.SafetyLayer)];
        var log = await new DemoKernel(components).RunAsync(ClockTicks.Insert([.. script.OrderBy(i => i.SimTimeMs)], SimClock.Minutes(40)), ct);

        long? peopleSince = null;
        foreach (var evt in log)
        {
            if (evt.Subject == Subjects.CrewPosition)
            {
                peopleSince = evt.SimTimeMs;
            }
            else if (evt.Subject == Subjects.FleetState && evt.Source == FleetSimulator.ComponentName && evt.Read<FleetState>() is { Node: var node } && node == zone)
            {
                // Arriving at the very moment the crew does is X6's same-zone case; anything later is a miss.
                Assert.False(peopleSince < evt.SimTimeMs, $"{string.Join('>', route)}: truck-a entered {zone} at {evt.SimTime}, people there since {SimClock.Format(peopleSince ?? 0)}");
            }
        }
    }
}
