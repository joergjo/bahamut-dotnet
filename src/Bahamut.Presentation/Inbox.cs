using System.Collections.Immutable;
using Bahamut.Contracts;
using Bahamut.Scenario;

namespace Bahamut.Presentation;

/// <summary>The kinds of items only a person may decide (<c>DecisionType.HumanDecision</c>).</summary>
public enum InboxItemKind
{
    /// <summary><c>risk.recommendation</c>: withdraw the crews from a zone.</summary>
    WithdrawCrew,

    /// <summary><c>fleet.recommendation</c>: a truck needs manual dispatch.</summary>
    ManualDispatch,

    /// <summary><c>maint.window.proposed</c>.</summary>
    MaintenanceWindow,

    /// <summary><c>shift.roster.proposed</c>.</summary>
    ShiftRoster,
}

public enum InboxItemState
{
    Open,

    /// <summary>This inbox published a decision; waiting to see it on the bus.</summary>
    Sent,

    Approved,
    Rejected,

    /// <summary>A newer proposal replaced it (a maintenance window brought forward) before anyone decided.</summary>
    Superseded,
}

/// <summary>What deciding an item does in the demo (decision 0008, increment 12): an effect, or only a log entry.</summary>
public sealed record InboxEffect(bool ApproveHasEffect, string OnApprove, string OnReject);

/// <summary>One item in the safety officer's inbox.</summary>
/// <param name="Id">The recommendation or proposal id a decision names.</param>
/// <param name="EventId">The bus event that carried it (to link into the feed).</param>
/// <param name="Flags">Rule breaches the agent flagged (fatigue violations).</param>
public sealed record InboxItem(
    string Id,
    InboxItemKind Kind,
    string EventId,
    string Agent,
    long SimTimeMs,
    string Title,
    string Summary,
    TarpLevel? Level,
    IReadOnlyList<string> Flags,
    IReadOnlyList<string> Evidence,
    Rationale? Rationale,
    InboxItemState State = InboxItemState.Open,
    string? DecidedBy = null,
    string? Comment = null,
    string? DecisionEventId = null,
    long? DecidedAtSimTimeMs = null)
{
    public InboxEffect Effect => Inbox.EffectOf(Kind);

    /// <summary>Still waiting for a person (including a decision on its way to the bus).</summary>
    public bool IsOpen => State is InboxItemState.Open or InboxItemState.Sent;

    public string SimTime => SimClock.Format(SimTimeMs);
}

/// <summary>A consistent view of the inbox.</summary>
/// <param name="Open">Items waiting for a person, oldest first.</param>
/// <param name="Decided">Decided or superseded items, newest decision first.</param>
/// <param name="LatestSimTimeMs">The simulator's time as last seen on the bus; decisions are stamped with it.</param>
/// <param name="Gate">The simulator is waiting at a gate for this (decision 0008), or null.</param>
public sealed record InboxSnapshot(int Run, IReadOnlyList<InboxItem> Open, IReadOnlyList<InboxItem> Decided, long? LatestSimTimeMs, SimStatus? Gate);

/// <summary>
/// The safety officer's inbox (increment 12): every <c>HumanDecision</c> item from the bus, and the person's
/// decisions on them. Thread-safe like <see cref="Feed"/>; cleared when a new scenario run starts.
/// <list type="bullet">
/// <item><see cref="Decide"/> builds the decision event exactly once per item: a second call (another click,
/// another browser) returns null. Its id is <c>inbox-</c> plus the item id, stamped with the latest simulated
/// time seen on the bus, which is the gate's time while the simulator waits there (decision 0008).</item>
/// <item>An item leaves the open list when any <c>human.decision</c> for it arrives (from this inbox or the
/// script), or when a newer maintenance window <c>supersedes</c> it.</item>
/// </list>
/// </summary>
public sealed class Inbox
{
    /// <summary>The role every decision from this inbox carries.</summary>
    public const string Role = "safety-officer";

    /// <summary>Source and id prefix of the inbox's events.</summary>
    public const string Source = "inbox";

    private readonly Lock gate = new();
    private readonly HashSet<string> seen = new(StringComparer.Ordinal);
    private ImmutableList<InboxItem> items = [];
    private int run;
    private long? latest;
    private SimStatus? waiting;

    /// <summary>Raised after every change, on the thread that made it.</summary>
    public event Action? Changed;

    public InboxSnapshot Snapshot
    {
        get
        {
            lock (gate)
            {
                return new InboxSnapshot(
                    run,
                    [.. items.Where(i => i.IsOpen).OrderBy(i => i.SimTimeMs)],
                    [.. items.Where(i => !i.IsOpen).Reverse()],
                    latest,
                    waiting);
            }
        }
    }

    /// <summary>What deciding an item of <paramref name="kind"/> does in the demo.</summary>
    public static InboxEffect EffectOf(InboxItemKind kind) => kind switch
    {
        InboxItemKind.WithdrawCrew => new(true,
            "Withdraws every crew in the zone to the muster zone (crew simulator, decision 0004).",
            "Logged; Safety Risk does not recommend again for this zone at this level."),
        InboxItemKind.ManualDispatch => new(false,
            "Logged only: there is no command yet for a person to dispatch the truck.",
            "Logged only."),
        InboxItemKind.MaintenanceWindow => new(false,
            "Logged only: the demo does not schedule maintenance.",
            "Logged only."),
        InboxItemKind.ShiftRoster => new(false,
            "Logged only: the crew is not reassigned; flagged violations stay on record.",
            "Logged only."),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>Applies a bus event; returns true if the inbox changed.</summary>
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

            var before = (latest, waiting);
            latest = latest is { } l ? Math.Max(l, evt.SimTimeMs) : evt.SimTimeMs;
            if (evt.Subject == Subjects.SimStatus)
            {
                var status = evt.Read<SimStatus>();
                waiting = status.State == SimState.Waiting ? status : null;
            }

            changed = Apply(evt) || before != (latest, waiting);
        }

        if (changed)
        {
            Changed?.Invoke();
        }

        return changed;
    }

    /// <summary>
    /// The decision event for an open item, or null if the item is unknown or already decided or sent.
    /// The item becomes <see cref="InboxItemState.Sent"/> until the decision comes back from the bus;
    /// call <see cref="Revert"/> if publishing it failed.
    /// </summary>
    public BusEvent? Decide(string itemId, DecisionOutcome outcome, string? comment = null)
    {
        ArgumentNullException.ThrowIfNull(itemId);
        BusEvent decision;
        lock (gate)
        {
            if (items.FirstOrDefault(i => i.Id == itemId) is not { State: InboxItemState.Open } item)
            {
                return null;
            }

            var id = $"{Source}-{itemId}";
            var at = latest ?? item.SimTimeMs;
            decision = BusEvent.Create(id, Subjects.HumanDecision, at, Source, new HumanDecision(itemId, outcome, Role, string.IsNullOrWhiteSpace(comment) ? null : comment.Trim()));
            items = items.Replace(item, item with { State = InboxItemState.Sent, DecisionEventId = id });
        }

        Changed?.Invoke();
        return decision;
    }

    /// <summary>Re-opens an item whose decision could not be published.</summary>
    public void Revert(string itemId)
    {
        lock (gate)
        {
            if (items.FirstOrDefault(i => i.Id == itemId) is not { State: InboxItemState.Sent } item)
            {
                return;
            }

            items = items.Replace(item, item with { State = InboxItemState.Open, DecisionEventId = null });
        }

        Changed?.Invoke();
    }

    private bool Apply(BusEvent evt)
    {
        switch (evt.Subject)
        {
            case Subjects.RiskRecommendation:
                var risk = evt.Read<RiskRecommendation>();
                return Offer(new InboxItem(
                    risk.Id, InboxItemKind.WithdrawCrew, evt.Id, risk.Agent, evt.SimTimeMs,
                    $"Withdraw crews from {risk.Zone}",
                    $"{risk.Tarp.Id} at {Lower(risk.Tarp.Level)}: {risk.Recommendation}",
                    risk.Tarp.Level, [], risk.Evidence, risk.Rationale), risk.DecisionType);

            case Subjects.FleetRecommendation:
                var fleet = evt.Read<FleetRecommendation>();
                return Offer(new InboxItem(
                    fleet.Id, InboxItemKind.ManualDispatch, evt.Id, fleet.Agent, evt.SimTimeMs,
                    $"{fleet.TruckId}: {fleet.Recommendation}",
                    $"Fleet dispatch gave up re-planning {fleet.TruckId}.",
                    null, [], fleet.Evidence, fleet.Rationale), fleet.DecisionType);

            case Subjects.MaintenanceWindowProposed:
                var window = evt.Read<MaintenanceWindow>();
                var offered = Offer(new InboxItem(
                    window.Id, InboxItemKind.MaintenanceWindow, evt.Id, window.Agent, evt.SimTimeMs,
                    $"Maintenance on {window.Equipment} in {window.Zone}",
                    $"{SimClock.Format(window.StartSimTimeMs)} to {SimClock.Format(window.EndSimTimeMs)}{(window.BroughtForward ? ", brought forward" : "")} — {window.Reason}",
                    null, [], window.Evidence, window.Rationale), window.DecisionType);
                return Supersede(window.Supersedes) | offered;

            case Subjects.ShiftRosterProposed:
                var roster = evt.Read<ShiftRosterProposal>();
                return Offer(new InboxItem(
                    roster.Id, InboxItemKind.ShiftRoster, evt.Id, roster.Agent, evt.SimTimeMs,
                    $"Reassign {roster.CrewId}: {roster.FromZone} to {roster.ToZone}",
                    $"Until {SimClock.Format(roster.UntilSimTimeMs)}; {(roster.Violations.Count == 0 ? "no violations" : $"{roster.Violations.Count} flagged")}.",
                    null, roster.Violations, roster.Evidence, roster.Rationale), roster.DecisionType);

            case Subjects.HumanDecision:
                var decision = evt.Read<HumanDecision>();
                if (items.FirstOrDefault(i => i.Id == decision.RecommendationId) is not { } decided ||
                    decided.State is InboxItemState.Approved or InboxItemState.Rejected)
                {
                    return false;
                }

                items = items.Remove(decided).Add(decided with
                {
                    State = decision.Outcome == DecisionOutcome.Approved ? InboxItemState.Approved : InboxItemState.Rejected,
                    DecidedBy = evt.Source == Source ? $"{decision.Role} (inbox)" : $"{decision.Role} ({evt.Source})",
                    Comment = decision.Comment,
                    DecisionEventId = evt.Id,
                    DecidedAtSimTimeMs = evt.SimTimeMs,
                });
                return true;

            default:
                return false;
        }
    }

    private bool Offer(InboxItem item, DecisionType type)
    {
        if (type != DecisionType.HumanDecision || items.Any(i => i.Id == item.Id))
        {
            return false;
        }

        items = items.Add(item);
        return true;
    }

    private bool Supersede(string? id)
    {
        if (id is null || items.FirstOrDefault(i => i.Id == id) is not { State: InboxItemState.Open } old)
        {
            return false;
        }

        items = items.Remove(old).Add(old with { State = InboxItemState.Superseded });
        return true;
    }

    private void Reset()
    {
        run++;
        seen.Clear();
        items = [];
        latest = null;
        waiting = null;
    }

    private static string Lower(TarpLevel level) => level.ToString().ToLowerInvariant();
}
