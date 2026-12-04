using System.Text.Json;
using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;

namespace Bahamut.Presentation;

/// <summary>Where a step stands in an incident's chain (increment 30a).</summary>
public enum IncidentStage
{
    /// <summary>What the world reported: a blast, a reading, a crew's position, a truck's state.</summary>
    Evidence,

    /// <summary>Safety Risk's level for a zone (the TARP score).</summary>
    Score,

    /// <summary>What an agent recommended or proposed.</summary>
    Recommendation,

    /// <summary>What the safety layer did: a lock, a halt, a verdict, a booking.</summary>
    SafetyLayer,

    /// <summary>What a person decided or commanded.</summary>
    Person,
}

/// <summary>
/// One event of an incident as the report prints it: when, who, what in plain words and in full, and for an agent's output the
/// rationale with its model and prompt version, the agent's version and the hash of the inputs it decided on.
/// </summary>
/// <param name="Stream">The stream that keeps it (<see cref="AuditStreams"/>): the audit trail or worker data.</param>
public sealed record IncidentStep(
    string Id,
    long SimTimeMs,
    IncidentStage Stage,
    string By,
    string Plain,
    string Detail,
    string? Rule,
    string? Comment,
    string? Rationale,
    string? Model,
    string? PromptVersion,
    string? AgentVersion,
    string? InputHash,
    string Stream)
{
    public string SimTime => SimClock.Format(SimTimeMs);

    /// <summary>The model wrote the rationale (not the template).</summary>
    public bool IsModelText => Model is { } model && model != "template";
}

/// <summary>A person's action the record holds, for the report's index.</summary>
public sealed record IncidentAction(string Id, long SimTimeMs, string Person, string Plain)
{
    public string SimTime => SimClock.Format(SimTimeMs);
}

/// <summary>
/// The incident report (increment 30a, MHSA accountability): one person's action, read from the run's record in JetStream,
/// with the chain it rests on (evidence, score, recommendation, oldest first) and what it caused (every event that names it as
/// its <see cref="BusEvent.Cause"/>). Package-free: the web UI reads the record and prints this.
/// </summary>
/// <param name="Action">The person's decision, command or dispatch by hand.</param>
/// <param name="Person">Who acted, by name, as the record has it.</param>
/// <param name="Role">The role they acted in, in words.</param>
/// <param name="Meaning">What the action does, in plain words (for a decision, what approving or rejecting the item does).</param>
/// <param name="Chain">What the action rests on, oldest first: for a decision the item decided and its evidence.</param>
/// <param name="Effects">What the action caused, in the order the record holds it; empty if nothing on the bus followed.</param>
/// <param name="NotInRecord">Ids the chain names that the record no longer holds (a stream's retention, or an earlier run).</param>
/// <param name="WorkerDataAgedOut">The run is older than the worker-data stream keeps anything (POPIA, 30 days).</param>
/// <param name="HoursShown">The viewer sees a worker's hours (the safety officer, <see cref="WorkerData"/>); else they read "over 10 h".</param>
public sealed record IncidentReport(
    IncidentStep Action,
    string Person,
    string Role,
    string Meaning,
    IReadOnlyList<IncidentStep> Chain,
    IReadOnlyList<IncidentStep> Effects,
    IReadOnlyList<string> NotInRecord,
    bool WorkerDataAgedOut,
    bool HoursShown)
{
    /// <summary>The person's actions in <paramref name="run"/>, in the order the record holds them: the report's index.</summary>
    public static IReadOnlyList<IncidentAction> Actions(RunRecord run, StaffMember? viewer)
    {
        ArgumentNullException.ThrowIfNull(run);
        var entries = EntriesOf(run);
        return
        [
            .. run.Events.Where(e => Causes.IsPersonsAction(e) && entries.ContainsKey(e.Id))
                .Select(e => new IncidentAction(e.Id, e.SimTimeMs, PersonOf(e).Name, WorkerData.For(entries[e.Id].Plain, viewer))),
        ];
    }

    /// <summary>
    /// The report on the person's action <paramref name="actionId"/> in <paramref name="run"/>, as <paramref name="viewer"/> may
    /// read it; null if the run holds no person's action with that id.
    /// </summary>
    /// <param name="workerDataAgedOut">From the record (<see cref="RunRecord.WorkerDataAgedOut"/>): the report says so.</param>
    public static IncidentReport? Build(RunRecord run, string actionId, StaffMember? viewer, bool workerDataAgedOut = false)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(actionId);
        var entries = EntriesOf(run);
        if (run.Events.LastOrDefault(e => e.Id == actionId) is not { } action || !Causes.IsPersonsAction(action) || !entries.ContainsKey(actionId))
        {
            return null;
        }

        var events = run.Events.GroupBy(e => e.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
        var feed = entries.Values.OrderBy(e => e.Sequence).ToList();
        var named = FeedFocus.ChainOf(feed, actionId);
        var chain = feed.Where(e => named.Contains(e.Id) && events.ContainsKey(e.Id)).OrderBy(e => e.SimTimeMs).ThenBy(e => e.Sequence)
            .Select(e => Step(e, events[e.Id], viewer));
        var effects = run.Events.Where(e => e.Cause == actionId && entries.ContainsKey(e.Id)).Select(e => Step(entries[e.Id], e, viewer));
        var (person, role) = PersonOf(action);
        return new IncidentReport(
            Step(entries[actionId], action, viewer),
            person,
            role.Replace('-', ' '),
            MeaningOf(action, entries),
            [.. chain],
            [.. effects],
            [.. named.Where(id => !entries.ContainsKey(id)).Order(StringComparer.Ordinal)],
            workerDataAgedOut,
            WorkerData.SeesHours(viewer));
    }

    // The control room's own texts for every event of the run: plain line, technical text, provenance, rationale. Ticks and
    // heartbeats have no entry, as on screen.
    private static Dictionary<string, FeedEntry> EntriesOf(RunRecord run)
    {
        var feed = new Feed(int.MaxValue);
        foreach (var evt in run.Events)
        {
            feed.Add(evt);
        }

        return feed.Snapshot.Entries.GroupBy(e => e.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
    }

    private static IncidentStep Step(FeedEntry entry, BusEvent evt, StaffMember? viewer)
    {
        string? Text(string? text) => text is null ? null : WorkerData.For(text, viewer);
        return new IncidentStep(
            entry.Id,
            entry.SimTimeMs,
            StageOf(entry, evt),
            entry.Provenance == Provenance.World ? "world" : entry.By, // the simulated mine, not its components' names
            Text(entry.Plain)!,
            Text(entry.Text)!,
            entry.Rule,
            Text(entry.Comment),
            Text(entry.Rationale?.Text),
            entry.Rationale?.Model,
            entry.Rationale?.PromptVersion,
            Field(evt, "agentVersion"),
            Field(evt, "inputHash"),
            AuditStreams.For(evt.Subject)?.Name ?? "none");
    }

    private static IncidentStage StageOf(FeedEntry entry, BusEvent evt) => entry.Provenance switch
    {
        Provenance.Person => IncidentStage.Person,
        Provenance.SafetyLayer => IncidentStage.SafetyLayer,
        Provenance.Agent when evt.Subject == Subjects.RiskZone => IncidentStage.Score,
        Provenance.Agent => IncidentStage.Recommendation,
        _ => IncidentStage.Evidence,
    };

    private static string? Field(BusEvent evt, string name) =>
        evt.Payload.ValueKind == JsonValueKind.Object && evt.Payload.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    // Who acted: the decision's or command's person and role; a dispatch by hand is the controller's, and its reason names the
    // person ("dispatched by hand from the inbox by Pieter Botha"). Events from before increment 29 name only the role.
    private static (string Name, string Role) PersonOf(BusEvent action)
    {
        switch (action.Subject)
        {
            case Subjects.HumanDecision:
                var decision = action.Read<HumanDecision>();
                return (decision.Person ?? decision.Role.Replace('-', ' '), decision.Role);
            case Subjects.HumanCommand:
                var command = action.Read<HumanCommand>();
                return (command.Person ?? command.Role.Replace('-', ' '), command.Role);
            default:
                const string by = " by ";
                var reason = action.Read<FleetCommand>().Reason;
                var at = reason.LastIndexOf(by, StringComparison.Ordinal);
                return (at >= 0 ? reason[(at + by.Length)..] : Staff.Controller, Staff.Controller);
        }
    }

    private static string MeaningOf(BusEvent action, IReadOnlyDictionary<string, FeedEntry> entries)
    {
        switch (action.Subject)
        {
            case Subjects.HumanDecision:
                var decision = action.Read<HumanDecision>();
                var item = entries.Values.LastOrDefault(e => e.ItemId == decision.RecommendationId);
                var outcome = decision.Outcome == DecisionOutcome.Approved ? "Approved" : "Rejected";
                return item is not null && Ask.EffectOf(item) is { } effect
                    ? $"{outcome}. {effect}"
                    : $"{outcome}: a person's decision on {decision.RecommendationId}.";
            case Subjects.HumanCommand:
                var command = action.Read<HumanCommand>();
                return command.Kind switch
                {
                    HumanCommand.StopWork => $"Stop-work in {command.Zone}: the safety layer locks the zone and halts autonomous vehicles there (rule X7) until a person resumes work.",
                    HumanCommand.ResumeWork => $"Resume work in {command.Zone}: lifts only the stop-work a person gave; any other cause of a lock or halt stays.",
                    HumanCommand.Evacuate => $"Evacuate {command.Zone}: every crew in the zone walks to its muster zone.",
                    HumanCommand.AutonomyOff => "Autonomy off: every autonomous truck stops in manual dispatch, and the fleet ignores Fleet Dispatch until autonomy is on again.",
                    HumanCommand.AutonomyOn => "Autonomy on: autonomous trucks take jobs from Fleet Dispatch again.",
                    HumanCommand.AgentsOff => "All agents off: a site-wide kill switch, as if every agent's switch were engaged.",
                    HumanCommand.AgentsOn => "All agents on: the agents act again; their own switches stay as they were.",
                    HumanCommand.CancelBooking => "Cancel booking: Maintenance drops the window it booked and books nothing more for that equipment in this run.",
                    _ => command.Kind,
                };
            default:
                var dispatch = action.Read<FleetCommand>();
                return $"Dispatch by hand: {dispatch.TruckId} via {string.Join(" > ", dispatch.Route)}, judged by the safety envelope like every route.";
        }
    }
}
