using System.Text.Json;
using Bahamut.Contracts;
using Bahamut.Demo.Kernel;
using Bahamut.Presentation;
using Bahamut.Scenario;

namespace Bahamut.Tests;

/// <summary>
/// The people geofence (increment 19): no autonomous truck in a zone with people in either scenario, and the map's verdict
/// badges placed so they cover neither each other, nor callouts, nor zones.
/// </summary>
public class PeopleGeofenceTests
{
    private static IReadOnlyList<BusEvent> Golden(string scenario) =>
        [.. File.ReadAllLines(Path.Combine(TestPaths.RepositoryRoot(), "tests", "golden", $"{scenario}.jsonl"))
            .Where(l => l.Length > 0)
            .Select(l => JsonSerializer.Deserialize<BusEvent>(l, BahamutJson.Options)!)];

    [Theory]
    [InlineData(BuiltInScenarios.SeismicAfterBlastName)]
    [InlineData(BuiltInScenarios.MethaneSection2Name)]
    public async Task No_autonomous_truck_is_ever_in_a_zone_with_people(string scenario)
    {
        // The whole run with the clock's ticks: trucks report every node they reach, crews every move.
        var log = await new DemoKernel(DemoComponents.Create())
            .RunAsync(ScenarioCompiler.Schedule(BuiltInScenarios.ByName(scenario)), TestContext.Current.CancellationToken);

        var crews = new Dictionary<string, CrewPosition>(StringComparer.Ordinal);
        var trucks = new Dictionary<string, FleetState>(StringComparer.Ordinal);
        foreach (var evt in log)
        {
            if (evt.Subject == Subjects.CrewPosition && evt.Read<CrewPosition>() is var crew)
            {
                crews[crew.CrewId] = crew;
            }
            else if (evt.Subject == Subjects.FleetState && evt.Read<FleetState>() is { Type: TruckType.Autonomous } truck)
            {
                trucks[truck.TruckId] = truck;
            }

            foreach (var t in trucks.Values)
            {
                Assert.False(
                    crews.Values.Any(c => c.Zone == t.Node && c.Headcount > 0),
                    $"{t.TruckId} is in {t.Node} with people at {evt.SimTime} ({evt.Id})");
            }
        }

        // The backstop never had to act: X6 only halts when E7 and dispatch failed.
        Assert.DoesNotContain(log, e => e.Subject == Subjects.FleetHalt && e.Read<FleetHalt>().Reason.StartsWith("people", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(BuiltInScenarios.SeismicAfterBlastName)]
    [InlineData(BuiltInScenarios.MethaneSection2Name)]
    public void Verdict_badges_cover_no_other_badge_no_callout_and_no_zone_at_any_moment(string scenario)
    {
        var map = new MineMap();
        foreach (var evt in Golden(scenario))
        {
            map.Add(evt);
            var snapshot = map.Snapshot;
            var badges = MapLayout.BadgePoints(snapshot)
                .Select(b => (Id: b.Key, Box: Box(b.Value.X - MapLayout.BadgeHalfWidth, b.Value.Y - MapLayout.BadgeHalfHeight, 2 * MapLayout.BadgeHalfWidth, 2 * MapLayout.BadgeHalfHeight)))
                .ToList();
            var callouts = MapLayout.CalloutBoxes(snapshot).Select(c => (Id: c.Key, Box: Box(c.Value.At.X, c.Value.At.Y, MapLayout.CalloutWidth, c.Value.Height))).ToList();
            var zones = MineLayout.Zones.Select(z => (Id: z, Box: Box(MapLayout.PositionOf(z).X - (MapLayout.ZoneWidth / 2), MapLayout.PositionOf(z).Y - (MapLayout.ZoneHeight / 2), MapLayout.ZoneWidth, MapLayout.ZoneHeight))).ToList();

            for (var i = 0; i < badges.Count; i++)
            {
                var (id, box) = badges[i];
                Assert.True(box.X1 >= 0 && box.X2 <= MapLayout.Width && box.Y1 >= 0 && box.Y2 <= MapLayout.Height, $"{id}'s badge leaves the map at {evt.SimTime}");
                foreach (var (other, otherBox) in badges.Skip(i + 1).Concat(callouts).Concat(zones))
                {
                    Assert.False(Overlaps(box, otherBox), $"{id}'s badge covers {other} at {evt.SimTime}");
                }
            }
        }
    }

    [Fact]
    public void Badges_of_routes_that_share_their_longest_leg_are_moved_apart()
    {
        // Act 5: truck-c's routes share legs with each other and with act 3's routes (on the map the decline > ramp leg is the
        // longest); each badge gets a place of its own.
        var map = new MineMap();
        foreach (var evt in Golden(BuiltInScenarios.SeismicAfterBlastName).Where(e => e.SimTimeMs <= SimClock.Parse("T+20:00")))
        {
            map.Add(evt);
        }

        var points = MapLayout.BadgePoints(map.Snapshot);
        string[] truckC = ["fleet-dispatch-0006", "fleet-dispatch-0007", "fleet-dispatch-0008"];
        Assert.All(truckC, id => Assert.Contains(id, points.Keys));
        Assert.Equal(3, truckC.Select(id => points[id]).Distinct().Count());
        Assert.DoesNotContain(points["fleet-dispatch-0001"], truckC.Select(id => points[id]));

        // A badge moves aside for a callout too: the roster callout below section-1 (T+15:00) takes the ramp route's first place.
        Assert.NotEqual(MapLayout.LabelPoint([MineLayout.Decline, "section-5-ramp", "section-2"]), points["fleet-dispatch-0001"]);
    }

    private static (double X1, double Y1, double X2, double Y2) Box(double x, double y, double width, double height) => (x, y, x + width, y + height);

    private static bool Overlaps((double X1, double Y1, double X2, double Y2) a, (double X1, double Y1, double X2, double Y2) b) =>
        a.X1 < b.X2 && a.X2 > b.X1 && a.Y1 < b.Y2 && a.Y2 > b.Y1;
}
