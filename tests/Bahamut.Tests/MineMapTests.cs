using System.Globalization;
using System.Text.Json;
using Bahamut.Contracts;
using Bahamut.Presentation;
using Bahamut.Scenario;

namespace Bahamut.Tests;

/// <summary>The mine map model (increment 11), driven by the main scenario's golden log.</summary>
public class MineMapTests
{
    private static readonly Lazy<IReadOnlyList<BusEvent>> Golden = new(() =>
        [.. File.ReadAllLines(Path.Combine(TestPaths.RepositoryRoot(), "tests", "golden", "seismic-after-blast.jsonl"))
            .Where(l => l.Length > 0)
            .Select(l => JsonSerializer.Deserialize<BusEvent>(l, BahamutJson.Options)!)]);

    private static MineMap Replay(IEnumerable<BusEvent> events)
    {
        var map = new MineMap();
        foreach (var evt in events)
        {
            map.Add(evt);
        }

        return map;
    }

    private static IEnumerable<BusEvent> Until(string id) =>
        Golden.Value.TakeWhile(e => e.Id != id).Append(Golden.Value.Single(e => e.Id == id));

    // ---- The main scenario ---------------------------------------------------------------------------

    [Fact]
    public void After_the_main_run_the_map_shows_locks_levels_crews_and_the_stopped_truck()
    {
        // At the end of the script (the act 5 kill switch); the clock's later effects are checked below.
        var map = Replay(Until("fleet-sim-0012")).Snapshot;

        Assert.Equal(1, map.Run);
        Assert.Equal(SimClock.Parse("T+20:30"), map.LatestSimTimeMs);

        var section3 = map.Zone("section-3");
        Assert.Equal((true, "blast re-entry", SimClock.Parse("T+30:00")), (section3.Locked, section3.LockReason, section3.LockedUntilSimTimeMs));

        // Safety Risk reports on level changes only: the map shows the level and since when, never a score that may be stale.
        var section4 = map.Zone("section-4");
        Assert.Equal((TarpLevel.Orange, SimClock.Parse("T+12:00"), false, true), (section4.Level, section4.LevelSinceSimTimeMs, section4.Locked, section4.Halted));
        Assert.Equal("orange since T+00:12:00", section4.LevelText);
        Assert.DoesNotContain("0.9", section4.LevelText, StringComparison.Ordinal);
        Assert.All(["section-1", "section-2", "section-5-ramp"], z => Assert.Equal((TarpLevel.Green, (long?)null, false, "green"), (map.Zone(z).Level, map.Zone(z).LevelSinceSimTimeMs, map.Zone(z).Locked, map.Zone(z).LevelText)));

        Assert.Equal([("crew-a", 6), ("crew-b", 4)], map.CrewsIn("section-1").Select(c => (c.CrewId, c.Headcount)));
        Assert.Empty(map.CrewsIn("section-4"));

        var truckA = map.Truck("truck-a");
        Assert.Equal((MineLayout.Decline, TruckStatus.ManualDispatch, "section-4", true, (string?)null), (truckA.Node, truckA.Status, truckA.LoadingPoint, truckA.IsStopped, truckA.NextNode));
        var truckB = map.Truck("truck-b");
        Assert.Equal(("section-1", TruckStatus.EnRoute, TruckType.Manned, false), (truckB.Node, truckB.Status, truckB.Type, truckB.IsStopped)); // loaded, on its way to the crusher (increment 26a)
        Assert.Equal(["truck-b"], map.TrucksAt("section-1").Select(t => t.TruckId)); // no autonomous truck where people are (increment 19)

        // Act 5: truck-c never left the crusher; the kill switch handed it to people there (increment 18g).
        var truckC = map.Truck("truck-c");
        Assert.Equal((MineLayout.Crusher, TruckStatus.ManualDispatch, "section-3", true), (truckC.Node, truckC.Status, truckC.LoadingPoint, truckC.IsStopped));

        // The clock runs on (decision 0013): section-3 is released at T+30:00, the halt on section-4 lifted at T+42:00, and section-4's
        // evidence ages out (yellow at T+27:00, green at T+43:00). Act 6 hands both autonomous trucks back to Fleet Dispatch at T+30:30;
        // the last event is truck-c dumping its first load at T+1:29:00 (increment 37).
        var later = Replay(Golden.Value).Snapshot;
        Assert.Equal(SimClock.Parse("T+1:29:00"), later.LatestSimTimeMs);
        Assert.Equal((false, false), (later.Zone("section-3").Locked, later.Zone("section-4").Halted));
        Assert.Equal(TarpLevel.Green, later.Zone("section-4").Level);
        Assert.Equal((TruckStatus.Dumping, false), (later.Truck("truck-c").Status, later.Truck("truck-c").IsStopped));
        Assert.Equal((TruckStatus.EnRoute, "section-2"), (later.Truck("truck-a").Status, later.Truck("truck-a").LoadingPoint));
    }

    [Fact]
    public void The_rejected_routes_are_shown_until_another_command_for_the_truck_is_approved()
    {
        var rejected = Replay(Until("safety-envelope-0003")).Snapshot;
        var rejection = Assert.Single(rejected.Rejections);
        Assert.Equal(("fleet-dispatch-cmd-0001", "truck-a", false), (rejection.CommandId, rejection.TruckId, rejection.Superseded));
        Assert.Equal([MineLayout.Decline, "section-5-ramp", "section-2"], rejection.Route);
        Assert.Equal(["E3"], rejection.Rules);
        Assert.Equal(SimClock.Parse("T+12:00"), rejection.SimTimeMs);

        // Act 3 (increment 19): all three routes rejected, then the stop at the decline is approved.
        var rejectedAll = Replay(Until("safety-envelope-0005")).Snapshot;
        Assert.Equal([["E3"], ["E7"], ["E1", "E2", "E3", "E7", "E11"]], rejectedAll.Rejections.Select(r => r.Rules)); // E11: section-4 is halted (increment 37)
        Assert.All(rejectedAll.Rejections, r => Assert.False(r.Superseded));
        var approved = Replay(Until("safety-envelope-0006")).Snapshot;
        Assert.All(approved.Rejections, r => Assert.True(r.Superseded));

        // Red while act 3 happens; old news (faded) once simulated time has moved on, also for a page opened later.
        Assert.True(approved.IsRecent(approved.Rejections[0]));
        var later = Replay(Golden.Value).Snapshot;
        Assert.False(later.IsRecent(later.Rejections[0]));
    }

    [Fact]
    public void After_act_3_truck_a_waits_at_the_decline()
    {
        var map = Replay(Until("fleet-sim-0005")).Snapshot;

        // Every route was rejected (increment 19): dispatch stopped truck-a where it was.
        var truckA = map.Truck("truck-a");
        Assert.Equal((MineLayout.Decline, TruckStatus.Idle, (string?)null, "section-4"), (truckA.Node, truckA.Status, truckA.NextNode, truckA.LoadingPoint));
        Assert.Empty(truckA.Route);
        Assert.Equal((TarpLevel.Orange, true), (map.Zone("section-4").Level, map.Zone("section-4").Halted));
        Assert.Equal(["crew-a"], map.CrewsIn("section-4").Select(c => c.CrewId));
    }

    [Fact]
    public void A_new_run_clears_the_map_and_redelivered_events_are_ignored()
    {
        var map = new MineMap();
        var changes = 0;
        map.Changed += () => changes++;
        foreach (var evt in Golden.Value)
        {
            map.Add(evt);
        }

        var first = map.Snapshot;
        var before = changes;
        Assert.False(map.Add(Golden.Value.Single(e => e.Id == "crew-sim-0001")));
        Assert.Equal(before, changes);

        foreach (var evt in Golden.Value.Take(6)) // the start events, truck-d's included (increment 26b)
        {
            map.Add(evt);
        }

        var second = map.Snapshot;
        Assert.Equal(2, second.Run);
        Assert.False(second.Zone("section-3").Locked);
        Assert.Empty(second.Rejections);
        Assert.Equal(["crew-a", "crew-b"], second.Crews.Select(c => c.CrewId));
        Assert.Equal(first.Trucks.Select(t => t.TruckId), second.Trucks.Select(t => t.TruckId));
        Assert.Equal(TruckStatus.EnRoute, second.Truck("truck-a").Status);
    }

    [Fact]
    public void A_released_lock_is_no_longer_shown()
    {
        var map = new MineMap();
        map.Add(BusEvent.Create("sim-0001", Subjects.BlastFired, 0, ScenarioCompiler.Source, new BlastFired("section-3")));
        map.Add(BusEvent.Create("x-1", Subjects.ZoneLock, 0, "exclusion-zone", new ZoneLock("section-3", true, "blast re-entry", 1_800_000)));
        Assert.True(map.Snapshot.Zone("section-3").Locked);

        Assert.True(map.Add(BusEvent.Create("x-2", Subjects.ZoneLock, 1_800_000, "exclusion-zone", new ZoneLock("section-3", false, "window over"))));
        Assert.Equal((false, (string?)null), (map.Snapshot.Zone("section-3").Locked, map.Snapshot.Zone("section-3").LockReason));
    }

    [Fact]
    public void Events_the_map_does_not_show_change_nothing()
    {
        var map = new MineMap();
        var changes = 0;
        map.Changed += () => changes++;

        Assert.False(map.Add(BusEvent.Create("x-1", Subjects.SensorSeismic, 0, ScenarioCompiler.Source, new SeismicEvent("section-9", 1.8))));
        Assert.False(map.Add(BusEvent.Create("x-2", Subjects.RiskZone, 0, "safety-risk", new RiskZone("section-9", 0.5, TarpLevel.Yellow, []))));
        Assert.Equal(0, changes);
    }

    // ---- Layout --------------------------------------------------------------------------------------

    [Fact]
    public void Every_node_has_a_position_inside_the_drawing_and_zone_boxes_do_not_overlap()
    {
        foreach (var node in MineLayout.Nodes)
        {
            var p = MapLayout.PositionOf(node);
            var halfW = MapLayout.IsZone(node) ? MapLayout.ZoneWidth / 2 : 20;
            var halfH = MapLayout.IsZone(node) ? MapLayout.ZoneHeight / 2 : 20;
            Assert.InRange(p.X - halfW, 0, MapLayout.Width);
            Assert.InRange(p.X + halfW, 0, MapLayout.Width);
            Assert.InRange(p.Y - halfH, 0, MapLayout.Height);
            Assert.InRange(p.Y + halfH, 0, MapLayout.Height);
            Assert.Equal(node != MineLayout.Crusher, p.Y > MapLayout.Surface); // only the crusher is above ground
        }

        var zones = MineLayout.Zones.Select(MapLayout.PositionOf).ToList();
        for (var i = 0; i < zones.Count; i++)
        {
            for (var j = i + 1; j < zones.Count; j++)
            {
                var apart = Math.Abs(zones[i].X - zones[j].X) >= MapLayout.ZoneWidth || Math.Abs(zones[i].Y - zones[j].Y) >= MapLayout.ZoneHeight;
                Assert.True(apart, $"{MineLayout.Zones[i]} overlaps {MineLayout.Zones[j]}");
            }
        }

        Assert.Throws<ArgumentException>(() => MapLayout.PositionOf("section-9"));
    }

    [Fact]
    public void Two_trucks_and_two_crews_in_one_zone_get_separate_places_inside_the_box()
    {
        // The end of the main scenario: truck-a, truck-b, crew-a and crew-b all in section-1.
        var centre = MapLayout.PositionOf("section-1");
        var (left, right) = (centre.X - (MapLayout.ZoneWidth / 2), centre.X + (MapLayout.ZoneWidth / 2));
        var (top, bottom) = (centre.Y - (MapLayout.ZoneHeight / 2), centre.Y + (MapLayout.ZoneHeight / 2));
        var trucks = Enumerable.Range(0, 2).Select(i => MapLayout.TruckSlot("section-1", i, 2)).ToList();
        var crews = Enumerable.Range(0, 2).Select(i => MapLayout.CrewSlot("section-1", i)).ToList();

        Assert.All([.. trucks, .. crews], p =>
        {
            Assert.InRange(p.X, left + 12, right - 12);
            Assert.InRange(p.Y, top + 12, bottom - 12);
        });
        Assert.Equal(MapLayout.TruckSpacing, trucks[1].X - trucks[0].X);
        Assert.NotEqual(crews[0].Y, crews[1].Y);

        // A truck icon is 28 wide; a crew's name (about 50 units) is written left of its badge.
        Assert.True(trucks.Max(t => t.X) + 14 < crews.Min(c => c.X) - 12 - 6 - 50, "truck icons run into the crew names");

        // Below the text rows (name, level, flag, lock reason).
        Assert.All(crews, c => Assert.True(c.Y - 12 > top + 46 || c.X - 70 > left + 100));
    }

    [Fact]
    public void Trucks_outside_the_zones_sit_next_to_their_marker()
    {
        var crusher = MapLayout.PositionOf(MineLayout.Crusher);
        Assert.Equal(crusher.Y, MapLayout.TruckSlot(MineLayout.Crusher, 1, 2).Y);
        Assert.True(MapLayout.TruckSlot(MineLayout.Crusher, 0, 2).X > crusher.X + 20);

        var decline = MapLayout.PositionOf(MineLayout.Decline);
        var below = Enumerable.Range(0, 2).Select(i => MapLayout.TruckSlot(MineLayout.Decline, i, 2)).ToList();
        Assert.All(below, p => Assert.True(p.Y > decline.Y + 30));
        Assert.Equal(decline.X, below.Average(p => p.X));
    }

    [Fact]
    public void Route_points_use_invariant_numbers_whatever_the_culture()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            // Tests run in globalization-invariant mode, so build a "German" number format by hand.
            var comma = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            comma.NumberFormat.NumberDecimalSeparator = ",";
            comma.NumberFormat.NumberGroupSeparator = ".";
            CultureInfo.CurrentCulture = comma;
            Assert.Equal("150,300 345,300 575,300", MapLayout.Polyline([MineLayout.Decline, "section-1", "section-2"]));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void No_road_is_drawn_through_a_zone_box_other_than_its_own_ends()
    {
        // The decline > ramp road ran straight across section-1's corner and looked like a road from section-1 to the ramp.
        foreach (var road in MineLayout.Roads)
        {
            var points = MapLayout.LegPoints(road.A, road.B);
            foreach (var zone in MineLayout.Zones.Where(z => z != road.A && z != road.B))
            {
                var c = MapLayout.PositionOf(zone);
                var box = (X1: c.X - (MapLayout.ZoneWidth / 2), Y1: c.Y - (MapLayout.ZoneHeight / 2), X2: c.X + (MapLayout.ZoneWidth / 2), Y2: c.Y + (MapLayout.ZoneHeight / 2));
                foreach (var (a, b) in points.Zip(points.Skip(1)))
                {
                    // Sampled finely enough for boxes 130 high: a piece that crosses a box has a sample inside it.
                    Assert.DoesNotContain(
                        Enumerable.Range(0, 101).Select(i => new MapPoint(a.X + ((b.X - a.X) * i / 100.0), a.Y + ((b.Y - a.Y) * i / 100.0))),
                        p => p.X >= box.X1 && p.X <= box.X2 && p.Y >= box.Y1 && p.Y <= box.Y2);
                }
            }
        }
    }

    [Fact]
    public void A_bent_road_is_drawn_and_driven_along_its_bend()
    {
        var bend = new MapPoint(225, 465);
        Assert.Equal([MapLayout.PositionOf(MineLayout.Decline), bend, MapLayout.PositionOf("section-5-ramp")], MapLayout.LegPoints(MineLayout.Decline, "section-5-ramp"));
        Assert.Equal([MapLayout.PositionOf("section-5-ramp"), bend, MapLayout.PositionOf(MineLayout.Decline)], MapLayout.LegPoints("section-5-ramp", MineLayout.Decline));
        Assert.Equal("110,60 150,300 225,465 805,535 805,300", MapLayout.Polyline([MineLayout.Crusher, MineLayout.Decline, "section-5-ramp", "section-3"]));

        // A truck at the bend's share of the way is at the bend, then runs along the second piece.
        var first = Math.Sqrt((75 * 75) + (165 * 165));
        var second = Math.Sqrt((580 * 580) + (70 * 70));
        var (atBend, _, _) = MapLayout.AlongLeg(MineLayout.Decline, "section-5-ramp", first / (first + second));
        Assert.Equal(bend.X, atBend.X, 6);
        Assert.Equal(bend.Y, atBend.Y, 6);
        var (end, dx, dy) = MapLayout.AlongLeg(MineLayout.Decline, "section-5-ramp", 1);
        Assert.Equal(MapLayout.PositionOf("section-5-ramp"), end);
        Assert.Equal(580 / second, dx, 6);
        Assert.Equal(70 / second, dy, 6);
    }
}
