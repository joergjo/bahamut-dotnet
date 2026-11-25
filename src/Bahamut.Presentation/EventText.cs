using System.Globalization;
using System.Text.Json;
using Bahamut.Contracts;

namespace Bahamut.Presentation;

/// <summary>
/// Short, human-readable texts for bus events. Shared by the kernel's console table and the web feed,
/// so both describe an event the same way.
/// </summary>
public static class EventText
{
    /// <summary>Short description of an event's payload.</summary>
    public static string Describe(BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        return evt.Subject switch
        {
            Subjects.CrewPosition when evt.Read<CrewPosition>() is var c => $"{c.CrewId} ({c.Headcount} people) in {c.Zone}",
            Subjects.BlastFired => $"blast in {evt.Read<BlastFired>().Zone}",
            Subjects.SensorSeismic when evt.Read<SeismicEvent>() is var s => Inv($"M{s.Magnitude:0.0} near {s.NearZone}"),
            Subjects.SensorVentVibration when evt.Read<VentVibration>() is var v => $"{v.Fan} vibration {v.Trend} ({v.Zone})",
            Subjects.SensorGas when evt.Read<GasReading>() is var g => Inv($"{g.Gas} {g.Percent:0.0#}% at {g.Sensor} ({g.Zone})"),
            Subjects.SensorProximity when evt.Read<ProximityAlert>() is var p => Inv($"proximity alert: person {p.Metres:0.#} m from {p.TruckId} ({p.Zone})"),
            Subjects.SurveyReport when evt.Read<SurveyReport>() is var r => $"survey report: {r.Zone} {r.Status}",
            Subjects.FleetState when evt.Read<FleetState>() is var f => f.Status switch
            {
                TruckStatus.EnRoute => $"{f.TruckId} ({Kebab(f.Type)}) at {f.Node}, en route {string.Join(" > ", f.Route)}{(f.Loaded ? ", loaded" : "")}",
                _ => $"{f.TruckId} ({Kebab(f.Type)}) {Kebab(f.Status)} at {f.Node}",
            },
            Subjects.ZoneLock when evt.Read<ZoneLock>() is var l => l.Locked
                ? $"{l.Zone} LOCKED ({l.Reason}) until {(l.UntilSimTimeMs is { } until ? SimClock.Format(until) : "further notice")}"
                : $"{l.Zone} released ({l.Reason})",
            Subjects.FleetHalt when evt.Read<FleetHalt>() is { TruckId: { } t } h => $"HALT {t} at {h.Zone} ({h.Reason})",
            Subjects.FleetHalt when evt.Read<FleetHalt>() is var h => $"HALT autonomous vehicles in {h.Zone} ({h.Reason})",
            Subjects.FleetHaltLifted when evt.Read<FleetHaltLifted>() is { TruckId: { } t } l => $"halt lifted for {t} at {l.Zone} ({l.Reason})",
            Subjects.FleetHaltLifted when evt.Read<FleetHaltLifted>() is var l => $"halt lifted in {l.Zone} ({l.Reason})",
            Subjects.FleetCommandProposed or Subjects.FleetCommandApproved when evt.Read<FleetCommand>() is var c =>
                $"{c.Id}: {c.TruckId} via {string.Join(" > ", c.Route)} (by {c.ProposedBy})",
            Subjects.FleetRecommendation when evt.Read<FleetRecommendation>() is var r => $"{r.TruckId}: {r.Recommendation} [{Kebab(r.DecisionType)}]",
            Subjects.FleetAdvice when evt.Read<FleetAdvice>() is var a => $"{a.TruckId}: load at {a.LoadingPoint} ({a.Reason}) [{Kebab(a.DecisionType)}]",
            Subjects.MaintenanceWindowProposed when evt.Read<MaintenanceWindow>() is var m =>
                $"{m.Equipment} in {m.Zone}: {SimClock.Format(m.StartSimTimeMs)}-{SimClock.Format(m.EndSimTimeMs)}{(m.BroughtForward ? " BROUGHT FORWARD" : "")}{(m.Supersedes is null ? "" : $" (replaces {m.Supersedes})")} [{Kebab(m.DecisionType)}]",
            Subjects.ShiftRosterProposed when evt.Read<ShiftRosterProposal>() is var r =>
                $"{r.CrewId}: {r.FromZone} -> {r.ToZone} until {SimClock.Format(r.UntilSimTimeMs)}; {(r.Violations.Count == 0 ? "no violations" : $"FLAGGED: {string.Join("; ", r.Violations)}")} [{Kebab(r.DecisionType)}]",
            Subjects.EnvelopeVerdict when evt.Read<EnvelopeVerdict>() is var v => v.Approved
                ? $"{v.CommandId} APPROVED"
                : $"{v.CommandId} REJECTED: {string.Join("; ", v.Violations.Select(x => $"{x.Rule} {x.Detail}"))}",
            Subjects.MaintenanceVerdict when evt.Read<MaintenanceVerdict>() is var v => v.Approved
                ? $"{v.WindowId} BOOKED"
                : $"{v.WindowId} NOT BOOKED: {string.Join("; ", v.Violations.Select(x => $"{x.Rule} {x.Detail}"))}",
            Subjects.MaintenanceWindowWithdrawn when evt.Read<MaintenanceWithdrawal>() is var w =>
                $"{w.WindowId} WITHDRAWN: {string.Join("; ", w.Violations.Select(x => $"{x.Rule} {x.Detail}"))}",
            Subjects.MaintenanceWindowBooked when evt.Read<MaintenanceWindow>() is var m =>
                $"{m.Id}: {m.Equipment} in {m.Zone} booked {SimClock.Format(m.StartSimTimeMs)}-{SimClock.Format(m.EndSimTimeMs)}",
            Subjects.RiskZone when evt.Read<RiskZone>() is var r => Inv($"{r.Zone}: {Level(r.Level)}, score {r.Score:0.00}"),
            Subjects.RiskRecommendation when evt.Read<RiskRecommendation>() is var r =>
                $"{r.Zone}: {r.Tarp.Id} {Level(r.Tarp.Level)} -> {r.Recommendation} [{Kebab(r.DecisionType)}]",
            Subjects.HumanDecision when evt.Read<HumanDecision>() is var d =>
                $"{d.Role}{By(d.Person)} {Kebab(d.Outcome).ToUpperInvariant()} {d.RecommendationId}{(d.Comment is null ? "" : $": {d.Comment}")}",
            Subjects.HumanCommand when evt.Read<HumanCommand>() is var c =>
                $"{c.Role}{By(c.Person)} {c.Kind.ToUpperInvariant()}{(c.Zone is null ? "" : $" {c.Zone}")}{(c.Item is null ? "" : $" {c.Item}")}{(c.Comment is null ? "" : $": {c.Comment}")}",
            Subjects.Control when evt.Read<ControlCommand>() is var c => c.Target is null ? c.Action : $"{c.Action} {c.Target}",
            Subjects.SimStatus when evt.Read<SimStatus>() is var s => s.State switch
            {
                SimState.Waiting => $"simulator WAITING for {s.WaitingForRole}: {s.WaitingFor}",
                SimState.Paused => $"simulator paused{(s.Note is null ? "" : $": {s.Note}")}",
                _ => $"simulator {Kebab(s.State)}",
            },
            Subjects.SimCaption => $"caption: {evt.Read<SimCaption>().Text}",
            Subjects.SimControl when evt.Read<SimControl>() is var c => c.Action == SimControl.SetSpeed
                ? Inv($"presenter: speed x{c.Speed:0.##}")
                : $"presenter: {c.Action}",
            var subject when Subjects.IsKillSwitch(subject, out var agent) =>
                $"kill switch {agent}: {(evt.Read<ControlCommand>().SwitchesOff ? "ENGAGED" : "released")}",
            var subject when Subjects.IsHeartbeat(subject) => $"heartbeat of {evt.Read<Heartbeat>().Component}",
            _ => evt.Payload.GetRawText(),
        };
    }

    /// <summary>
    /// The rationale an agent attached to its output, if any. Approved commands are copies of the proposal,
    /// so their rationale is shown only once, with the proposal.
    /// </summary>
    public static Rationale? RationaleOf(BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        return evt.Subject switch
        {
            Subjects.RiskRecommendation => evt.Read<RiskRecommendation>().Rationale,
            Subjects.FleetCommandProposed => evt.Read<FleetCommand>().Rationale,
            Subjects.FleetRecommendation => evt.Read<FleetRecommendation>().Rationale,
            Subjects.FleetAdvice => evt.Read<FleetAdvice>().Rationale,
            Subjects.MaintenanceWindowProposed => evt.Read<MaintenanceWindow>().Rationale,
            Subjects.ShiftRosterProposed => evt.Read<ShiftRosterProposal>().Rationale,
            _ => null,
        };
    }

    /// <summary>Ids of the events the payload names as evidence (empty if it names none).</summary>
    public static IReadOnlyList<string> EvidenceOf(BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        return evt.Payload.ValueKind == JsonValueKind.Object &&
               evt.Payload.TryGetProperty("evidence", out var evidence) &&
               evidence.ValueKind == JsonValueKind.Array
            ? [.. evidence.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!)]
            : [];
    }

    /// <summary>True when the payload is a recommendation or proposal only a person may act on.</summary>
    public static bool NeedsDecision(BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        return evt.Payload.ValueKind == JsonValueKind.Object &&
               evt.Payload.TryGetProperty("decisionType", out var type) &&
               type.ValueKind == JsonValueKind.String &&
               type.GetString() == Kebab(DecisionType.HumanDecision);
    }

    /// <summary>The subject without the "bahamut." prefix, e.g. "risk.zone".</summary>
    public static string ShortSubject(string subject)
    {
        ArgumentNullException.ThrowIfNull(subject);
        return subject.StartsWith(Subjects.Prefix + ".", StringComparison.Ordinal) ? subject[(Subjects.Prefix.Length + 1)..] : subject;
    }

    private static string Level(TarpLevel level) => level.ToString().ToLowerInvariant();

    /// <summary>" (Thandi Mokoena)" after a person's role (increment 29), or nothing for an event without a person.</summary>
    private static string By(string? person) => person is { Length: > 0 } ? $" ({person})" : "";

    private static string Kebab<TEnum>(TEnum value) where TEnum : struct, Enum => JsonNamingPolicy.KebabCaseLower.ConvertName(value.ToString());

    private static string Inv(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
