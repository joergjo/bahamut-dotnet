using System.Collections.Immutable;
using Bahamut.Agents.FleetDispatch;
using Bahamut.Agents.Maintenance;
using Bahamut.Agents.SafetyRisk;
using Bahamut.Agents.ShiftPlanning;
using Bahamut.Contracts;
using Bahamut.Safety.Envelope;
using Bahamut.Safety.ExclusionZone;
using Bahamut.Scenario;

namespace Bahamut.Presentation;

/// <summary>Who or what an event comes from, as the feed groups it.</summary>
public enum FeedCategory
{
    /// <summary>Sensor readings (seismic, vibration, gas, proximity).</summary>
    Sensor,

    /// <summary>Routine fleet positions (<c>fleet.state</c>).</summary>
    Telemetry,

    /// <summary>Other simulated-world events: blasts, crew positions.</summary>
    World,

    /// <summary>The deterministic safety layer (exclusion zone controller, safety envelope).</summary>
    Safety,

    /// <summary>Agent output.</summary>
    Agent,

    /// <summary>A person's decision.</summary>
    Decision,

    /// <summary>Presenter commands, kill switches and the simulator's status.</summary>
    Control,
}

/// <summary>How much attention an entry needs; the UI colours rows by it.</summary>
public enum FeedTone
{
    Normal,

    /// <summary>Worth noticing: a person decided, a zone turned yellow.</summary>
    Notice,

    /// <summary>Something was refused or flagged: envelope rejection, fatigue violation, manual dispatch.</summary>
    Warning,

    /// <summary>Safety-relevant: lock, halt, orange or red, kill switch.</summary>
    Alert,
}

/// <summary>One line of the agent feed.</summary>
/// <param name="Sequence">Position in the current run, from 1.</param>
/// <param name="NeedsDecision">The payload is a recommendation or proposal only a person may act on.</param>
/// <param name="Provenance">Who produced it (increment 18c).</param>
/// <param name="By">The label next to the provenance mark: agent name, "Safety layer", a person's role, or the source.</param>
/// <param name="Rule">The safety rule behind a safety-layer entry ("X1", "E3"), else null.</param>
public sealed record FeedEntry(
    long Sequence,
    string Id,
    long SimTimeMs,
    string Source,
    string Subject,
    string Text,
    FeedCategory Category,
    FeedTone Tone,
    bool NeedsDecision,
    IReadOnlyList<string> Evidence,
    Rationale? Rationale,
    Provenance Provenance,
    string By,
    string? Rule,
    string Short = "",
    string? CommandId = null)
{
    /// <summary>
    /// The plain line the control room shows (increment 18f, <see cref="PlainText.Short"/>): no ids, rule ids or scores.
    /// <see cref="Text"/> stays the technical text for the log.
    /// </summary>
    public string Plain => Short.Length > 0 ? Short : Text;

    public string SimTime => SimClock.Format(SimTimeMs);

    /// <summary>Sensor readings, fleet telemetry and the simulator's routine status (not its waiting at a gate).</summary>
    public bool IsSensorNoise =>
        Category is FeedCategory.Sensor or FeedCategory.Telemetry ||
        (Subject == EventText.ShortSubject(Subjects.SimStatus) && Tone == FeedTone.Normal);

    /// <summary>The entry can be expanded to show a rationale or evidence.</summary>
    public bool HasDetails => Rationale is not null || Evidence.Count > 0;

    /// <summary>The id of the recommendation or proposal the event carries, which a person's decision names (increment 27).</summary>
    public string? ItemId { get; init; }

    /// <summary>On a person's decision: the id of the recommendation or proposal decided (increment 27).</summary>
    public string? Decides { get; init; }

    /// <summary>On a person's decision: the comment, the person's own reason (increment 27).</summary>
    public string? Comment { get; init; }
}

/// <summary>What an agent did last. <paramref name="Killed"/> follows its kill switch.</summary>
/// <param name="Outputs">Outputs revealed so far in this run; the control room's chip lights up when it grows (increment 18g).</param>
/// <param name="Last">The last output in plain words (<see cref="PlainText.Short"/>), or null before the first.</param>
/// <param name="RejectedInARow">
/// The agent's route proposals for one truck the envelope rejected since its last approved one (stops do not count; a
/// rejection for another truck starts over, increment 19).
/// </param>
/// <param name="RejectedTruck">The truck of the last rejected proposal.</param>
/// <param name="LastRejectedSimTimeMs">When the last proposal was rejected.</param>
public sealed record AgentActivity(
    string Name,
    bool Killed,
    int Outputs,
    string? LastEventId,
    long? LastSimTimeMs,
    string? Last = null,
    int RejectedInARow = 0,
    string? RejectedTruck = null,
    long? LastRejectedSimTimeMs = null)
{
    /// <summary>
    /// Silent because a person switched all agents off (increment 21); <see cref="Killed"/> is then true as well. Its own
    /// switch cannot switch it back on until all agents are on again.
    /// </summary>
    public bool SiteOff { get; init; }

    /// <summary>Rejections in a row from which the chip warns that the agent is going wrong (increment 18g).</summary>
    public const int WarnAfterRejections = 3;

    /// <summary>How long after the last rejection the warning shows (simulated time, as fresh as a map callout; increment 19).</summary>
    public static readonly long WarningFreshMs = SimClock.Minutes(5);

    /// <summary>
    /// "3 proposals rejected in a row" at <paramref name="nowSimTimeMs"/>, or null while the agent's proposals are not being
    /// rejected repeatedly, or the last rejection is older than <see cref="WarningFreshMs"/>.
    /// </summary>
    public string? WarningAt(long? nowSimTimeMs) =>
        RejectedInARow >= WarnAfterRejections && LastRejectedSimTimeMs is { } at && (nowSimTimeMs ?? at) - at <= WarningFreshMs
            ? $"{RejectedInARow} proposals rejected in a row"
            : null;
}

/// <summary>A consistent view of the feed at one moment.</summary>
/// <param name="Run">Counts scenario runs seen since start; a new run clears the feed.</param>
/// <param name="ActiveAgent">The agent that published most recently in this run, if any.</param>
/// <param name="BusConnected">Whether the feed is currently receiving from the bus.</param>
public sealed record FeedSnapshot(
    int Run,
    IReadOnlyList<FeedEntry> Entries,
    IReadOnlyList<AgentActivity> Agents,
    string? ActiveAgent,
    long? LatestSimTimeMs,
    bool BusConnected)
{
    /// <summary>A person switched every agent off (site-wide kill switch, increment 21).</summary>
    public bool AgentsOff { get; init; }

    /// <summary>A person switched autonomy off: every autonomous truck waits for a person (increment 21).</summary>
    public bool AutonomyOff { get; init; }
}

/// <summary>Which entries to show.</summary>
/// <param name="HideSensorNoise">Hide sensor readings and fleet telemetry.</param>
/// <param name="Source">Only entries from this source; null for all.</param>
public sealed record FeedFilter(bool HideSensorNoise = false, string? Source = null)
{
    public bool Matches(FeedEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return !(HideSensorNoise && entry.IsSensorNoise) && (Source is null || entry.Source == Source);
    }

    /// <summary>Matching entries, newest first (the feed reads from the top).</summary>
    public IReadOnlyList<FeedEntry> Apply(IEnumerable<FeedEntry> entries) =>
        [.. entries.Where(Matches).OrderByDescending(e => e.Sequence)];
}

/// <summary>
/// The live agent feed: every bus event becomes a <see cref="FeedEntry"/>. Thread-safe: the bus listener
/// adds, any number of UI circuits read snapshots and listen to <see cref="Changed"/>.
/// <list type="bullet">
/// <item>A new scenario run (its first event, <see cref="FirstScenarioEventId"/>) clears the feed. Runs are
/// deterministic, so a new run cannot be told apart from a redelivered first event; the bus listener uses a
/// core subscription, which does not redeliver.</item>
/// <item>An event id already seen in this run is ignored (redelivery).</item>
/// <item>At most <see cref="Capacity"/> entries are kept; the oldest go first.</item>
/// </list>
/// </summary>
public sealed class Feed(int capacity = Feed.DefaultCapacity)
{
    public const int DefaultCapacity = 2000;

    /// <summary>Id of the first event of every compiled scenario.</summary>
    public const string FirstScenarioEventId = ScenarioRun.FirstEventId;

    /// <summary>The demo's agents, in the order the UI lists them.</summary>
    public static IReadOnlyList<string> AgentNames { get; } =
    [
        SafetyRiskAgent.AgentName,
        FleetDispatchAgent.AgentName,
        MaintenanceAgent.AgentName,
        ShiftPlanningAgent.AgentName,
    ];

    private static readonly ImmutableHashSet<string> SafetySources = [ExclusionZoneController.ComponentName, SafetyEnvelope.ComponentName];
    private static readonly ImmutableHashSet<string> AgentSources = [.. AgentNames];

    private readonly Lock gate = new();
    private readonly HashSet<string> seen = new(StringComparer.Ordinal);
    private ImmutableList<FeedEntry> entries = [];
    private ImmutableList<AgentActivity> agents = InitialAgents();
    private readonly Dictionary<string, string> subjects = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FleetCommand> commands = new(StringComparer.Ordinal);
    private int run;
    private long sequence;
    private string? activeAgent;
    private long? latest;
    private bool busConnected;
    private bool agentsOff;
    private bool autonomyOff;

    public int Capacity { get; } = capacity > 0 ? capacity : throw new ArgumentOutOfRangeException(nameof(capacity));

    /// <summary>Raised after every change, on the thread that made it.</summary>
    public event Action? Changed;

    public FeedSnapshot Snapshot
    {
        get
        {
            lock (gate)
            {
                IReadOnlyList<AgentActivity> shown = agentsOff ? [.. agents.Select(a => a with { Killed = true, SiteOff = true })] : agents;
                return new FeedSnapshot(run, entries, shown, activeAgent, latest, busConnected) { AgentsOff = agentsOff, AutonomyOff = autonomyOff };
            }
        }
    }

    /// <summary>Adds an event; returns its entry, or null if it was a duplicate.</summary>
    public FeedEntry? Add(BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        var entry = default(FeedEntry);
        lock (gate)
        {
            if (evt.Source == ScenarioCompiler.Source && evt.Id == FirstScenarioEventId)
            {
                Reset();
            }

            if (!seen.Add(evt.Id))
            {
                return null;
            }

            latest = latest is { } t ? Math.Max(t, evt.SimTimeMs) : evt.SimTimeMs;
            if (evt.Subject == Subjects.SimTick || Subjects.IsHeartbeat(evt.Subject))
            {
                entry = null; // the clock moves the time shown; it is not a row (decision 0013); nor is a heartbeat (increment 20)
            }
            else
            {
                subjects[evt.Id] = evt.Subject;
                if (evt.Subject == Subjects.FleetCommandProposed)
                {
                    var command = evt.Read<FleetCommand>();
                    commands[command.Id] = command;
                }

                entry = ToEntry(++sequence, evt, id => subjects.GetValueOrDefault(id), id => commands.GetValueOrDefault(id));
                entries = entries.Add(entry);
                if (entries.Count > Capacity)
                {
                    entries = entries.RemoveRange(0, entries.Count - Capacity);
                }

                Track(evt, entry);
            }
        }

        Changed?.Invoke();
        return entry;
    }

    /// <summary>Records whether the bus listener is connected.</summary>
    public void SetBusConnected(bool connected)
    {
        lock (gate)
        {
            if (busConnected == connected)
            {
                return;
            }

            busConnected = connected;
        }

        Changed?.Invoke();
    }

    /// <summary>Classifies an event the way the feed shows it.</summary>
    /// <param name="subjectOf">Resolves an evidence id to its event's subject, for the plain text's causes (optional).</param>
    /// <param name="proposalOf">
    /// Resolves a command id to its proposal, so a verdict's plain text is the whole line: the route and what the envelope
    /// said (optional).
    /// </param>
    public static FeedEntry ToEntry(long sequence, BusEvent evt, Func<string, string?>? subjectOf = null, Func<string, FleetCommand?>? proposalOf = null)
    {
        ArgumentNullException.ThrowIfNull(evt);
        var category = CategoryOf(evt);
        var subject = EventText.ShortSubject(evt.Subject);
        var provenance = Origins.Of(category, subject);
        return new FeedEntry(
            sequence,
            evt.Id,
            evt.SimTimeMs,
            evt.Source,
            subject,
            EventText.Describe(evt),
            category,
            ToneOf(evt),
            EventText.NeedsDecision(evt),
            EventText.EvidenceOf(evt),
            EventText.RationaleOf(evt),
            provenance,
            Origins.LabelOf(evt, provenance),
            provenance == Provenance.SafetyLayer ? Origins.SafetyRuleOf(evt) : null,
            evt.Subject == Subjects.EnvelopeVerdict && evt.Read<EnvelopeVerdict>() is var verdict && proposalOf?.Invoke(verdict.CommandId) is { } proposal
                ? PlainText.WithVerdict(proposal, verdict)
                : PlainText.Short(evt, subjectOf),
            CommandOf(evt))
        {
            ItemId = ItemIdOf(evt),
            Decides = evt.Subject switch
            {
                Subjects.HumanDecision => evt.Read<HumanDecision>().RecommendationId,
                Subjects.HumanCommand => evt.Read<HumanCommand>().Item, // a cancelled booking (increment 23)
                Subjects.MaintenanceWindowWithdrawn => evt.Read<MaintenanceWithdrawal>().WindowId, // a withdrawn booking (increment 34)
                _ => null,
            },
            Comment = evt.Subject == Subjects.HumanDecision ? evt.Read<HumanDecision>().Comment : null,
        };
    }

    /// <summary>The recommendation or proposal id an event carries (the id a person's decision names); null otherwise.</summary>
    public static string? ItemIdOf(BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        return evt.Subject switch
        {
            Subjects.RiskRecommendation => evt.Read<RiskRecommendation>().Id,
            Subjects.FleetRecommendation => evt.Read<FleetRecommendation>().Id,
            Subjects.MaintenanceWindowProposed => evt.Read<MaintenanceWindow>().Id,
            Subjects.ShiftRosterProposed => evt.Read<ShiftRosterProposal>().Id,
            _ => null,
        };
    }

    /// <summary>The fleet command an event is about: a proposal's or approval's id, a verdict's command; null otherwise.</summary>
    public static string? CommandOf(BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        return evt.Subject switch
        {
            Subjects.FleetCommandProposed or Subjects.FleetCommandApproved => evt.Read<FleetCommand>().Id,
            Subjects.EnvelopeVerdict => evt.Read<EnvelopeVerdict>().CommandId,
            Subjects.MaintenanceWindowProposed when evt.Read<MaintenanceWindow>() is { DecisionType: DecisionType.Autonomous } booking => booking.Id,
            Subjects.MaintenanceVerdict => evt.Read<MaintenanceVerdict>().WindowId,
            _ => null,
        };
    }

    public static FeedCategory CategoryOf(BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        return evt switch
        {
            _ when evt.Subject.StartsWith(Subjects.Prefix + ".sensor.", StringComparison.Ordinal) => FeedCategory.Sensor,
            { Subject: Subjects.FleetState } => FeedCategory.Telemetry,
            { Subject: Subjects.Control or Subjects.SimStatus or Subjects.SimCaption or Subjects.SimControl } => FeedCategory.Control,
            _ when Subjects.IsKillSwitch(evt.Subject, out _) => FeedCategory.Control,
            { Subject: Subjects.HumanDecision or Subjects.HumanCommand } => FeedCategory.Decision,
            { Subject: Subjects.FleetCommandProposed } when evt.Read<FleetCommand>().ProposedBy == FleetCommand.Controller => FeedCategory.Decision,
            _ when SafetySources.Contains(evt.Source) => FeedCategory.Safety,
            _ when AgentSources.Contains(evt.Source) => FeedCategory.Agent,
            _ => FeedCategory.World,
        };
    }

    public static FeedTone ToneOf(BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        return evt.Subject switch
        {
            Subjects.ZoneLock => evt.Read<ZoneLock>().Locked ? FeedTone.Alert : FeedTone.Notice,
            Subjects.FleetHalt => FeedTone.Alert,
            Subjects.FleetHaltLifted => FeedTone.Notice,
            Subjects.RiskZone => evt.Read<RiskZone>().Level switch
            {
                >= TarpLevel.Orange => FeedTone.Alert,
                TarpLevel.Yellow => FeedTone.Notice,
                _ => FeedTone.Normal,
            },
            Subjects.RiskRecommendation => FeedTone.Alert,
            Subjects.EnvelopeVerdict => evt.Read<EnvelopeVerdict>().Approved ? FeedTone.Normal : FeedTone.Warning,
            Subjects.MaintenanceVerdict => evt.Read<MaintenanceVerdict>().Approved ? FeedTone.Normal : FeedTone.Warning,
            Subjects.MaintenanceWindowWithdrawn => FeedTone.Warning,
            Subjects.FleetRecommendation => FeedTone.Warning,
            Subjects.FleetAdvice => FeedTone.Notice,
            Subjects.ShiftRosterProposed => evt.Read<ShiftRosterProposal>().Violations.Count > 0 ? FeedTone.Warning : FeedTone.Normal,
            Subjects.FleetState => evt.Read<FleetState>().Status is TruckStatus.Halted or TruckStatus.ManualDispatch or TruckStatus.FailSafe ? FeedTone.Warning : FeedTone.Normal,
            Subjects.HumanDecision => FeedTone.Notice,
            Subjects.HumanCommand => evt.Read<HumanCommand>().Restricts ? FeedTone.Alert : FeedTone.Notice,
            Subjects.SurveyReport => FeedTone.Notice,
            Subjects.SensorProximity => FeedTone.Warning,
            Subjects.SimStatus => evt.Read<SimStatus>().State == SimState.Waiting ? FeedTone.Notice : FeedTone.Normal,
            var subject when Subjects.IsKillSwitch(subject, out _) => evt.Read<ControlCommand>().SwitchesOff ? FeedTone.Alert : FeedTone.Notice,
            _ => FeedTone.Normal,
        };
    }

    private void Reset()
    {
        run++;
        seen.Clear();
        entries = [];
        subjects.Clear();
        commands.Clear();
        agents = InitialAgents();
        sequence = 0;
        activeAgent = null;
        latest = null;
        agentsOff = false;
        autonomyOff = false;
    }

    private void Track(BusEvent evt, FeedEntry entry)
    {
        // A person's site-wide switches (increment 21).
        if (HumanCommand.FromPerson(evt) is { } person)
        {
            agentsOff = person.Kind switch { HumanCommand.AgentsOff => true, HumanCommand.AgentsOn => false, _ => agentsOff };
            autonomyOff = person.Kind switch { HumanCommand.AutonomyOff => true, HumanCommand.AutonomyOn => false, _ => autonomyOff };
            return;
        }

        // A verdict on an agent's route proposal: count the rejections in a row, an approval starts over (increment 18g).
        if (evt.Subject == Subjects.EnvelopeVerdict &&
            evt.Read<EnvelopeVerdict>() is var verdict &&
            commands.GetValueOrDefault(verdict.CommandId) is { Route.Count: > 1 } proposal &&
            AgentSources.Contains(proposal.ProposedBy))
        {
            var proposer = agents.Single(a => a.Name == proposal.ProposedBy);
            agents = agents.Replace(proposer, verdict.Approved
                ? proposer with { RejectedInARow = 0, RejectedTruck = null }
                : proposer with
                {
                    RejectedInARow = proposer.RejectedTruck == proposal.TruckId ? proposer.RejectedInARow + 1 : 1,
                    RejectedTruck = proposal.TruckId,
                    LastRejectedSimTimeMs = evt.SimTimeMs,
                });
            return;
        }

        if (Subjects.IsKillSwitch(evt.Subject, out var target) && AgentSources.Contains(target))
        {
            var switched = agents.Single(a => a.Name == target);
            agents = agents.Replace(switched, switched with { Killed = evt.Read<ControlCommand>().SwitchesOff });
            return;
        }

        if (AgentSources.Contains(evt.Source))
        {
            var current = agents.Single(a => a.Name == evt.Source);
            agents = agents.Replace(current, current with { Outputs = current.Outputs + 1, LastEventId = evt.Id, LastSimTimeMs = evt.SimTimeMs, Last = entry.Plain });
            activeAgent = evt.Source;
        }
    }

    private static ImmutableList<AgentActivity> InitialAgents() =>
        [.. AgentNames.Select(n => new AgentActivity(n, Killed: false, Outputs: 0, LastEventId: null, LastSimTimeMs: null))];
}
