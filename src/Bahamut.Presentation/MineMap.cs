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

    /// <summary>
    /// Bends in a road, from its first node (<see cref="Road.A"/>) to its second. The road from the decline to the ramp runs
    /// below section-1's box and the callouts below it, so it does not look like a road from section-1, and right of a truck
    /// waiting at the decline. Every other road is a straight line.
    /// </summary>
    private static readonly ImmutableDictionary<(string A, string B), ImmutableArray<MapPoint>> Bends =
        new Dictionary<(string, string), ImmutableArray<MapPoint>>
        {
            [(MineLayout.Decline, "section-5-ramp")] = [new(225, 465)],
        }.ToImmutableDictionary();

    /// <summary>Every node of the road graph, in <see cref="MineLayout.Nodes"/> order.</summary>
    public static IReadOnlyList<string> Nodes => MineLayout.Nodes;

    public static MapPoint PositionOf(string node) =>
        Positions.TryGetValue(node, out var point) ? point : throw new ArgumentException($"No map position for '{node}'.", nameof(node));

    public static bool IsZone(string node) => MineLayout.Zones.Contains(node);

    /// <summary>
    /// The points the road from <paramref name="from"/> to <paramref name="to"/> is drawn through: both nodes and the bends
    /// between them (<see cref="Bends"/>), in driving order.
    /// </summary>
    public static IReadOnlyList<MapPoint> LegPoints(string from, string to)
    {
        ImmutableArray<MapPoint> bends;
        var reversed = false;
        if (!Bends.TryGetValue((from, to), out bends))
        {
            reversed = Bends.TryGetValue((to, from), out bends);
        }

        var between = bends.IsDefault ? [] : reversed ? bends.Reverse() : bends.AsEnumerable();
        return [PositionOf(from), .. between, PositionOf(to)];
    }

    /// <summary>The points along a route, bends included: every leg's <see cref="LegPoints"/>, each node once.</summary>
    public static IReadOnlyList<MapPoint> RoutePoints(IReadOnlyList<string> route)
    {
        ArgumentNullException.ThrowIfNull(route);
        if (route.Count == 0)
        {
            return [];
        }

        return [PositionOf(route[0]), .. route.Zip(route.Skip(1)).SelectMany(leg => LegPoints(leg.First, leg.Second).Skip(1))];
    }

    /// <summary>SVG polyline points through the nodes of a route and the bends of its roads, e.g. "170,300 370,300".</summary>
    public static string Polyline(IReadOnlyList<string> route) =>
        string.Join(' ', RoutePoints(route).Select(p => FormattableString.Invariant($"{p.X:0.#},{p.Y:0.#}")));

    /// <summary>
    /// The point <paramref name="fraction"/> (0 to 1) of the way along the road from <paramref name="from"/> to
    /// <paramref name="to"/>, measured along its bends, and the direction of the road there (a unit vector).
    /// </summary>
    public static (MapPoint Point, double Dx, double Dy) AlongLeg(string from, string to, double fraction)
    {
        var points = LegPoints(from, to);
        var pieces = points.Zip(points.Skip(1)).Select(s => (A: s.First, B: s.Second, Length: Distance(s.First, s.Second))).ToList();
        var remaining = Math.Clamp(fraction, 0, 1) * pieces.Sum(s => s.Length);
        for (var i = 0; i < pieces.Count; i++)
        {
            var (a, b, length) = pieces[i];
            if (remaining <= length || i == pieces.Count - 1)
            {
                var t = length > 0 ? Math.Min(remaining / length, 1) : 0;
                var (dx, dy) = length > 0 ? ((b.X - a.X) / length, (b.Y - a.Y) / length) : (0.0, 0.0);
                return (new MapPoint(a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t)), dx, dy);
            }

            remaining -= length;
        }

        throw new InvalidOperationException("A leg has at least two points.");
    }

    private static double Distance(MapPoint a, MapPoint b) => Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2));

    // The straight pieces a route is drawn with: its legs, split at their bends.
    private static IEnumerable<(MapPoint A, MapPoint B)> Pieces(IReadOnlyList<string> route)
    {
        var points = RoutePoints(route);
        return points.Zip(points.Skip(1)).Select(p => (p.First, p.Second));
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

    /// <summary>
    /// The longest act caption (characters) that fits on one line at the bottom of the map, left of the ramp's box
    /// (increment 18d); a test checks every caption in <c>scenarios/</c>.
    /// </summary>
    public const int CaptionMaxLength = 70;

    /// <summary>Space between two trucks driving side by side on one road (increment 18d), across the road.</summary>
    public const double LaneSpacing = 24;

    /// <summary>
    /// Where every truck is drawn at the snapshot's latest simulated time (increment 18d): a driving truck on its road,
    /// between the two nodes <see cref="TruckMotion.At"/> gives, in its own lane (trucks in id order, so two trucks on the
    /// same road do not cover each other); a truck at a node in that node's slots (<see cref="TruckSlot"/>).
    /// </summary>
    public static IReadOnlyDictionary<string, MapPoint> TruckPoints(MapSnapshot map)
    {
        ArgumentNullException.ThrowIfNull(map);
        var now = map.LatestSimTimeMs ?? long.MinValue;
        var trucks = map.Trucks.OrderBy(t => t.TruckId, StringComparer.Ordinal).ToList();
        var positions = trucks.Select(t => (Truck: t, Position: TruckMotion.At(t, now))).ToList();
        var points = new Dictionary<string, MapPoint>(StringComparer.Ordinal);
        for (var lane = 0; lane < positions.Count; lane++)
        {
            var (truck, position) = positions[lane];
            if (position.To is { } to)
            {
                var (on, dx, dy) = AlongLeg(position.From, to, position.Fraction);
                var offset = (lane - ((positions.Count - 1) / 2.0)) * LaneSpacing;
                points[truck.TruckId] = new MapPoint(on.X - (dy * offset), on.Y + (dx * offset));
            }
        }

        foreach (var atNode in positions.Where(p => p.Position.To is null).GroupBy(p => p.Position.From, StringComparer.Ordinal))
        {
            var here = atNode.ToList();
            for (var i = 0; i < here.Count; i++)
            {
                points[here[i].Truck.TruckId] = TruckSlot(atNode.Key, i, here.Count);
            }
        }

        return points;
    }

    /// <summary>Where every crew with people is drawn: its slot in its zone (<see cref="CrewSlot"/>), crews in id order.</summary>
    public static IReadOnlyDictionary<string, MapPoint> CrewPoints(MapSnapshot map)
    {
        ArgumentNullException.ThrowIfNull(map);
        var points = new Dictionary<string, MapPoint>(StringComparer.Ordinal);
        foreach (var zone in MineLayout.Zones)
        {
            var here = map.CrewsIn(zone);
            for (var i = 0; i < here.Count; i++)
            {
                points[here[i].CrewId] = CrewSlot(zone, i);
            }
        }

        return points;
    }

    /// <summary>How far left of its crew's badge a person's figure stands (increment 22c): left of the crew's name.</summary>
    public const double FigureOffset = 80;

    /// <summary>Space between two figures of one crew.</summary>
    public const double FigureSpacing = 18;

    /// <summary>A figure's place relative to its crew's badge (the view draws it inside the crew, so it walks with it).</summary>
    public static MapPoint FigureOffsetOf(int index) => new(-FigureOffset - (index * FigureSpacing), 0);

    /// <summary>Where every person's figure is drawn (increment 22c): next to their crew's badge (<see cref="CrewPoints"/>).</summary>
    public static IReadOnlyDictionary<string, MapPoint> FigurePoints(MapSnapshot map)
    {
        ArgumentNullException.ThrowIfNull(map);
        var crews = CrewPoints(map);
        var points = new Dictionary<string, MapPoint>(StringComparer.Ordinal);
        foreach (var person in map.People.Where(p => crews.ContainsKey(p.CrewId)))
        {
            var badge = crews[person.CrewId];
            var offset = FigureOffsetOf(person.Index);
            points[person.PersonId] = new MapPoint(badge.X + offset.X, badge.Y + offset.Y);
        }

        return points;
    }

    /// <summary>
    /// Where a one-shot animation plays (increment 18d): the blast ring and the seismic ripple at the zone's centre, a
    /// fan's vibration at its evidence mark, and a gas gauge (100 wide) across the top-right row of marks.
    /// </summary>
    public static MapPoint EffectPoint(MapEffect effect)
    {
        ArgumentNullException.ThrowIfNull(effect);
        var centre = PositionOf(effect.Zone);
        return effect.Kind switch
        {
            MarkKind.Blast or MarkKind.Seismic => centre,
            MarkKind.Gas => new MapPoint(centre.X + 45, centre.Y - (ZoneHeight / 2) + 22),
            _ => MarkPoint(new EvidenceMark(effect.Id, effect.Kind, effect.Zone, "", effect.Label)),
        };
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
    /// level are on the left), a near miss on the left of the middle row (increment 25), a crew at its first badge slot, an
    /// output about a zone at the zone's centre.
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
            MarkKind.NearMiss => new MapPoint(centre.X - 74, centre.Y + 8), // left of the middle: name and level above, trucks below
            MarkKind.Crew => CrewSlot(mark.Zone, 0),
            _ => centre,
        };
    }

    /// <summary>Half the size of a route's verdict badge.</summary>
    public const double BadgeHalfWidth = 96;
    public const double BadgeHalfHeight = 25;

    /// <summary>
    /// Centre of a route's verdict badge: the middle of the route's longest straight piece (a leg, or part of one between bends). A badge there that would cover a zone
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

        var (a, b) = Pieces(route)
            .MaxBy(leg => Math.Pow(leg.B.X - leg.A.X, 2) + Math.Pow(leg.B.Y - leg.A.Y, 2));
        var middle = new MapPoint((a.X + b.X) / 2, (a.Y + b.Y) / 2);
        var covered = MineLayout.Zones.Select(PositionOf).FirstOrDefault(c =>
            Math.Abs(middle.X - c.X) < (ZoneWidth / 2) + BadgeHalfWidth && Math.Abs(middle.Y - c.Y) < (ZoneHeight / 2) + BadgeHalfHeight);
        return covered == default ? middle : middle with { Y = covered.Y - (ZoneHeight / 2) - CalloutGap - BadgeHalfHeight };
    }

    /// <summary>
    /// Top-left corner and height of every callout box (increment 19, from the view's stacking in 18c): per zone, in the
    /// snapshot's order, risk callouts stacked upwards above the zone, the others downwards below it.
    /// </summary>
    public static IReadOnlyDictionary<string, (MapPoint At, double Height)> CalloutBoxes(MapSnapshot map)
    {
        ArgumentNullException.ThrowIfNull(map);
        var boxes = new Dictionary<string, (MapPoint, double)>(StringComparer.Ordinal);
        foreach (var group in map.Callouts.GroupBy(c => c.Zone))
        {
            var above = 0.0;
            var below = 0.0;
            foreach (var callout in group)
            {
                var height = CalloutHeight(callout.Lines.Count);
                boxes[callout.Id] = (CalloutAt(group.Key, callout.Above, height, callout.Above ? above : below), height);
                if (callout.Above)
                {
                    above += height + CalloutGap;
                }
                else
                {
                    below += height + CalloutGap;
                }
            }
        }

        return boxes;
    }

    /// <summary>
    /// Centre of every proposed route's verdict badge (routes with more than one node), in the snapshot's order (increment
    /// 19). Each badge takes the first free place on its route: the middle of its longest leg (<see cref="LabelPoint"/>),
    /// then further along that leg and along the next longest legs; free means it covers no zone box, no road node, no callout, no
    /// badge placed before it, and stays on the map. With no free place it stacks below those places, nearest first, then above them. An approved route that
    /// a newer proposal for the same truck has replaced gets no badge (increment 25: truck-a sent on after a lifted halt).
    /// </summary>
    public static IReadOnlyDictionary<string, MapPoint> BadgePoints(MapSnapshot map)
    {
        ArgumentNullException.ThrowIfNull(map);
        var obstacles = new List<(double X1, double Y1, double X2, double Y2)>();
        obstacles.AddRange(MineLayout.Zones.Select(PositionOf).Select(c => (c.X - (ZoneWidth / 2), c.Y - (ZoneHeight / 2), c.X + (ZoneWidth / 2), c.Y + (ZoneHeight / 2))));
        obstacles.AddRange(CalloutBoxes(map).Values.Select(b => (b.At.X, b.At.Y, b.At.X + CalloutWidth, b.At.Y + b.Height)));
        obstacles.AddRange(Nodes.Where(n => !IsZone(n)).Select(PositionOf).Select(c => (c.X - NodeRadius, c.Y - NodeRadius, c.X + NodeRadius, c.Y + NodeRadius)));

        bool Free(MapPoint p) =>
            p.X - BadgeHalfWidth >= 0 && p.X + BadgeHalfWidth <= Width && p.Y - BadgeHalfHeight >= 0 && p.Y + BadgeHalfHeight <= Height &&
            !obstacles.Any(o => p.X - BadgeHalfWidth < o.X2 + BadgeMargin && p.X + BadgeHalfWidth > o.X1 - BadgeMargin &&
                                p.Y - BadgeHalfHeight < o.Y2 + BadgeMargin && p.Y + BadgeHalfHeight > o.Y1 - BadgeMargin);

        var points = new Dictionary<string, MapPoint>(StringComparer.Ordinal);
        var proposals = map.Proposals;
        bool Replaced(RouteProposal p) =>
            p.Verdict == RouteVerdict.Approved && proposals.Any(q => q.TruckId == p.TruckId && q.SimTimeMs > p.SimTimeMs);

        foreach (var proposal in proposals.Where(p => p.Route.Count > 1 && !Replaced(p)))
        {
            var first = LabelPoint(proposal.Route);
            var places = Candidates(proposal.Route).Prepend(first).ToList();
            var point = places.FirstOrDefault(Free);
            if (point == default)
            {
                // Stacked below the places first, then above them (increment 37: act 6's badges among the earlier acts' callouts),
                // nearest first, the label point before the others.
                var step = (2 * BadgeHalfHeight) + BadgeMargin;
                point = Enumerable.Range(1, 6).SelectMany(i => places.Select(place => place with { Y = place.Y + (i * step) }))
                    .Concat(Enumerable.Range(1, 6).SelectMany(i => places.Select(place => place with { Y = place.Y - (i * step) })))
                    .FirstOrDefault(Free);
                point = point == default ? first : point;
            }

            points[proposal.EventId] = point;
            obstacles.Add((point.X - BadgeHalfWidth, point.Y - BadgeHalfHeight, point.X + BadgeHalfWidth, point.Y + BadgeHalfHeight));
        }

        return points;
    }

    /// <summary>Half the size of the box a badge keeps clear around the crusher and the decline.</summary>
    public const double NodeRadius = 22;

    /// <summary>Space kept between a badge and anything else.</summary>
    public const double BadgeMargin = 4;

    // Places along a route's legs, longest leg first, from its middle outwards.
    private static IEnumerable<MapPoint> Candidates(IReadOnlyList<string> route)
    {
        double[] along = [0.5, 0.3, 0.7, 0.15, 0.85];
        return Pieces(route)
            .OrderByDescending(leg => Math.Pow(leg.B.X - leg.A.X, 2) + Math.Pow(leg.B.Y - leg.A.Y, 2))
            .SelectMany(leg => along.Select(t => new MapPoint(leg.A.X + (t * (leg.B.X - leg.A.X)), leg.A.Y + (t * (leg.B.Y - leg.A.Y)))));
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
    /// <summary>
    /// The role of the person who stopped work here (increment 21), until a person resumes it; null otherwise. From the person's
    /// command, because the lock it causes may be hidden behind another lock of the same zone.
    /// </summary>
    public string? StoppedBy { get; init; }

    /// <summary>"orange since T+00:12:00", or just "green" for a zone never reported.</summary>
    public string LevelText => LevelSinceSimTimeMs is { } since
        ? $"{Level.ToString().ToLowerInvariant()} since {SimClock.Format(since)}"
        : Level.ToString().ToLowerInvariant();
}

/// <summary>One truck: where it was last reported (the last node passed, decision 0003) and what it does.</summary>
/// <param name="CommandId">The approved command it drives (null for the scenario's start route).</param>
/// <param name="DepartedSimTimeMs">
/// When it started its current route, while driving (increment 18d): the time of the first <c>fleet.state</c> with this
/// route and command, which is when the fleet simulator started it. Null when it is not driving.
/// </param>
public sealed record TruckView(
    string TruckId,
    TruckType Type,
    string Node,
    TruckStatus Status,
    string LoadingPoint,
    IReadOnlyList<string> Route,
    string? CommandId = null,
    long? DepartedSimTimeMs = null)
{
    /// <summary>Stopped by the safety layer or waiting for a person: not working where it is drawn.</summary>
    public bool IsStopped => Status is TruckStatus.Halted or TruckStatus.ManualDispatch or TruckStatus.FailSafe;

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
/// <param name="Effects">World events that animate once on the map (increment 18d), oldest first.</param>
/// <param name="Caption">The act caption at the bottom of the map, if the simulator sent one this run.</param>
public sealed record MapSnapshot(
    int Run,
    IReadOnlyList<ZoneView> Zones,
    IReadOnlyList<TruckView> Trucks,
    IReadOnlyList<CrewView> Crews,
    IReadOnlyList<RejectedRoute> Rejections,
    long? LatestSimTimeMs,
    IReadOnlyList<MapCallout> Callouts,
    IReadOnlyList<RouteProposal> Proposals,
    IReadOnlyDictionary<string, EvidenceMark> Marks,
    IReadOnlyList<MapEffect> Effects,
    MapCaption? Caption)
{
    /// <summary>How long an event's animation stays on the map (simulated time); it plays once when it appears.</summary>
    public static readonly long EffectWindowMs = SimClock.Minutes(1);

    /// <summary>The effects still on the map at the latest simulated time.</summary>
    public IReadOnlyList<MapEffect> RecentEffects => [.. Effects.Where(e => LatestSimTimeMs is not { } now || now - e.SimTimeMs < EffectWindowMs)];

    /// <summary>People drawn as figures at their crew's badge (increment 22c), crews in id order; only crews with people.</summary>
    public IReadOnlyList<PersonFigure> People { get; init; } = [];

    /// <summary>Lines from an open window's callout to the person it needs (increment 22c); each names a figure in <see cref="People"/>.</summary>
    public IReadOnlyList<PersonLine> PersonLines { get; init; } = [];

    public PersonFigure? Person(string personId) => People.FirstOrDefault(p => p.PersonId == personId);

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
/// <para>It shows only what was reported, plus what follows from it deterministically: a driving truck moves along its
/// route at the simulator's speed (<see cref="TruckMotion"/>, increment 18d), zones never reported on <c>risk.zone</c>
/// are green (as the envelope assumes), and a lock shows until its release arrives.</para>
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
    private ImmutableDictionary<string, (MaintenanceWindow Window, string Agent)> windows = ImmutableDictionary.Create<string, (MaintenanceWindow, string)>(StringComparer.Ordinal);

    // Bookings the envelope withdrew (increment 34): the window Maintenance then hands to a person keeps the withdrawal's callout.
    private ImmutableHashSet<string> withdrawnBookings = ImmutableHashSet.Create<string>(StringComparer.Ordinal);
    private ImmutableList<RouteProposal> routes = [];
    private ImmutableDictionary<string, BusEvent> legs = ImmutableDictionary.Create<string, BusEvent>(StringComparer.Ordinal);
    private ImmutableList<MapEffect> effects = [];
    private ImmutableSortedDictionary<string, IReadOnlyList<CrewMember>> members = Empty<IReadOnlyList<CrewMember>>();
    private ImmutableSortedDictionary<string, (ShiftRosterProposal Roster, string EventId)> rosters = Empty<(ShiftRosterProposal, string)>();
    private ImmutableList<(MaintenanceWindow Window, string EventId)> forward = [];
    private MapCaption? caption;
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
                var people = Figures();
                return new MapSnapshot(run, [.. zones.Values], [.. trucks.Values], [.. crews.Values], rejections, latest, callouts, routes, marks, effects, caption)
                {
                    People = people,
                    PersonLines = [.. Lines(people)],
                };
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
            var animated = Animate(evt);
            changed = Apply(evt) | called | animated || (evt.Subject == Subjects.SimTick && before != latest); // a tick moves the clock and the trucks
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

            // A truck's own halt (rule X6 ahead) closes no zone; the truck shows it as stopped.
            case Subjects.FleetHalt when evt.Read<FleetHalt>() is { TruckId: null } halt:
                return UpdateZone(halt.Zone, z => z with { Halted = true });

            case Subjects.HumanCommand when HumanCommand.FromPerson(evt) is { Kind: HumanCommand.StopWork or HumanCommand.ResumeWork, Zone: { } zone } person:
                return UpdateZone(zone, z => z with { StoppedBy = person.Kind == HumanCommand.StopWork ? person.Role : null });

            case Subjects.FleetHaltLifted when evt.Read<FleetHaltLifted>() is { TruckId: null } lift:
                return UpdateZone(lift.Zone, z => z with { Halted = false });

            case Subjects.FleetState:
                var state = evt.Read<FleetState>();
                trucks = trucks.SetItem(state.TruckId, new TruckView(
                    state.TruckId, state.Type, state.Node, state.Status, state.LoadingPoint, [.. state.Route], state.CommandId, DepartedAt(state, evt.SimTimeMs)));
                return true;

            case Subjects.SimCaption:
                var simCaption = evt.Read<SimCaption>();
                caption = new MapCaption(simCaption.Text, evt.SimTimeMs, simCaption.EndCard is { Count: > 0 } card ? [.. card] : null);
                return true;

            case Subjects.CrewPosition:
                var crew = evt.Read<CrewPosition>();
                crews = crews.SetItem(crew.CrewId, new CrewView(crew.CrewId, crew.Zone, crew.Headcount));
                if (crew.Members is { } people)
                {
                    members = members.SetItem(crew.CrewId, [.. people]);
                }

                return true;

            case Subjects.ShiftRosterProposed:
                var roster = evt.Read<ShiftRosterProposal>();
                rosters = rosters.SetItem(roster.CrewId, (roster, evt.Id));
                return true;

            // A haul-cycle leg (increment 26a) is routine: it shows on the map only when the envelope rejects it (below).
            case Subjects.FleetCommandProposed when evt.Read<FleetCommand>() is { ProposedBy: HaulCycle.Proposer } leg:
                proposals = proposals.SetItem(leg.Id, leg);
                legs = legs.SetItem(leg.Id, evt);
                return false;

            case Subjects.FleetCommandProposed:
                var proposal = evt.Read<FleetCommand>();
                proposals = proposals.SetItem(proposal.Id, proposal);
                var provenance = proposal.ProposedBy == FleetCommand.Controller ? Provenance.Person : Provenance.Agent;
                routes = routes.Add(new RouteProposal(
                    evt.Id, proposal.Id, proposal.TruckId, [.. proposal.Route], provenance, Origins.LabelOf(evt, provenance), evt.SimTimeMs, RouteVerdict.Pending, null, []));
                return proposal.Route.Count > 0;

            case Subjects.EnvelopeVerdict when evt.Source == SafetyEnvelope.ComponentName:
                var verdict = evt.Read<EnvelopeVerdict>();
                if (legs.TryGetValue(verdict.CommandId, out var legEvent))
                {
                    legs = legs.Remove(verdict.CommandId);
                    if (verdict.Approved)
                    {
                        return false;
                    }

                    var rejectedLeg = legEvent.Read<FleetCommand>();
                    routes = routes.Add(new RouteProposal(
                        legEvent.Id, rejectedLeg.Id, rejectedLeg.TruckId, [.. rejectedLeg.Route], Provenance.World, Origins.LabelOf(legEvent, Provenance.World), legEvent.SimTimeMs, RouteVerdict.Pending, null, []));
                }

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

    // The fleet simulator reports a truck when it starts a route and at every node it passes, with the same route and
    // command: the first report of a route is its start (the simulator starts a route when the command arrives).
    private long? DepartedAt(FleetState state, long simTimeMs)
    {
        if (state.Status != TruckStatus.EnRoute)
        {
            return null;
        }

        return trucks.TryGetValue(state.TruckId, out var previous) &&
               previous is { Status: TruckStatus.EnRoute, DepartedSimTimeMs: { } departed } &&
               previous.CommandId == state.CommandId &&
               previous.Route.SequenceEqual(state.Route, StringComparer.Ordinal)
            ? departed
            : simTimeMs;
    }

    // A blast, a seismic event, a fan's vibration or a gas reading in a zone animates once.
    private bool Animate(BusEvent evt)
    {
        if (Callouts.MarkOf(evt) is not { Kind: MarkKind.Blast or MarkKind.Seismic or MarkKind.Vibration or MarkKind.Gas } mark || !Callouts.IsZone(mark.Zone))
        {
            return false;
        }

        double? level = mark.Kind == MarkKind.Gas ? evt.Read<GasReading>().Percent / MethaneTarp.Orange : null;
        effects = effects.Add(new MapEffect(evt.Id, mark.Kind, mark.Zone, evt.SimTimeMs, mark.Label, level));
        return true;
    }

    // An agent output with a place on the map replaces the earlier callout with the same key; so does a person's decision
    // on a maintenance window (increment 18e).
    private bool Call(BusEvent evt)
    {
        if (evt.Subject == Subjects.MaintenanceWindowProposed)
        {
            var window = evt.Read<MaintenanceWindow>();
            windows = windows.SetItem(window.Id, (window, evt.Source));
            if (window.Supersedes is { } replaced && withdrawnBookings.Contains(replaced))
            {
                return false;
            }

            forward = forward.RemoveAll(f => f.Window.Id == window.Supersedes || f.Window.Id == window.Id);
            if (window.BroughtForward)
            {
                forward = forward.Add((window, evt.Id));
            }
        }
        else if (evt.Subject == Subjects.MaintenanceWindowWithdrawn)
        {
            withdrawnBookings = withdrawnBookings.Add(evt.Read<MaintenanceWithdrawal>().WindowId);
        }
        else if (evt.Subject == Subjects.HumanDecision)
        {
            var decidedId = evt.Read<HumanDecision>().RecommendationId;
            forward = forward.RemoveAll(f => f.Window.Id == decidedId); // decided: the line goes, the callout says the outcome
        }

        var callout = evt.Subject == Subjects.HumanDecision && windows.TryGetValue(evt.Read<HumanDecision>().RecommendationId, out var decided)
            ? Callouts.Decided(evt, decided.Window, decided.Agent)
            : HumanCommand.FromPerson(evt) is { Kind: HumanCommand.CancelBooking, Item: { } item } && windows.TryGetValue(item, out var cancelled)
                ? Callouts.Cancelled(evt, cancelled.Window, cancelled.Agent)
                : evt.Subject == Subjects.MaintenanceWindowWithdrawn && windows.TryGetValue(evt.Read<MaintenanceWithdrawal>().WindowId, out var withdrawn)
                    ? Callouts.Withdrawn(evt, withdrawn.Window, withdrawn.Agent)
                    : Callouts.CalloutOf(evt, marks);
        if (callout is null || !Callouts.IsZone(callout.Zone))
        {
            return false;
        }

        callouts = callouts.RemoveAll(c => c.Key == callout.Key).Add(callout);
        return true;
    }

    // Every crew member with a figure (People.HasFigure), at their crew while it has people, with the latest roster's flag.
    private IReadOnlyList<PersonFigure> Figures()
    {
        var figures = new List<PersonFigure>();
        foreach (var crew in crews.Values.Where(c => c.Headcount > 0))
        {
            var flagged = rosters.TryGetValue(crew.CrewId, out var roster)
                ? roster.Roster.Members.Where(m => m.FatigueViolation).ToDictionary(m => m.PersonId, StringComparer.Ordinal)
                : [];
            var index = 0;
            foreach (var member in members.GetValueOrDefault(crew.CrewId, []).Where(m => People.HasFigure(m.Qualification)))
            {
                var flag = flagged.GetValueOrDefault(member.Id);
                figures.Add(new PersonFigure(
                    member.Id, crew.CrewId, member.Qualification, People.Name(crew.CrewId, member.Qualification), index++,
                    flag is null ? null : SimClock.Hours(flag.ProjectedHours), flag is null ? null : roster.EventId));
            }
        }

        return figures;
    }

    // An open window brought forward draws a line to the person it needs, if that person has a figure on the map.
    private IEnumerable<PersonLine> Lines(IReadOnlyList<PersonFigure> people) =>
        from f in forward
        let needed = People.NeededBy(f.Window, rosters.Values.Select(r => r.Roster))
        where needed is not null && people.Any(p => p.PersonId == needed.Value.Member.PersonId)
        select new PersonLine(f.EventId, f.Window.Id, needed.Value.Member.PersonId, People.NeedsLabel(f.Window.RequiredQualification));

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
        windows = windows.Clear();
        withdrawnBookings = withdrawnBookings.Clear();
        routes = [];
        legs = legs.Clear();
        effects = [];
        members = members.Clear();
        rosters = rosters.Clear();
        forward = [];
        caption = null;
        latest = null;
    }

    private static ImmutableSortedDictionary<string, ZoneView> InitialZones() =>
        MineLayout.Zones.ToImmutableSortedDictionary(
            z => z,
            z => new ZoneView(z, TarpLevel.Green, LevelSinceSimTimeMs: null, Locked: false, LockReason: null, LockedUntilSimTimeMs: null, Halted: false),
            StringComparer.Ordinal);

    private static ImmutableSortedDictionary<string, T> Empty<T>() => ImmutableSortedDictionary.Create<string, T>(StringComparer.Ordinal);
}
