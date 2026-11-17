namespace Bahamut.Contracts;

/// <summary>
/// Fictional demo mine: four mining sections plus a ramp section, arranged in a line, and a fixed
/// road graph that connects them with the decline and the crusher. All values are demo values.
/// </summary>
public static class MineLayout
{
    public const string Decline = "decline";
    public const string Crusher = "crusher";

    /// <summary>Mining zones; risk, locks and crews refer to these.</summary>
    public static readonly IReadOnlyList<string> Zones =
        ["section-1", "section-2", "section-3", "section-4", "section-5-ramp"];

    /// <summary>Zones where trucks load ore (the mining sections; not the ramp).</summary>
    public static readonly IReadOnlyList<string> LoadingZones = ["section-1", "section-2", "section-3", "section-4"];

    /// <summary>Where withdrawn crews go: the zone next to the decline (fresh-air base). Demo value.</summary>
    public const string MusterZone = "section-1";

    /// <summary>All road nodes: the zones plus infrastructure that is never a risk zone.</summary>
    public static readonly IReadOnlyList<string> Nodes = [.. Zones, Decline, Crusher];

    /// <summary>Two-way roads with their length in metres.</summary>
    /// <remarks>
    /// The ramp links the decline to section-2 and section-4. From the decline, the shortest way to
    /// section-2 runs through the ramp (1,600 m); the next one through section-1 (1,900 m).
    /// </remarks>
    public static readonly IReadOnlyList<Road> Roads =
    [
        new(Crusher, Decline, 3000),
        new(Decline, "section-1", 1000),
        new(Decline, "section-5-ramp", 900),
        new("section-1", "section-2", 900),
        new("section-2", "section-3", 900),
        new("section-3", "section-4", 900),
        new("section-5-ramp", "section-2", 700),
        new("section-5-ramp", "section-4", 600),
    ];

    /// <summary>Speed of every truck in the simulator.</summary>
    public const int TruckMetresPerMinute = 200;

    // Zone adjacency for risk (geology), independent of the roads.
    private static readonly Dictionary<string, string[]> Adjacent = new()
    {
        ["section-1"] = ["section-2"],
        ["section-2"] = ["section-1", "section-3"],
        ["section-3"] = ["section-2", "section-4"],
        ["section-4"] = ["section-3", "section-5-ramp"],
        ["section-5-ramp"] = ["section-4"],
    };

    /// <summary>Zones next to <paramref name="zone"/> for risk purposes (not the roads).</summary>
    public static IReadOnlyList<string> Neighbours(string zone) =>
        Adjacent.TryGetValue(zone, out var neighbours) ? neighbours : [];

    public static bool IsKnown(string zone) => Adjacent.ContainsKey(zone);

    public static bool IsNode(string node) => Nodes.Contains(node);

    /// <summary>Length of the road between two nodes, or null if there is none.</summary>
    public static int? RoadLength(string a, string b) =>
        Roads.FirstOrDefault(r => (r.A == a && r.B == b) || (r.A == b && r.B == a))?.Metres;

    /// <summary>Total length of a route, or null if two consecutive nodes are not connected by a road.</summary>
    public static int? RouteLength(IReadOnlyList<string> route)
    {
        var total = 0;
        for (var i = 1; i < route.Count; i++)
        {
            if (RoadLength(route[i - 1], route[i]) is not { } metres)
            {
                return null;
            }

            total += metres;
        }

        return total;
    }

    /// <summary>
    /// All fixed routes from <paramref name="from"/> to <paramref name="to"/>: every path that visits
    /// no node twice, shortest first, ties broken by node names. Fully deterministic.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<string>> Routes(string from, string to)
    {
        if (!IsNode(from) || !IsNode(to) || from == to)
        {
            return [];
        }

        var found = new List<IReadOnlyList<string>>();
        var path = new List<string> { from };

        void Walk(string node)
        {
            if (node == to)
            {
                found.Add([.. path]);
                return;
            }

            foreach (var next in Roads.Select(r => r.A == node ? r.B : r.B == node ? r.A : null).OfType<string>().Order(StringComparer.Ordinal))
            {
                if (!path.Contains(next))
                {
                    path.Add(next);
                    Walk(next);
                    path.RemoveAt(path.Count - 1);
                }
            }
        }

        Walk(from);
        return [.. found.OrderBy(r => RouteLength(r)).ThenBy(r => string.Join('>', r), StringComparer.Ordinal)];
    }
}

/// <summary>A two-way road between two nodes.</summary>
public sealed record Road(string A, string B, int Metres);
