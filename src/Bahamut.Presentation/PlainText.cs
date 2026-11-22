using System.Globalization;
using System.Text.RegularExpressions;
using Bahamut.Contracts;
using Bahamut.Safety.Envelope;
using Bahamut.Safety.ExclusionZone;

namespace Bahamut.Presentation;

/// <summary>
/// The safety rules in plain words for the control room (increment 18f, <c>docs/storyboard.md</c> "On-screen language").
/// Rule ids stay in <c>/log</c> and as a tooltip; the control room shows these texts.
/// </summary>
public static partial class RuleText
{
    /// <summary>The safety envelope's approval: no rule broken.</summary>
    public const string AllChecks = "E1–E6";

    /// <summary>The safety envelope's approval of a booking (increment 23): no maintenance rule broken.</summary>
    public const string BookingChecks = "E8–E10";

    private static readonly Dictionary<string, string> Plain = new(StringComparer.Ordinal)
    {
        [EnvelopeRules.E1] = "runs through a locked zone",
        [EnvelopeRules.E2] = "enters an orange zone (or red)",
        [EnvelopeRules.E3] = "runs next to an orange zone",
        [EnvelopeRules.E4] = "cannot be checked safely",
        [EnvelopeRules.E6] = "its agent is switched off",
        [EnvelopeRules.E7] = "enters a zone with people",
        [EnvelopeRules.E11] = "enters a halted zone",
        [EnvelopeRules.E8] = "books work in a locked zone",
        [EnvelopeRules.E9] = "books work in an orange zone (or red)",
        [EnvelopeRules.E10] = "people work there during the window",
        ["X1"] = "locked for 30 min after a blast",
        ["X2"] = "closed to autonomous trucks after a seismic event",
        ["X4"] = "locked and closed to autonomous trucks: flammable gas",
        ["X5"] = "open to autonomous trucks again",
        ["X6"] = "people and an autonomous truck in the same zone, or close to it",
        ["X7"] = "work stopped by a person; only a person resumes it",
        [AllChecks] = "passes every safety check",
        [BookingChecks] = "passes every safety check for a booking",
    };

    private static readonly Dictionary<string, string> Badges = new(StringComparer.Ordinal)
    {
        [EnvelopeRules.E1] = "✗ through locked zone",
        [EnvelopeRules.E2] = "✗ into orange zone",
        [EnvelopeRules.E3] = "✗ next to orange zone",
        [EnvelopeRules.E4] = "✗ cannot be checked",
        [EnvelopeRules.E6] = "✗ agent switched off",
        [EnvelopeRules.E7] = "✗ into zone with people",
        [EnvelopeRules.E11] = "✗ into halted zone",
    };

    /// <summary>Every rule with a text: the envelope's (E1–E4, E6, E7, E11), the exclusion zone controller's (X1, X2, X4–X7) and the approval.</summary>
    public static IReadOnlyCollection<string> Rules => Plain.Keys;

    /// <summary>The plain text of a rule, e.g. "runs next to an orange zone" for E3; null for an unknown rule.</summary>
    public static string? Of(string rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return Plain.GetValueOrDefault(rule);
    }

    /// <summary>
    /// What a broken rule means for this route, naming the zone: "runs next to orange section-4" (E3), "enters orange
    /// section-4" (E2), "runs through locked section-3" (E1), "enters section-1, where people work" (E7); the rule's plain
    /// text for any other.
    /// </summary>
    public static string Of(RuleViolation violation)
    {
        ArgumentNullException.ThrowIfNull(violation);
        var match = violation.Rule switch
        {
            EnvelopeRules.E1 => Locked().Match(violation.Detail),
            EnvelopeRules.E2 => AtLevel().Match(violation.Detail),
            EnvelopeRules.E3 => Adjacent().Match(violation.Detail),
            EnvelopeRules.E7 => People().Match(violation.Detail),
            EnvelopeRules.E11 => Halted().Match(violation.Detail),
            EnvelopeRules.E8 => Locked().Match(violation.Detail),
            EnvelopeRules.E9 => AtLevel().Match(violation.Detail),
            EnvelopeRules.E10 => People().Match(violation.Detail),
            EnvelopeRules.E4 => Untrusted().Match(violation.Detail),
            _ => Match.Empty,
        };
        return (violation.Rule, match.Success) switch
        {
            (EnvelopeRules.E1, true) => $"runs through locked {match.Groups["zone"].Value}",
            (EnvelopeRules.E2, true) => $"enters {match.Groups["level"].Value} {match.Groups["zone"].Value}",
            (EnvelopeRules.E3, true) => $"runs next to {match.Groups["level"].Value} {match.Groups["zone"].Value}",
            (EnvelopeRules.E7, true) => $"enters {match.Groups["zone"].Value}, where people work",
            (EnvelopeRules.E11, true) => $"enters halted {match.Groups["zone"].Value}",
            (EnvelopeRules.E8, true) => $"{match.Groups["zone"].Value} is locked",
            (EnvelopeRules.E9, true) => $"{match.Groups["zone"].Value} is {match.Groups["level"].Value}",
            (EnvelopeRules.E10, true) => $"people work in {match.Groups["zone"].Value} during the window",
            (EnvelopeRules.E4, true) when match.Groups["all"].Success => "cannot be checked: all agents are switched off",
            (EnvelopeRules.E4, true) => match.Groups["off"].Success
                ? $"cannot be checked: {Origins.AgentDisplayName(EnvelopeRules.RiskSource)} is switched off"
                : $"cannot be checked: no sign of life from {Origins.AgentDisplayName(EnvelopeRules.RiskSource)}",
            _ => Of(violation.Rule) ?? "breaks a safety rule",
        };
    }

    /// <summary>The verdict badge on the map for a rejection that broke <paramref name="rule"/>: "✗ next to orange zone".</summary>
    public static string Badge(string rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return Badges.GetValueOrDefault(rule, "✗ rejected");
    }

    [GeneratedRegex(@"^(?<zone>\S+) is locked$")]
    private static partial Regex Locked();

    [GeneratedRegex(@"^(?<zone>\S+) is halted$")]
    private static partial Regex Halted();

    [GeneratedRegex(@"^(?<zone>\S+) is at (?<level>\S+)$")]
    private static partial Regex AtLevel();

    [GeneratedRegex(@"^\S+ is adjacent to (?<zone>\S+) at (?<level>\S+)$")]
    private static partial Regex Adjacent();

    [GeneratedRegex(@"^(?<zone>\S+) has people")]
    private static partial Regex People();

    // E4 on untrusted risk levels (increments 20, 21): "safety-risk is switched off, ...", "no sign of life from safety-risk ..."
    // or "all agents are switched off, safety-risk too, ...".
    [GeneratedRegex(@"^(?:(?<off>safety-risk is switched off)|(?<all>all agents are switched off)|no sign of life from safety-risk)")]
    private static partial Regex Untrusted();
}

/// <summary>
/// Plain, short texts for the control room (increment 18f): one line, no rule ids, event ids or scores, levels as words.
/// <see cref="EventText.Describe"/> stays the technical text for <c>/log</c> and the kernel table.
/// </summary>
public static class PlainText
{
    /// <summary>
    /// One line for an event. <paramref name="subjectOf"/> resolves an evidence id to its event's subject, so a risk level
    /// can name its causes ("section-4 is orange: blast, fan and seismic event together"); without it, no causes.
    /// </summary>
    public static string Short(BusEvent evt, Func<string, string?>? subjectOf = null)
    {
        ArgumentNullException.ThrowIfNull(evt);
        return evt.Subject switch
        {
            Subjects.CrewPosition when evt.Read<CrewPosition>() is var c => $"{c.CrewId} ({c.Headcount} people) in {c.Zone}",
            Subjects.BlastFired => $"Blast in {evt.Read<BlastFired>().Zone}",
            Subjects.SensorSeismic when evt.Read<SeismicEvent>() is var s => Inv($"Seismic event, magnitude {s.Magnitude:0.0}, near {s.NearZone}"),
            Subjects.SensorVentVibration when evt.Read<VentVibration>() is var v => $"{v.Fan} vibration {v.Trend} in {v.Zone}",
            Subjects.SensorGas when evt.Read<GasReading>() is var g => Inv($"Methane at {g.Percent:0.0#}% in {g.Zone}"),
            Subjects.SensorProximity when evt.Read<ProximityAlert>() is var p => Inv($"Near miss: a person {p.Metres:0.#} m from {p.TruckId} in {Place(p.Zone)}"),
            Subjects.SurveyReport when evt.Read<SurveyReport>() is var r => r.Status == SurveyReport.Cleared
                ? $"Survey report: {r.Zone} cleared for re-entry"
                : $"Survey report: {r.Zone} {r.Status}",
            Subjects.FleetState when evt.Read<FleetState>() is var f => f.Status switch
            {
                TruckStatus.EnRoute when f.Loaded => $"{f.TruckId} at {Place(f.Node)}, hauling a load to {Place(f.Route[^1])}",
                TruckStatus.EnRoute => $"{f.TruckId} at {Place(f.Node)}, driving to {f.Route[^1]}",
                TruckStatus.Loading => $"{f.TruckId} loading at {Place(f.Node)}",
                TruckStatus.Dumping => $"{f.TruckId} dumping at {Place(f.Node)}",
                TruckStatus.ManualDispatch => $"{f.TruckId} waits for a person at {Place(f.Node)}",
                TruckStatus.Halted => $"{f.TruckId} stopped at {Place(f.Node)}",
                TruckStatus.FailSafe => $"{f.TruckId} stopped at {Place(f.Node)}: no signal from the safety layer",
                _ => $"{f.TruckId} at {Place(f.Node)}",
            },
            Subjects.ZoneLock when evt.Read<ZoneLock>() is var l => (l.Locked, l.Reason) switch
            {
                (true, ExclusionZoneRules.BlastReentry) => $"{l.Zone} locked for 30 min after the blast",
                (true, var r) when Origins.ByPerson(r) => $"{l.Zone} locked: work stopped by the {RoleOf(r)}",
                (true, _) => $"{l.Zone} locked: flammable gas",
                (false, ExclusionZoneRules.ReentryWindowElapsed) => $"{l.Zone} open again after the blast",
                (false, var r) when Origins.ByPerson(r) => $"{l.Zone} open again: work resumed by the {RoleOf(r)}",
                (false, _) => $"{l.Zone} open again: methane back down",
            },
            Subjects.FleetHalt when evt.Read<FleetHalt>() is { TruckId: { } truck } h && ExclusionZoneRules.IsProximity(h.Reason) =>
                $"{truck} stopped at {Place(h.Zone)}: a person close by",
            Subjects.FleetHalt when evt.Read<FleetHalt>() is { TruckId: { } truck } h =>
                $"{truck} stopped before {ExclusionZoneRules.ZoneAhead(h.Reason) ?? "a zone"} (people there)",
            Subjects.FleetHaltLifted when evt.Read<FleetHaltLifted>() is { TruckId: { } truck } l && l.Reason.StartsWith(ExclusionZoneRules.NoProximityAlert, StringComparison.Ordinal) =>
                Inv($"{truck} may drive on (no alert for {ExclusionZoneRules.ProximityQuietWindow / 60_000} min)"),
            Subjects.FleetHaltLifted when evt.Read<FleetHaltLifted>() is { TruckId: { } truck } =>
                $"{truck} may drive on (people gone)",
            Subjects.FleetHalt when evt.Read<FleetHalt>() is var h => h.Reason switch
            {
                var r when r.StartsWith("seismic", StringComparison.Ordinal) => $"{h.Zone} closed to autonomous trucks (seismic event)",
                var r when r.StartsWith(ExclusionZoneRules.PeopleAndTruck, StringComparison.Ordinal) => $"{h.Zone} closed to autonomous trucks (people there)",
                var r when Origins.ByPerson(r) => $"{h.Zone} closed to autonomous trucks (work stopped)",
                _ => $"{h.Zone} closed to autonomous trucks (methane)",
            },
            Subjects.FleetHaltLifted when evt.Read<FleetHaltLifted>() is var l => l.Reason switch
            {
                var r when r.StartsWith("methane", StringComparison.Ordinal) => $"{l.Zone} open to autonomous trucks again (methane down)",
                var r when r.StartsWith(ExclusionZoneRules.NoPeople, StringComparison.Ordinal) => $"{l.Zone} open to autonomous trucks again (people gone)",
                var r when Origins.ByPerson(r) => $"{l.Zone} open to autonomous trucks again (work resumed)",
                _ => $"{l.Zone} open to autonomous trucks again (quiet for 30 min)",
            },
            Subjects.FleetCommandProposed when evt.Read<FleetCommand>() is var c => c.Route.Count <= 1
                ? $"Stop {c.TruckId}"
                : $"Route {Via(c.Route)}to {c.Route[^1]}",
            Subjects.FleetCommandApproved when evt.Read<FleetCommand>() is var c => $"{c.TruckId} cleared to drive to {c.Route[^1]}",
            Subjects.EnvelopeVerdict when evt.Read<EnvelopeVerdict>() is var v => v.Approved ? "Route approved" : $"Route rejected, {Reasons(v)}",
            Subjects.FleetRecommendation when evt.Read<FleetRecommendation>() is var r => $"No safe route for {r.TruckId}: a person takes over",
            Subjects.FleetAdvice when evt.Read<FleetAdvice>() is var a => $"Advice to {a.TruckId}'s driver: load at {a.LoadingPoint}",
            Subjects.MaintenanceWindowProposed when evt.Read<MaintenanceWindow>() is { DecisionType: DecisionType.Autonomous } m =>
                $"Books service of {m.Equipment} {When(m.StartSimTimeMs)}",
            Subjects.MaintenanceVerdict when evt.Read<MaintenanceVerdict>() is var v => v.Approved
                ? $"Booked: service {v.Equipment} {When(v.StartSimTimeMs)}"
                : $"Service {v.Equipment} {When(v.StartSimTimeMs)}: not booked, {(v.Violations.Count == 0 ? "breaks a safety rule" : RuleText.Of(v.Violations[0]))}",
            Subjects.MaintenanceWindowBooked when evt.Read<MaintenanceWindow>() is var m => $"Booked: service {m.Equipment} {When(m.StartSimTimeMs)}",
            Subjects.MaintenanceWindowWithdrawn when evt.Read<MaintenanceWithdrawal>() is var w =>
                $"Booking withdrawn: service {w.Equipment} {When(w.StartSimTimeMs)}, {(w.Violations.Count == 0 ? "breaks a safety rule" : RuleText.Of(w.Violations[0]))}",
            Subjects.MaintenanceWindowProposed when evt.Read<MaintenanceWindow>() is var m => m.BroughtForward
                ? $"Repair {m.Equipment} now, needs a {m.RequiredQualification}"
                : $"Service {m.Equipment} at the next shift change",
            Subjects.ShiftRosterProposed when evt.Read<ShiftRosterProposal>() is var r =>
                $"{r.CrewId} to {r.ToZone} for the rest of the shift{(Flagged(r) is { } who ? $"; flags the {who}" : r.SkillGaps is [var gap, ..] ? $"; flags: {SkillShort(gap)}" : "")}",
            Subjects.RiskZone when evt.Read<RiskZone>() is var r => RiskLine(r, evt.Evidence(), subjectOf),
            Subjects.RiskRecommendation when evt.Read<RiskRecommendation>() is var r => $"Withdraw everyone from {r.Zone}",
            Subjects.HumanDecision when evt.Read<HumanDecision>() is var d => $"{Outcome(d.Outcome)} {WhatWasDecided(d.RecommendationId)}",
            Subjects.HumanCommand when evt.Read<HumanCommand>() is var c => Command(c),
            Subjects.Control when evt.Read<ControlCommand>() is var c => c.Target is null ? c.Action : $"{c.Action} {Origins.AgentDisplayName(c.Target)}",
            Subjects.SimStatus when evt.Read<SimStatus>() is var s => s.State switch
            {
                SimState.Waiting => $"Waiting for the {s.WaitingForRole?.Replace('-', ' ')}",
                SimState.Paused => "Paused",
                _ => $"Simulator {s.State.ToString().ToLowerInvariant()}",
            },
            Subjects.SimCaption => evt.Read<SimCaption>().Text,
            Subjects.SimControl when evt.Read<SimControl>() is var c => $"Presenter: {c.Action}",
            Subjects.SimTick => "Clock tick",
            var subject when Subjects.IsKillSwitch(subject, out var agent) =>
                $"{Origins.AgentDisplayName(agent)} switched {(evt.Read<ControlCommand>().SwitchesOff ? "off" : "back on")}",
            _ => EventText.ShortSubject(evt.Subject),
        };
    }

    /// <summary>
    /// The route between its first and last node in words, with a trailing space: "via the ramp ", "via section-1 ", or
    /// nothing for a direct route. The crusher and the decline are the trunk every route takes, so they are left out.
    /// </summary>
    public static string Via(IReadOnlyList<string> route)
    {
        ArgumentNullException.ThrowIfNull(route);
        var between = route.Skip(1).SkipLast(1).Where(n => n is not (MineLayout.Crusher or MineLayout.Decline)).Select(Place).ToList();
        return between.Count switch
        {
            0 => "",
            > 2 => $"via {between[0]} and {between.Count - 1} more ", // the long way round stays one line (increment 19)
            _ => $"via {Join(between)} ",
        };
    }

    /// <summary>
    /// A proposal and its verdict as one line (increment 18f): "Route via the ramp: rejected, runs next to orange section-4",
    /// "Route via section-1 to section-2: approved".
    /// </summary>
    public static string WithVerdict(FleetCommand proposal, EnvelopeVerdict verdict)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        ArgumentNullException.ThrowIfNull(verdict);
        if (proposal.Route.Count <= 1)
        {
            return $"Stop {proposal.TruckId}: {(verdict.Approved ? "approved" : $"rejected, {Reasons(verdict)}")}";
        }

        var via = Via(proposal.Route);
        return verdict.Approved
            ? $"Route {via}to {proposal.Route[^1]}: approved"
            : $"Route {(via.Length > 0 ? via.TrimEnd() : $"to {proposal.Route[^1]}")}: rejected, {Reasons(verdict)}";
    }

    /// <summary>
    /// What the evidence of a risk level or recommendation shows, in a fixed order: "blast, fan and seismic event"; crews
    /// and outputs of other components are left out. Empty if nothing is known.
    /// </summary>
    public static string Causes(IEnumerable<string> evidence, Func<string, string?>? subjectOf)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        if (subjectOf is null)
        {
            return "";
        }

        var subjects = evidence.Select(subjectOf).OfType<string>().ToHashSet(StringComparer.Ordinal);
        string[] causes =
        [
            .. new (string Subject, string Name)[]
            {
                (Subjects.BlastFired, "blast"),
                (Subjects.SensorVentVibration, "fan"),
                (Subjects.SensorGas, "methane"),
                (Subjects.SensorSeismic, "seismic event"),
                (Subjects.SensorProximity, "near miss"),
            }.Where(c => subjects.Contains(c.Subject)).Select(c => c.Name),
        ];
        return Join(causes);
    }

    /// <summary>"a", "a and b", "a, b and c".</summary>
    public static string Join(IReadOnlyList<string> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        return parts.Count switch
        {
            0 => "",
            1 => parts[0],
            _ => $"{string.Join(", ", parts.Take(parts.Count - 1))} and {parts[^1]}",
        };
    }

    /// <summary>A node as people say it: "the ramp", "the decline", "the crusher", or the section's name.</summary>
    public static string Place(string node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return node switch
        {
            "section-5-ramp" => "the ramp",
            MineLayout.Decline => "the decline",
            MineLayout.Crusher => "the crusher",
            _ => node,
        };
    }

    /// <summary>The qualification of the first flagged person in a roster ("fitter"), or null.</summary>
    public static string? Flagged(ShiftRosterProposal roster)
    {
        ArgumentNullException.ThrowIfNull(roster);
        return roster.Members.FirstOrDefault(m => m.FatigueViolation)?.Qualification;
    }

    /// <summary>A skill the shift lacks, short (increment 24): "no fitter on shift", "no supervisor in section-1".</summary>
    public static string SkillShort(SkillGap gap)
    {
        ArgumentNullException.ThrowIfNull(gap);
        return gap.Rule == SkillGap.SupervisorRule ? $"no {gap.Qualification} in {gap.Zone}" : $"no {gap.Qualification} on shift";
    }

    /// <summary>A skill the shift lacks, as a card's flag (increment 24): "No fitter on shift for failing fan-2a".</summary>
    public static string SkillFlag(SkillGap gap)
    {
        ArgumentNullException.ThrowIfNull(gap);
        return gap.Rule == SkillGap.SupervisorRule
            ? $"No {gap.Qualification} in {gap.Zone}"
            : $"No {gap.Qualification} on shift for failing {gap.Equipment}";
    }

    /// <summary>One flag for a person: "Fitter would work 10 h 35 min (limit 10 h)".</summary>
    public static string FatigueFlag(RosterAssignment member)
    {
        ArgumentNullException.ThrowIfNull(member);
        return Inv($"{Capitalize(member.Qualification)} would work {SimClock.Hours(member.ProjectedHours)} (limit {SimClock.Hours(Bahamut.Agents.ShiftPlanning.ShiftPlanningAgent.MaxHoursPerShift)})");
    }

    public static string Capitalize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
    }

    private static string RiskLine(RiskZone risk, IReadOnlyList<string> evidence, Func<string, string?>? subjectOf) =>
        LevelLine(risk.Zone, risk.Level, evidence, subjectOf);

    /// <summary>A zone's level and what caused it: "section-4 is orange: blast, fan and seismic event together"; "section-2 is green again".</summary>
    public static string LevelLine(string zone, TarpLevel level, IEnumerable<string> evidence, Func<string, string?>? subjectOf)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(evidence);
        if (level == TarpLevel.Green)
        {
            return $"{zone} is green again";
        }

        var word = level.ToString().ToLowerInvariant();
        var causes = Causes(evidence, subjectOf);
        return causes.Length == 0 ? $"{zone} is {word}" : $"{zone} is {word}: {causes}{(causes.Contains(" and ", StringComparison.Ordinal) ? " together" : "")}";
    }

    // The first rule broken (the envelope lists them E1 first), so the line stays one line; the tooltip and /log have them all.
    private static string Reasons(EnvelopeVerdict verdict) =>
        verdict.Violations.Count == 0 ? "breaks a safety rule" : RuleText.Of(verdict.Violations[0]);

    /// <summary>A person's command in words (increment 21): "Stop work in section-4", "All agents switched off".</summary>
    public static string Command(HumanCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command.Kind switch
        {
            HumanCommand.StopWork => $"Stop work in {command.Zone}",
            HumanCommand.ResumeWork => $"Resume work in {command.Zone}",
            HumanCommand.Evacuate => $"Evacuate {command.Zone}",
            HumanCommand.AutonomyOff => "Autonomy off: every autonomous truck waits for a person",
            HumanCommand.AutonomyOn => "Autonomy back on",
            HumanCommand.AgentsOff => "All agents switched off",
            HumanCommand.AgentsOn => "All agents back on",
            HumanCommand.CancelBooking => "Cancelled Maintenance's booking",
            var other => other,
        };
    }

    // "safety officer" from "stop-work by safety-officer" or "work resumed by safety-officer".
    private static string RoleOf(string reason) => reason[(reason.LastIndexOf(" by ", StringComparison.Ordinal) + 4)..].Replace('-', ' ');

    /// <summary>"at the shift change" for a window that starts at one (the slot Maintenance books, increment 23), else "at T+..".</summary>
    public static string When(long startSimTimeMs) =>
        ShiftCalendar.NextChange(startSimTimeMs - 1) == startSimTimeMs ? "at the shift change" : $"at {SimClock.Format(startSimTimeMs)}";

    private static string Outcome(DecisionOutcome outcome) => outcome == DecisionOutcome.Approved ? "Approved" : "Rejected";

    // What a decision names, from its id's shape: withdrawal recommendations, maintenance windows, rosters, manual dispatch.
    private static string WhatWasDecided(string id) => id switch
    {
        _ when id.Contains("-manual-", StringComparison.Ordinal) => "the hand-over to a person",
        _ when id.StartsWith("rec-", StringComparison.Ordinal) => "the withdrawal",
        _ when id.StartsWith("maint-", StringComparison.Ordinal) => "the maintenance work",
        _ when id.StartsWith("roster-", StringComparison.Ordinal) => "the shift roster",
        _ => "the recommendation",
    };

    private static IReadOnlyList<string> Evidence(this BusEvent evt) => EventText.EvidenceOf(evt);

    private static string Inv(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
