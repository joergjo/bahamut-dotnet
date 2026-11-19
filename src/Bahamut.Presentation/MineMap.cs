using System.Collections.Immutable;
using Bahamut.Contracts;
using Bahamut.Safety.Envelope;
using Bahamut.Scenario;

namespace Bahamut.Presentation;

/// <summary>A point on the map's drawing (SVG user units, see <see cref="MapLayout.Width"/>).</summary>
public readonly record struct MapPoint(double X, double Y);

/// <summary>
/// Where the map draws each node of the road graph. The graph (<see cref="MineLayout.Roads"/>) has lengths
/// but no coordinates, so this is a schematic mine plan, not to scale: the surface with the crusher at the
/// top left, the decline down to the level drive with sections 1–4 in a row, and the ramp below them.
/// </summary>
public static class MapLayout
{
    public const double Width = 1200;
    public const double Height = 620;

    /// <summary>Size of a zone's box.</summary>
    public const double ZoneWidth = 200;
    public const double ZoneHeight = 130;

    /// <summary>The surface line (y): everything above it is above ground.</summary>
    public const double Surface = 120;

    private static readonly ImmutableDictionary<string, MapPoint> Positions = new Dictionary<string, MapPoint>
    {
        [MineLayout.Crusher] = new(110, 60),
        [MineLayout.Decline] = new(150, 300),
        ["section-1"] = new(345, 300),
        ["section-2"] = new(575, 300),
        ["section-3"] = new(805, 300),
        ["section-4"] = new(1035, 300),
        ["section-5-ramp"] = new(805, 535),
    }.ToImmutableDictionary(StringComparer.Ordinal);

    /// <summary>Every node of the road graph, in <see cref="MineLayout.Nodes"/> order.</summary>
    public static IReadOnlyList<string> Nodes => MineLayout.Nodes;

    public static MapPoint PositionOf(string node) =>
        Positions.TryGetValue(node, out var point) ? point : throw new ArgumentException($"No map position for '{node}'.", nameof(node));

    public static bool IsZone(string node) => MineLayout.Zones.Contains(node);

    /// <summary>SVG polyline points through the nodes of a route, e.g. "170,300 370,300".</summary>
    public static string Polyline(IReadOnlyList<string> route)
    {
        ArgumentNullException.ThrowIfNull(route);
        return string.Join(' ', route.Select(n => PositionOf(n)).Select(p => FormattableString.Invariant($"{p.X:0.#},{p.Y:0.#}")));
    }

    /// <summary>Space between two trucks drawn side by side.</summary>
    public const double TruckSpacing = 40;

    /// <summary>
    /// Where the <paramref name="index"/>-th of <paramref name="count"/> trucks at <paramref name="node"/> is
    /// drawn: in a row from the bottom-left corner of a zone box (crews take the bottom-right), to the right
    /// of the crusher (its road leaves downwards), or in a row below the decline.
    /// </summary>
    public static MapPoint TruckSlot(string node, int index, int count)
    {
        var centre = PositionOf(node);
        if (IsZone(node))
        {
            return new MapPoint(centre.X - (ZoneWidth / 2) + 26 + (index * TruckSpacing), centre.Y + (ZoneHeight / 2) - 24);
        }

        return node == MineLayout.Crusher
            ? new MapPoint(centre.X + 42 + (index * TruckSpacing), centre.Y)
            : new MapPoint(centre.X + ((index - ((count - 1) / 2.0)) * TruckSpacing), centre.Y + 46);
    }

    /// <summary>
    /// Centre of the <paramref name="index"/>-th crew's headcount badge in <paramref name="zone"/>: stacked
    /// upwards from the bottom-right corner; the crew's name is written to the left of the badge.
    /// </summary>
    public static MapPoint CrewSlot(string zone, int index)
    {
        var centre = PositionOf(zone);
        return new MapPoint(centre.X + (ZoneWidth / 2) - 22, centre.Y + (ZoneHeight / 2) - 24 - (index * 30));
    }

    /// <summary>Width of a callout box (increment 18c); narrower than the gap between two zone centres.</summary>
    public const double CalloutWidth = 220;

    /// <summary>Height of a callout's title line and of each further line.</summary>
    public const double CalloutTitleHeight = 26;
    public const double CalloutLineHeight = 17;

    /// <summary>Gap between a zone box and its callouts, and between stacked callouts.</summary>
    public const double CalloutGap = 8;

    public static double CalloutHeight(int lines) => CalloutTitleHeight + (Math.Max(0, lines - 1) * CalloutLineHeight) + 8;

    /// <summary>
    /// Top-left corner of a callout <paramref name="height"/> high: centred above a zone box (risk) or below it,
    /// <paramref name="offset"/> further out for stacked callouts. The ramp has no room above (section-3) or below (the
    /// map's edge), so its callouts sit to its right.
    /// </summary>
    public static MapPoint CalloutAt(string zone, bool above, double height, double offset)
    {
        var centre = PositionOf(zone);
        var top = centre.Y - (ZoneHeight / 2);
        var bottom = centre.Y + (ZoneHeight / 2);
        if (zone == "section-5-ramp")
        {
            return new MapPoint(centre.X + (ZoneWidth / 2) + CalloutGap, (above ? top : bottom - height) + (above ? offset : -offset));
        }

        var x = centre.X - (CalloutWidth / 2);
        return above
            ? new MapPoint(x, top - CalloutGap - height - offset)
            : new MapPoint(x, bottom + CalloutGap + offset);
    }

    /// <summary>
    /// Where an evidence mark is drawn: sensors and blasts in a row in the zone's top-right corner (the zone's name and
    /// level are on the left), a crew at its first badge slot, an output about a zone at the zone's centre.
    /// </summary>
    public static MapPoint MarkPoint(EvidenceMark mark)
    {
        ArgumentNullException.ThrowIfNull(mark);
        var centre = PositionOf(mark.Zone);
        var top = centre.Y - (ZoneHeight / 2) + 22;
        return mark.Kind switch
        {
            MarkKind.Blast => new MapPoint(centre.X + 12, top),
            MarkKind.Seismic => new MapPoint(centre.X + 38, top),
            MarkKind.Gas => new MapPoint(centre.X + 64, top),
            MarkKind.Vibration => new MapPoint(centre.X + 88, top),
            MarkKind.Crew => CrewSlot(mark.Zone, 0),
            _ => centre,
        };
    }

    /// <summary>Half the size of a route's verdict badge.</summary>
    public const double BadgeHalfWidth = 96;
    public const double BadgeHalfHeight = 25;

    /// <summary>
    /// Centre of a route's verdict badge: the middle of the route's longest leg. A badge there that would cover a zone
    /// box (a leg along the level drive, where zones are only 30 apart) moves above that zone instead.
    /// </summary>
    public static MapPoint LabelPoint(IReadOnlyList<string> route)
    {
        ArgumentNullException.ThrowIfNull(route);
        if (route.Count == 0)
        {
            throw new ArgumentException("A route needs at least one node.", nameof(route));
        }

        if (route.Count == 1)
        {
            return PositionOf(route[0]);
        }

        var (a, b) = route.Zip(route.Skip(1))
            .Select(leg => (A: PositionOf(leg.First), B: PositionOf(leg.Second)))
            .MaxBy(leg => Math.Pow(leg.B.X - leg.A.X, 2) + Math.Pow(leg.B.Y - leg.A.Y, 2));
        var middle = new MapPoint((a.X + b.X) / 2, (a.Y + b.Y) / 2);
        var covered = MineLayout.Zones.Select(PositionOf).FirstOrDefault(c =>
            Math.Abs(middle.X - c.X) < (ZoneWidth / 2) + BadgeHalfWidth && Math.Abs(middle.Y - c.Y) < (ZoneHeight / 2) + BadgeHalfHeight);
        return covered == default ? middle : middle with { Y = covered.Y - (ZoneHeight / 2) - CalloutGap - BadgeHalfHeight };
    }
}

/// <summary>One zone as the map shows it.</summary>
/// <param name="LevelSinceSimTimeMs">When Safety Risk reported the current level; null if it never reported the zone (green).</param>
/// <param name="Halted">The exclusion zone controller halted autonomous vehicles here (decision 0002).</param>
/// <remarks>
/// No score: Safety Risk publishes <c>risk.zone</c> only when a level changes, so the level is always current but the
/// last reported score may not be (after crew-a's withdrawal it would still say 0.90 while the agent's score is 0.70).
/// The feed shows every reported score with its time.
/// </remarks>
public sealed record ZoneView(string Zone, TarpLevel Level, long? LevelSinceSimTimeMs, bool Locked, string? LockReason, long? LockedUntilSimTimeMs, bool Halted)
{
    /// <summary>"orange since T+00:12:00", or just "green" for a zone never reported.</summary>
    public string LevelText => LevelSinceSimTimeMs is { } since
        ? $"{Level.ToString().ToLowerInvariant()} since {SimClock.Format(since)}"
        : Level.ToString().ToLowerInvariant();
}

/// <summary>One truck: where it was last reported (the last node passed, decision 0003) and what it does.</summary>
public sealed record TruckView(string TruckId, TruckType Type, string Node, TruckStatus Status, string LoadingPoint, IReadOnlyList<string> Route)
{
    /// <summary>Stopped by the safety layer or waiting for a person: not working where it is drawn.</summary>
    public bool IsStopped => Status is TruckStatus.Halted or TruckStatus.ManualDispatch;

    /// <summary>The next node on its route, if it is driving.</summary>
    public string? NextNode => Status == TruckStatus.EnRoute && Route.ToList().IndexOf(Node) is var i and >= 0 && i + 1 < Route.Count ? Route[i + 1] : null;
}

/// <summary>One crew and where it is.</summary>
public sealed record CrewView(string CrewId, string Zone, int Headcount);

/// <summary>A route the safety envelope rejected, with the rules it broke.</summary>
/// <param name="Superseded">A later command for the same truck was approved.</param>
public sealed record RejectedRoute(string CommandId, string TruckId, IReadOnlyList<string> Route, IReadOnlyList<string> Rules, long SimTimeMs, bool Superseded);

/// <summary>A consistent view of the map at one moment.</summary>
/// <param name="Callouts">Agent outputs anchored to their zone (increment 18c), oldest first.</param>
/// <param name="Proposals">Every route proposed in this run with the envelope's verdict, oldest first.</param>
/// <param name="Marks">Where the events agents name as evidence happened, by event id.</param>
public sealed record MapSnapshot(
    int Run,
    IReadOnlyList<ZoneView> Zones,
    IReadOnlyList<TruckView> Trucks,
    IReadOnlyList<CrewView> Crews,
    IReadOnlyList<RejectedRoute> Rejections,
    long? LatestSimTimeMs,
    IReadOnlyList<MapCallout> Callouts,
    IReadOnlyList<RouteProposal> Proposals,
    IReadOnlyDictionary<string, EvidenceMark> Marks)
{
    /// <summary>How long a callout or verdict stays on the map before it fades (simulated time; it stays while the simulator waits).</summary>
    public static readonly long CalloutFreshMs = SimClock.Minutes(5);

    /// <summary>Something from <paramref name="simTimeMs"/> is still fresh at the latest simulated time.</summary>
    public bool IsFresh(long simTimeMs) => LatestSimTimeMs is not { } now || now - simTimeMs < CalloutFreshMs;

    public ZoneView Zone(string zone) => Zones.Single(z => z.Zone == zone);

    public TruckView Truck(string truckId) => Trucks.Single(t => t.TruckId == truckId);

    /// <summary>Crews with people in <paramref name="zone"/>.</summary>
    public IReadOnlyList<CrewView> CrewsIn(string zone) => [.. Crews.Where(c => c.Zone == zone && c.Headcount > 0)];

    /// <summary>Trucks last reported at <paramref name="node"/>, by id.</summary>
    public IReadOnlyList<TruckView> TrucksAt(string node) => [.. Trucks.Where(t => t.Node == node)];

    /// <summary>
    /// A rejection from the current simulated time (act 3 while it happens) is drawn in red; once time has moved on
    /// it is old news and drawn faded, also when the page is opened later.
    /// </summary>
    public bool IsRecent(RejectedRoute rejection)
    {
        ArgumentNullException.ThrowIfNull(rejection);
        return LatestSimTimeMs is not { } now || rejection.SimTimeMs >= now;
    }
}

/// <summary>
/// The live mine map: zone levels and locks, trucks, crews and rejected routes, built from bus events.
/// Thread-safe like <see cref="Feed"/>: the bus listener adds, UI circuits read snapshots and listen to
/// <see cref="Changed"/>. A new scenario run (<see cref="Feed.FirstScenarioEventId"/>) clears it.
/// <para>It shows only what was reported: trucks sit at their last node passed, zones never reported on
/// <c>risk.zone</c> are green (as the envelope assumes), and a lock shows until its release arrives.</para>
/// </summary>
public sealed class MineMap
{
    private readonly Lock gate = new();
    private readonly HashSet<string> seen = new(StringComparer.Ordinal);
    private ImmutableSortedDictionary<string, ZoneView> zones = InitialZones();
    private ImmutableSortedDictionary<string, TruckView> trucks = Empty<TruckView>();
    private ImmutableSortedDictionary<string, CrewView> crews = Empty<CrewView>();
    private ImmutableList<RejectedRoute> rejections = [];
    private ImmutableDictionary<string, FleetCommand> proposals = ImmutableDictionary.Create<string, FleetCommand>(StringComparer.Ordinal);
    private ImmutableDictionary<string, EvidenceMark> marks = ImmutableDictionary.Create<string, EvidenceMark>(StringComparer.Ordinal);
    private ImmutableList<MapCallout> callouts = [];
    private ImmutableList<RouteProposal> routes = [];
    private int run;
    private long? latest;

    /// <summary>Raised after every change, on the thread that made it.</summary>
    public event Action? Changed;

    public MapSnapshot Snapshot
    {
        get
        {
            lock (gate)
            {
                return new MapSnapshot(run, [.. zones.Values], [.. trucks.Values], [.. crews.Values], rejections, latest, callouts, routes, marks);
            }
        }
    }

    /// <summary>Applies an event; returns false if it was a duplicate or changed nothing the map shows.</summary>
    public bool Add(BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        bool changed;
        lock (gate)
        {
            if (evt.Source == ScenarioCompiler.Source && evt.Id == Feed.FirstScenarioEventId)
            {
                Reset();
            }

            if (!seen.Add(evt.Id))
            {
                return false;
            }

            var before = latest;
            latest = latest is { } l ? Math.Max(l, evt.SimTimeMs) : evt.SimTimeMs;
            if (Callouts.MarkOf(evt) is { } mark && Callouts.IsZone(mark.Zone))
            {
                marks = marks.SetItem(mark.Id, mark); // shown only through a callout or the selected chain, so no change by itself
            }

            var called = Call(evt);
            changed = Apply(evt) | called || (evt.Subject == Subjects.SimTick && before != latest); // a tick moves the clock shown
        }

        if (changed)
        {
            Changed?.Invoke();
        }

        return changed;
    }

    private bool Apply(BusEvent evt)
    {
        switch (evt.Subject)
        {
            case Subjects.RiskZone:
                var risk = evt.Read<RiskZone>();
                return UpdateZone(risk.Zone, z => z.Level == risk.Level && z.LevelSinceSimTimeMs is not null
                    ? z
                    : z with { Level = risk.Level, LevelSinceSimTimeMs = evt.SimTimeMs });

            case Subjects.ZoneLock:
                var zoneLock = evt.Read<ZoneLock>();
                return UpdateZone(zoneLock.Zone, z => zoneLock.Locked
                    ? z with { Locked = true, LockReason = zoneLock.Reason, LockedUntilSimTimeMs = zoneLock.UntilSimTimeMs }
                    : z with { Locked = false, LockReason = null, LockedUntilSimTimeMs = null });

            case Subjects.FleetHalt:
                return UpdateZone(evt.Read<FleetHalt>().Zone, z => z with { Halted = true });

            case Subjects.FleetHaltLifted:
                return UpdateZone(evt.Read<FleetHaltLifted>().Zone, z => z with { Halted = false });

            case Subjects.FleetState:
                var state = evt.Read<FleetState>();
                trucks = trucks.SetItem(state.TruckId, new TruckView(state.TruckId, state.Type, state.Node, state.Status, state.LoadingPoint, [.. state.Route]));
                return true;

            case Subjects.CrewPosition:
                var crew = evt.Read<CrewPosition>();
                crews = crews.SetItem(crew.CrewId, new CrewView(crew.CrewId, crew.Zone, crew.Headcount));
                return true;

            case Subjects.FleetCommandProposed:
                var proposal = evt.Read<FleetCommand>();
                proposals = proposals.SetItem(proposal.Id, proposal);
                var provenance = proposal.ProposedBy == FleetCommand.Controller ? Provenance.Person : Provenance.Agent;
                routes = routes.Add(new RouteProposal(
                    evt.Id, proposal.Id, proposal.TruckId, [.. proposal.Route], provenance, Origins.LabelOf(evt, provenance), evt.SimTimeMs, RouteVerdict.Pending, null, []));
                return proposal.Route.Count > 0;

            case Subjects.EnvelopeVerdict when evt.Source == SafetyEnvelope.ComponentName:
                var verdict = evt.Read<EnvelopeVerdict>();
                var index = routes.FindLastIndex(r => r.CommandId == verdict.CommandId);
                if (index >= 0)
                {
                    routes = routes.SetItem(index, routes[index] with
                    {
                        Verdict = verdict.Approved ? RouteVerdict.Approved : RouteVerdict.Rejected,
                        VerdictEventId = evt.Id,
                        Rules = [.. verdict.Violations.Select(v => v.Rule).Distinct(StringComparer.Ordinal)],
                    });
                }

                return Judge(verdict, evt.SimTimeMs) || index >= 0;

            default:
                return false;
        }
    }

    // An agent output with a place on the map replaces the earlier callout with the same key.
    private bool Call(BusEvent evt)
    {
        if (Callouts.CalloutOf(evt, marks) is not { } callout || !Callouts.IsZone(callout.Zone))
        {
            return false;
        }

        callouts = callouts.RemoveAll(c => c.Key == callout.Key).Add(callout);
        return true;
    }

    private bool Judge(EnvelopeVerdict verdict, long simTimeMs)
    {
        if (verdict.Approved)
        {
            var open = rejections.Where(r => r.TruckId == verdict.TruckId && !r.Superseded).ToList();
            foreach (var rejection in open)
            {
                rejections = rejections.Replace(rejection, rejection with { Superseded = true });
            }

            return open.Count > 0;
        }

        // The verdict names the command; its route comes from the proposal seen earlier.
        if (!proposals.TryGetValue(verdict.CommandId, out var proposal))
        {
            return false;
        }

        string[] rules = [.. verdict.Violations.Select(v => v.Rule).Distinct(StringComparer.Ordinal)];
        rejections = rejections.Add(new RejectedRoute(verdict.CommandId, verdict.TruckId, [.. proposal.Route], rules, simTimeMs, Superseded: false));
        return true;
    }

    private bool UpdateZone(string zone, Func<ZoneView, ZoneView> update)
    {
        if (!zones.TryGetValue(zone, out var current))
        {
            return false;
        }

        var next = update(current);
        if (next == current)
        {
            return false;
        }

        zones = zones.SetItem(zone, next);
        return true;
    }

    private void Reset()
    {
        run++;
        seen.Clear();
        zones = InitialZones();
        trucks = Empty<TruckView>();
        crews = Empty<CrewView>();
        rejections = [];
        proposals = proposals.Clear();
        marks = marks.Clear();
        callouts = [];
        routes = [];
        latest = null;
    }

    private static ImmutableSortedDictionary<string, ZoneView> InitialZones() =>
        MineLayout.Zones.ToImmutableSortedDictionary(
            z => z,
            z => new ZoneView(z, TarpLevel.Green, LevelSinceSimTimeMs: null, Locked: false, LockReason: null, LockedUntilSimTimeMs: null, Halted: false),
            StringComparer.Ordinal);

    private static ImmutableSortedDictionary<string, T> Empty<T>() => ImmutableSortedDictionary.Create<string, T>(StringComparer.Ordinal);
}
