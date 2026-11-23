using System.Globalization;
using Bahamut.Contracts;
using Bahamut.Scenario;

namespace Bahamut.Presentation;

/// <summary>What an evidence mark on the map stands for.</summary>
public enum MarkKind
{
    Blast,
    Seismic,
    Gas,
    Vibration,

    /// <summary>A crew's position.</summary>
    Crew,

    /// <summary>A survey report on a zone (increment 18g).</summary>
    Survey,

    /// <summary>A near miss: a proximity alert between a truck and a person (increment 25).</summary>
    NearMiss,

    /// <summary>An agent or safety-layer output about a zone (e.g. a risk level another agent builds on).</summary>
    Output,
}

/// <summary>
/// Where an event that agents name as evidence happened (increment 18c). The map draws the mark when a callout
/// names it, or when it is part of the selected evidence chain.
/// </summary>
/// <param name="Glyph">One or two letters drawn in the mark.</param>
/// <param name="Label">Short text for the callout ("seismic M1.8", "fan-4b vibration").</param>
public sealed record EvidenceMark(string Id, MarkKind Kind, string Zone, string Glyph, string Label);

/// <summary>Which agent output a callout shows.</summary>
public enum CalloutKind
{
    /// <summary>Safety Risk's level and score at a zone, with the evidence it fused (above the zone).</summary>
    Risk,

    /// <summary>
    /// A maintenance window, at the equipment's zone (below the zone): "later" for a window at the shift change, "now" when
    /// brought forward, and a person's decision on it once made (increment 18e).
    /// </summary>
    Maintenance,

    /// <summary>A shift roster, at the zone the crew moves to (below the zone).</summary>
    Roster,
}

/// <summary>
/// An agent's output anchored to the object it concerns (increment 18c). The latest callout of a kind per anchor
/// replaces the earlier one. It is fresh for <see cref="MapSnapshot.CalloutFreshMs"/> of simulated time; after that
/// the map hides it until the presenter hovers the zone or selects it.
/// </summary>
/// <param name="Id">The event id of the agent output (the activity column and inbox use the same id).</param>
/// <param name="Lines">Title first, then up to <see cref="MaxDetailLines"/> lines of detail.</param>
/// <param name="Evidence">Event ids the output names as evidence; a risk callout draws a dashed line from each mark.</param>
/// <param name="Alert">Orange or red, or a flagged roster: drawn with a warning edge.</param>
public sealed record MapCallout(string Id, CalloutKind Kind, string Agent, string Zone, IReadOnlyList<string> Lines, IReadOnlyList<string> Evidence, long SimTimeMs, bool Alert)
{
    /// <summary>A newer callout with the same key replaces this one: one risk and one maintenance callout per zone, one roster per crew.</summary>
    public string Key { get; init; } = $"{Kind}:{Zone}";

    public const int MaxDetailLines = 3;

    /// <summary>Characters per detail line (13 px text in a callout <see cref="MapLayout.CalloutWidth"/> wide).</summary>
    public const int LineLength = 32;

    /// <summary>Above the zone (risk) or below it (maintenance, roster).</summary>
    public bool Above => Kind == CalloutKind.Risk;

    /// <summary>
    /// <paramref name="prefix"/> and <paramref name="parts"/> (joined by ", ") wrapped by words into lines of at most
    /// <see cref="LineLength"/> characters (a longer word stands alone); more than <see cref="MaxDetailLines"/> lines
    /// are cut with "…".
    /// </summary>
    public static IReadOnlyList<string> Wrap(string prefix, IEnumerable<string> parts)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        ArgumentNullException.ThrowIfNull(parts);
        var lines = new List<string>();
        var current = "";
        foreach (var word in (prefix + string.Join(", ", parts)).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (current.Length > 0 && current.Length + 1 + word.Length > LineLength)
            {
                lines.Add(current);
                current = word;
            }
            else
            {
                current = current.Length == 0 ? word : $"{current} {word}";
            }
        }

        if (current.Length > 0)
        {
            lines.Add(current);
        }

        return lines.Count <= MaxDetailLines ? lines : [.. lines.Take(MaxDetailLines - 1), lines[MaxDetailLines - 1] + " …"];
    }
}

/// <summary>What the safety envelope said about a proposed route.</summary>
public enum RouteVerdict
{
    /// <summary>No verdict yet.</summary>
    Pending,
    Approved,
    Rejected,
}

/// <summary>
/// A route proposed for a truck by Fleet Dispatch (an agent) or the controller (a person), and the envelope's verdict on
/// it (increment 18c): "the agent proposes, the safety layer disposes" as a picture.
/// </summary>
/// <param name="EventId">The proposal's event id.</param>
/// <param name="VerdictEventId">The verdict's event id, once judged.</param>
/// <param name="Rules">The rules a rejection broke ("E3"); empty otherwise.</param>
public sealed record RouteProposal(
    string EventId,
    string CommandId,
    string TruckId,
    IReadOnlyList<string> Route,
    Provenance Provenance,
    string By,
    long SimTimeMs,
    RouteVerdict Verdict,
    string? VerdictEventId,
    IReadOnlyList<string> Rules)
{
    /// <summary>
    /// The badge on the route in plain words (increment 18f): "✗ next to orange zone" for the first rule broken, "✓ approved",
    /// or "waiting for the safety layer". The rule ids are in <see cref="RuleTooltip"/>.
    /// </summary>
    public string VerdictText => Verdict switch
    {
        RouteVerdict.Rejected => Rules.Count > 0 ? RuleText.Badge(Rules[0]) : "✗ rejected",
        RouteVerdict.Approved => "✓ approved",
        _ => "waiting for the safety layer",
    };

    /// <summary>The safety rules behind the verdict, for a tooltip: "Safety envelope rule E3"; null while waiting.</summary>
    public string? RuleTooltip => Verdict switch
    {
        RouteVerdict.Rejected => $"Safety envelope rule{(Rules.Count > 1 ? "s" : "")} {string.Join(", ", Rules)}",
        RouteVerdict.Approved => $"Safety envelope rules {RuleText.AllChecks}",
        _ => null,
    };
}

/// <summary>Builds marks and callouts from bus events, for <see cref="MineMap"/>.</summary>
internal static class Callouts
{
    // Keeps a label on one line when a callout wraps.
    private const char Nbsp = '\u00A0';

    /// <summary>The evidence mark an event leaves on the map, if it has a place there.</summary>
    public static EvidenceMark? MarkOf(BusEvent evt) => evt.Subject switch
    {
        Subjects.BlastFired when evt.Read<BlastFired>() is var b => new(evt.Id, MarkKind.Blast, b.Zone, "B", $"blast{Nbsp}{b.Zone}"),
        Subjects.SensorSeismic when evt.Read<SeismicEvent>() is var s =>
            new(evt.Id, MarkKind.Seismic, s.NearZone, "S", string.Create(CultureInfo.InvariantCulture, $"seismic{Nbsp}M{s.Magnitude:0.0}")),
        Subjects.SensorGas when evt.Read<GasReading>() is var g =>
            new(evt.Id, MarkKind.Gas, g.Zone, "G", string.Create(CultureInfo.InvariantCulture, $"{g.Gas}{Nbsp}{g.Percent:0.0#}%")),
        Subjects.SensorVentVibration when evt.Read<VentVibration>() is var v => new(evt.Id, MarkKind.Vibration, v.Zone, "F", $"{v.Fan}{Nbsp}vibration"),
        Subjects.CrewPosition when evt.Read<CrewPosition>() is var c => new(evt.Id, MarkKind.Crew, c.Zone, "P", $"{c.CrewId}{Nbsp}({c.Headcount})"),
        Subjects.SurveyReport when evt.Read<SurveyReport>() is var r => new(evt.Id, MarkKind.Survey, r.Zone, "Q", $"survey:{Nbsp}{r.Status}"),
        Subjects.SensorProximity when evt.Read<ProximityAlert>() is var p => new(evt.Id, MarkKind.NearMiss, p.Zone, "N", $"near{Nbsp}miss{Nbsp}{p.TruckId}"),
        Subjects.RiskZone when evt.Read<RiskZone>() is var r =>
            new(evt.Id, MarkKind.Output, r.Zone, "R", $"{r.Zone}{Nbsp}{r.Level.ToString().ToLowerInvariant()}"),
        _ => null,
    };

    /// <summary>The callout an agent output shows on the map, if any.</summary>
    public static MapCallout? CalloutOf(BusEvent evt, IReadOnlyDictionary<string, EvidenceMark> marks)
    {
        switch (evt.Subject)
        {
            case Subjects.RiskZone:
                var risk = evt.Read<RiskZone>();
                var title = $"{Origins.AgentDisplayName(evt.Source)} · {risk.Level.ToString().ToLowerInvariant()}";
                var fused = risk.Evidence.Where(marks.ContainsKey).Select(id => marks[id].Label);
                return new MapCallout(evt.Id, CalloutKind.Risk, evt.Source, risk.Zone, [title, .. MapCallout.Wrap("from: ", fused)], [.. risk.Evidence], evt.SimTimeMs, risk.Level >= TarpLevel.Orange);

            // A booking (increment 23) gets its callout once the envelope has booked it; the agent's proposal alone draws none.
            case Subjects.MaintenanceWindowProposed when evt.Read<MaintenanceWindow>().DecisionType == DecisionType.Autonomous:
                return null;

            case Subjects.MaintenanceWindowBooked:
                var booked = evt.Read<MaintenanceWindow>();
                string[] booking =
                [
                    $"{Origins.AgentDisplayName(booked.Agent)} · {booked.Equipment}",
                    $"booked for {PlainText.When(booked.StartSimTimeMs)[3..]}",
                    $"{SimClock.Format(booked.StartSimTimeMs)} to {SimClock.Format(booked.EndSimTimeMs)}",
                ];
                return new MapCallout(evt.Id, CalloutKind.Maintenance, booked.Agent, booked.Zone, booking, [.. booked.Evidence], evt.SimTimeMs, Alert: false);

            case Subjects.MaintenanceWindowProposed:
                var window = evt.Read<MaintenanceWindow>();
                string[] maintenance =
                [
                    $"{Origins.AgentDisplayName(evt.Source)} · {window.Equipment}",
                    window.BroughtForward ? $"repair now, needs a {window.RequiredQualification}" : "later: at the next shift change",
                    $"{SimClock.Format(window.StartSimTimeMs)} to {SimClock.Format(window.EndSimTimeMs)}",
                ];
                return new MapCallout(evt.Id, CalloutKind.Maintenance, evt.Source, window.Zone, maintenance, [.. window.Evidence], evt.SimTimeMs, window.BroughtForward);

            case Subjects.ShiftRosterProposed:
                var roster = evt.Read<ShiftRosterProposal>();
                string[] lines =
                [
                    $"{Origins.AgentDisplayName(evt.Source)} · {roster.CrewId}",
                    $"{roster.FromZone} → {roster.ToZone}",
                    roster.Members.FirstOrDefault(m => m.FatigueViolation) is { } tired
                        ? $"flag: {tired.Qualification} would work {SimClock.Hours(tired.ProjectedHours)}"
                        : roster.SkillGaps is [var gap, ..] ? $"flag: {PlainText.SkillShort(gap)}"
                        : roster.Violations.Count == 0 ? $"until {SimClock.Format(roster.UntilSimTimeMs)}, no violations" : $"{roster.Violations.Count} flagged",
                ];
                return new MapCallout(evt.Id, CalloutKind.Roster, evt.Source, roster.ToZone, lines, [.. roster.Evidence], evt.SimTimeMs, roster.Violations.Count > 0)
                {
                    Key = $"{CalloutKind.Roster}:{roster.CrewId}",
                };

            default:
                return null;
        }
    }

    /// <summary>
    /// The maintenance callout after a person decided on <paramref name="window"/> (increment 18e): "repair rejected by the
    /// safety officer". It replaces the window's callout and carries the decision's event id.
    /// </summary>
    public static MapCallout Decided(BusEvent decisionEvent, MaintenanceWindow window, string agent)
    {
        ArgumentNullException.ThrowIfNull(decisionEvent);
        ArgumentNullException.ThrowIfNull(window);
        var decision = decisionEvent.Read<HumanDecision>();
        var what = window.BroughtForward ? "repair" : "window";
        var outcome = decision.Outcome == DecisionOutcome.Approved ? "approved" : "rejected";
        var by = decision.Role.Replace('-', ' ');
        string[] lines = [$"{Origins.AgentDisplayName(agent)} · {window.Equipment}", $"{what} {outcome}", $"by the {by}"];
        return new MapCallout(decisionEvent.Id, CalloutKind.Maintenance, agent, window.Zone, lines, [window.Id], decisionEvent.SimTimeMs, Alert: false);
    }

    /// <summary>
    /// The maintenance callout after a person cancelled an agent's booking (increment 23): "booking cancelled by the safety
    /// officer". It replaces the booking's callout and carries the command's event id.
    /// </summary>
    public static MapCallout Cancelled(BusEvent commandEvent, MaintenanceWindow window, string agent)
    {
        ArgumentNullException.ThrowIfNull(commandEvent);
        ArgumentNullException.ThrowIfNull(window);
        var by = commandEvent.Read<HumanCommand>().Role.Replace('-', ' ');
        string[] lines = [$"{Origins.AgentDisplayName(agent)} · {window.Equipment}", "booking cancelled", $"by the {by}"];
        return new MapCallout(commandEvent.Id, CalloutKind.Maintenance, agent, window.Zone, lines, [window.Id], commandEvent.SimTimeMs, Alert: false);
    }

    /// <summary>
    /// The maintenance callout after the envelope withdrew an agent's booking (increment 34): "booking withdrawn by the safety
    /// layer". It replaces the booking's callout and carries the withdrawal's event id.
    /// </summary>
    public static MapCallout Withdrawn(BusEvent withdrawalEvent, MaintenanceWindow window, string agent)
    {
        ArgumentNullException.ThrowIfNull(withdrawalEvent);
        ArgumentNullException.ThrowIfNull(window);
        string[] lines = [$"{Origins.AgentDisplayName(agent)} · {window.Equipment}", "booking withdrawn", "by the safety layer"];
        return new MapCallout(withdrawalEvent.Id, CalloutKind.Maintenance, agent, window.Zone, lines, [window.Id], withdrawalEvent.SimTimeMs, Alert: false);
    }

    public static bool IsZone(string zone) => MineLayout.Zones.Contains(zone);
}
