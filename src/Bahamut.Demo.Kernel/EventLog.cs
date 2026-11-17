using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Bahamut.Contracts;

namespace Bahamut.Demo.Kernel;

/// <summary>Renders a kernel run as JSON Lines (golden log) or as a table for the console.</summary>
public static class EventLog
{
    private static readonly JsonSerializerOptions LineOptions = new(BahamutJson.Options)
    {
        // Readable log lines ("T+00:12:00" instead of "T+00:12:00"); the file is never embedded in HTML.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>One JSON object per event, "\n"-terminated, in processing order.</summary>
    public static string ToJsonLines(IEnumerable<BusEvent> events)
    {
        var text = new StringBuilder();
        foreach (var evt in events)
        {
            text.Append(JsonSerializer.Serialize(evt, LineOptions)).Append('\n');
        }

        return text.ToString();
    }

    public static string ToTable(IEnumerable<BusEvent> events)
    {
        var rows = events.Select(e => (Time: e.SimTime, e.Source, Subject: ShortSubject(e.Subject), Details: Describe(e), Rationale: RationaleOf(e))).ToList();
        var sourceWidth = Math.Max("Source".Length, rows.Count == 0 ? 0 : rows.Max(r => r.Source.Length));
        var subjectWidth = Math.Max("Subject".Length, rows.Count == 0 ? 0 : rows.Max(r => r.Subject.Length));

        var text = new StringBuilder();
        void Line(string time, string source, string subject, string details) =>
            text.Append(string.Create(CultureInfo.InvariantCulture, $"{time,-11} | {source.PadRight(sourceWidth)} | {subject.PadRight(subjectWidth)} | {details}").TrimEnd()).Append('\n');

        Line("Sim time", "Source", "Subject", "Details");
        Line(new string('-', 11), new string('-', sourceWidth), new string('-', subjectWidth), new string('-', 7));
        foreach (var row in rows)
        {
            Line(row.Time, row.Source, row.Subject, row.Details);
            if (row.Rationale is { } rationale)
            {
                Line("", "", "", $"  rationale ({rationale.Model}, {rationale.PromptVersion}): {rationale.Text}");
            }
        }

        return text.ToString();
    }

    /// <summary>Short, human-readable description of an event's payload.</summary>
    public static string Describe(BusEvent evt) => evt.Subject switch
    {
        Subjects.CrewPosition when evt.Read<CrewPosition>() is var c => $"{c.CrewId} ({c.Headcount} people) in {c.Zone}",
        Subjects.BlastFired => $"blast in {evt.Read<BlastFired>().Zone}",
        Subjects.SensorSeismic when evt.Read<SeismicEvent>() is var s => Inv($"M{s.Magnitude:0.0} near {s.NearZone}"),
        Subjects.SensorVentVibration when evt.Read<VentVibration>() is var v => $"{v.Fan} vibration {v.Trend} ({v.Zone})",
        Subjects.FleetState when evt.Read<FleetState>() is var f => f.Status switch
        {
            TruckStatus.EnRoute => $"{f.TruckId} ({Kebab(f.Type)}) at {f.Node}, en route {string.Join(" > ", f.Route)}",
            _ => $"{f.TruckId} ({Kebab(f.Type)}) {Kebab(f.Status)} at {f.Node}",
        },
        Subjects.ZoneLock when evt.Read<ZoneLock>() is var l => l.Locked
            ? $"{l.Zone} LOCKED ({l.Reason}) until {(l.UntilSimTimeMs is { } until ? SimClock.Format(until) : "further notice")}"
            : $"{l.Zone} released ({l.Reason})",
        Subjects.FleetHalt when evt.Read<FleetHalt>() is var h => $"HALT autonomous vehicles in {h.Zone} ({h.Reason})",
        Subjects.FleetCommandProposed or Subjects.FleetCommandApproved when evt.Read<FleetCommand>() is var c =>
            $"{c.Id}: {c.TruckId} via {string.Join(" > ", c.Route)} (by {c.ProposedBy})",
        Subjects.FleetRecommendation when evt.Read<FleetRecommendation>() is var r => $"{r.TruckId}: {r.Recommendation} [{Kebab(r.DecisionType)}]",
        Subjects.MaintenanceWindowProposed when evt.Read<MaintenanceWindow>() is var m =>
            $"{m.Equipment} in {m.Zone}: {SimClock.Format(m.StartSimTimeMs)}-{SimClock.Format(m.EndSimTimeMs)}{(m.BroughtForward ? " BROUGHT FORWARD" : "")}{(m.Supersedes is null ? "" : $" (replaces {m.Supersedes})")} [{Kebab(m.DecisionType)}]",
        Subjects.ShiftRosterProposed when evt.Read<ShiftRosterProposal>() is var r =>
            $"{r.CrewId}: {r.FromZone} -> {r.ToZone} until {SimClock.Format(r.UntilSimTimeMs)}; {(r.Violations.Count == 0 ? "no violations" : $"FLAGGED: {string.Join("; ", r.Violations)}")} [{Kebab(r.DecisionType)}]",
        Subjects.EnvelopeVerdict when evt.Read<EnvelopeVerdict>() is var v => v.Approved
            ? $"{v.CommandId} APPROVED"
            : $"{v.CommandId} REJECTED: {string.Join("; ", v.Violations.Select(x => $"{x.Rule} {x.Detail}"))}",
        Subjects.RiskZone when evt.Read<RiskZone>() is var r => Inv($"{r.Zone}: {Level(r.Level)}, score {r.Score:0.00}"),
        Subjects.RiskRecommendation when evt.Read<RiskRecommendation>() is var r =>
            $"{r.Zone}: {r.Tarp.Id} {Level(r.Tarp.Level)} -> {r.Recommendation} [{Kebab(r.DecisionType)}]",
        Subjects.HumanDecision when evt.Read<HumanDecision>() is var d =>
            $"{d.Role} {Kebab(d.Outcome).ToUpperInvariant()} {d.RecommendationId}{(d.Comment is null ? "" : $": {d.Comment}")}",
        Subjects.Control when evt.Read<ControlCommand>() is var c => c.Target is null ? c.Action : $"{c.Action} {c.Target}",
        Subjects.CloudStatus when evt.Read<CloudStatus>() is var c => $"cloud link {(c.Connected ? "CONNECTED" : "DISCONNECTED")} ({c.Reason})",
        var subject when Subjects.IsKillSwitch(subject, out var agent) =>
            $"kill switch {agent}: {(evt.Read<ControlCommand>().SwitchesOff ? "ENGAGED" : "released")}",
        _ => evt.Payload.GetRawText(),
    };

    private static Rationale? RationaleOf(BusEvent evt) => evt.Subject switch
    {
        Subjects.RiskRecommendation => evt.Read<RiskRecommendation>().Rationale,
        Subjects.FleetCommandProposed => evt.Read<FleetCommand>().Rationale,
        Subjects.FleetRecommendation => evt.Read<FleetRecommendation>().Rationale,
        Subjects.MaintenanceWindowProposed => evt.Read<MaintenanceWindow>().Rationale,
        Subjects.ShiftRosterProposed => evt.Read<ShiftRosterProposal>().Rationale,
        _ => null,
    };

    private static string ShortSubject(string subject) =>
        subject.StartsWith(Subjects.Prefix + ".", StringComparison.Ordinal) ? subject[(Subjects.Prefix.Length + 1)..] : subject;

    private static string Level(TarpLevel level) => level.ToString().ToLowerInvariant();

    private static string Kebab<TEnum>(TEnum value) where TEnum : struct, Enum => JsonNamingPolicy.KebabCaseLower.ConvertName(value.ToString());

    private static string Inv(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
