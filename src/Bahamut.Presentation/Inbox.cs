using System.Collections.Immutable;
using Bahamut.Contracts;
using Bahamut.Safety.Envelope;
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

    /// <summary>
    /// An autonomous truck waits in manual dispatch (<c>fleet.state</c>): a person picks a route and sends a
    /// dispatch command (increment 16). Not an agent's recommendation, so there is no approve or reject.
    /// </summary>
    DispatchTruck,
}

/// <summary>
/// A fixed route a person can send a waiting truck on: the shortest to its destination, judged in advance (increment 22a,
/// <see cref="RouteCheck"/>). <paramref name="Blocked"/> is the plain reason the envelope would reject it, or null.
/// </summary>
public sealed record DispatchRoute(string Destination, IReadOnlyList<string> Nodes, int Metres, string? Blocked = null)
{
    public bool Allowed => Blocked is null;

    public string Text => $"to {PlainText.Place(Destination)} via {string.Join(" > ", Nodes)} ({Metres:N0} m)";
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
/// <param name="Zone">The zone the item concerns (a maintenance window's zone), if any.</param>
/// <param name="StartsAtSimTimeMs">When a maintenance window starts (increment 18e).</param>
/// <param name="RequiredQualification">Who must do a maintenance window's work, e.g. "fitter".</param>
/// <param name="Why">One plain line on why the item is here, for the control room (increment 18f).</param>
/// <param name="Flag">At most one flag in plain words, e.g. "Fitter would work 10 h 35 min (limit 10 h)" (increment 18f).</param>
/// <param name="Conflicts">
/// Another agent's flags that bear on this item (increment 18e): for a maintenance window, Shift Planning's latest fatigue
/// flags on people with the required qualification in the crew that worked the window's zone. A join in the inbox, so it
/// follows when the roster arrives after the window.
/// </param>
/// <param name="Person">
/// The person the item is about (increment 22c): a roster's flagged member, or the flagged person a maintenance window needs.
/// Both cards carry the same chip, so the audience sees two agents point at one person.
/// </param>
/// <param name="SamePerson">On a maintenance window: "Same person, flagged by Shift Planning", when <paramref name="Person"/> comes from another agent's flag.</param>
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
    long? DecidedAtSimTimeMs = null,
    string? TruckId = null,
    IReadOnlyList<DispatchRoute>? Routes = null,
    string? CommandId = null,
    string? Rejection = null,
    string? Zone = null,
    long? StartsAtSimTimeMs = null,
    string? RequiredQualification = null,
    IReadOnlyList<string>? Conflicts = null,
    string? Why = null,
    string? Flag = null,
    PersonChip? Person = null,
    string? SamePerson = null)
{
    /// <summary>Flags from other agents on this item (see <c>Conflicts</c>); empty if none.</summary>
    public IReadOnlyList<string> ConflictFlags => Conflicts ?? [];

    /// <summary>For <see cref="InboxItemKind.DispatchTruck"/>: one route per destination, allowed ones first (increment 22a).</summary>
    public IReadOnlyList<DispatchRoute> DispatchRoutes => Routes ?? [];

    /// <summary>A waiting truck with no route the envelope would allow right now: "No safe route right now: truck-a waits".</summary>
    public bool NoSafeRoute => Kind == InboxItemKind.DispatchTruck && !DispatchRoutes.Any(r => r.Allowed);

    /// <summary>A card about a truck that waits for a person (increment 22a): the hand-over or the dispatch by hand.</summary>
    public bool IsWaitingTruck => Kind is InboxItemKind.ManualDispatch or InboxItemKind.DispatchTruck;

    public InboxEffect Effect => Inbox.EffectOf(Kind);

    /// <summary>Still waiting for a person (including a decision on its way to the bus).</summary>
    public bool IsOpen => State is InboxItemState.Open or InboxItemState.Sent;

    public string SimTime => SimClock.Format(SimTimeMs);

    /// <summary>
    /// Who raised the item (increment 18c): an agent's recommendation, or the simulated fleet reporting a truck that
    /// waits in manual dispatch; such a card names the agent that stopped the truck when there is one (increment 22a).
    /// </summary>
    public Provenance Provenance => Feed.AgentNames.Contains(Agent) ? Provenance.Agent : Provenance.World;

    /// <summary>The label next to the provenance mark: the agent's name, or the source.</summary>
    /// <remarks>A waiting truck no agent stopped is reported by the fleet, never by a component name such as <c>fleet-sim</c> (increment 22a).</remarks>
    public string By => Agent == FleetSimulator.ComponentName ? "fleet" : Origins.AgentDisplayName(Agent);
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
/// <item>A truck waiting in manual dispatch is a <see cref="InboxItemKind.DispatchTruck"/> item. <see cref="Dispatch"/>
/// builds one person's command for it (<see cref="FleetCommand.Controller"/>, on <c>fleet.cmd.proposed</c>);
/// the envelope judges it. A rejection re-opens the item with the broken rules; the item is done when the
/// truck reports driving that command, or superseded when it leaves manual dispatch otherwise. It supersedes an open
/// "hand over to a person" recommendation for the same truck: the truck is with people already (increment 18g).</item>
/// <item>One card per waiting truck (increment 22a): the hand-over and the dispatch by hand are titled alike ("truck-a waits
/// safely at the decline", where the truck is now) and name the agent that stopped the truck, never a component. A dispatch
/// item offers one route per destination, judged in advance with the envelope's rules on the envelope's inputs, folded from
/// the same events (<see cref="RouteCheck"/>); only an allowed route can be dispatched.</item>
/// </list>
/// </summary>
public sealed class Inbox
{
    /// <summary>The role every decision from this inbox carries: only the safety officer decides (increment 29).</summary>
    public const string Role = Staff.SafetyOfficer;

    /// <summary>Source and id prefix of the inbox's events.</summary>
    public const string Source = "inbox";

    private readonly Lock gate = new();
    private readonly HashSet<string> seen = new(StringComparer.Ordinal);
    private ImmutableList<InboxItem> items = [];
    private readonly Dictionary<string, string> subjects = new(StringComparer.Ordinal);
    private ImmutableSortedDictionary<string, CrewPosition> crews = ImmutableSortedDictionary.Create<string, CrewPosition>(StringComparer.Ordinal);
    private ImmutableSortedDictionary<string, ShiftRosterProposal> rosters = ImmutableSortedDictionary.Create<string, ShiftRosterProposal>(StringComparer.Ordinal);
    private EnvelopeState envelope = EnvelopeState.Initial;
    private ImmutableSortedDictionary<string, string> proposers = ImmutableSortedDictionary.Create<string, string>(StringComparer.Ordinal);
    private int run;
    private int commands;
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
                    [.. items.Where(i => i.IsOpen).OrderBy(i => i.SimTimeMs).Select(Join)],
                    [.. items.Where(i => !i.IsOpen).Reverse().Select(Join)],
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
        InboxItemKind.ManualDispatch => new(true,
            "Hands the truck to people: it waits in manual dispatch and appears here to be dispatched by hand (fleet simulator).",
            "Logged only; the truck stays where fleet dispatch stopped it."),
        InboxItemKind.MaintenanceWindow => new(false,
            "Logged only: the demo does not schedule maintenance.",
            "Logged only."),
        InboxItemKind.ShiftRoster => new(false,
            "Logged only: the crew is not reassigned; flagged violations stay on record.",
            "Logged only."),
        InboxItemKind.DispatchTruck => new(true,
            "Dispatch: sends the truck on the chosen route as a person's command; the safety envelope judges it like any proposal (E1–E4), then the fleet simulator drives it.",
            "No reject: the truck waits in manual dispatch until someone dispatches it."),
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

            subjects[evt.Id] = evt.Subject;
            var before = (latest, waiting);
            latest = latest is { } l ? Math.Max(l, evt.SimTimeMs) : evt.SimTimeMs;
            if (evt.Subject == Subjects.SimStatus)
            {
                var status = evt.Read<SimStatus>();
                waiting = status.State == SimState.Waiting ? status : null;
            }

            var judged = envelope;
            envelope = EnvelopeRules.Apply(envelope, evt).State;
            changed = Apply(evt) || before != (latest, waiting) || (envelope != judged && items.Any(i => i is { IsOpen: true, IsWaitingTruck: true }));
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
    /// call <see cref="Revert"/> if publishing it failed. It records <paramref name="person"/> (increment 29), who must be the
    /// safety officer (<see cref="Role"/>); null for anyone else.
    /// </summary>
    public BusEvent? Decide(StaffMember person, string itemId, DecisionOutcome outcome, string? comment = null)
    {
        ArgumentNullException.ThrowIfNull(person);
        ArgumentNullException.ThrowIfNull(itemId);
        BusEvent decision;
        lock (gate)
        {
            if (person.Role != Role || items.FirstOrDefault(i => i.Id == itemId) is not { State: InboxItemState.Open } item || item.Kind == InboxItemKind.DispatchTruck)
            {
                return null;
            }

            var id = $"{Source}-{itemId}";
            var at = latest ?? item.SimTimeMs;
            decision = BusEvent.Create(id, Subjects.HumanDecision, at, Source, new HumanDecision(itemId, outcome, Role, string.IsNullOrWhiteSpace(comment) ? null : comment.Trim(), person.Name));
            items = items.Replace(item, item with { State = InboxItemState.Sent, DecisionEventId = id });
        }

        Changed?.Invoke();
        return decision;
    }

    /// <summary>
    /// A person's dispatch command for an open <see cref="InboxItemKind.DispatchTruck"/> item on one of its
    /// <see cref="InboxItem.DispatchRoutes"/>, or null if the item is not open or the route is not offered. The
    /// item becomes <see cref="InboxItemState.Sent"/> until the envelope's verdict comes back; call
    /// <see cref="Revert"/> if publishing it failed. Only the controller dispatches (increment 29); the command's reason names
    /// <paramref name="person"/>.
    /// </summary>
    public BusEvent? Dispatch(StaffMember person, string itemId, IReadOnlyList<string> route)
    {
        ArgumentNullException.ThrowIfNull(person);
        ArgumentNullException.ThrowIfNull(itemId);
        ArgumentNullException.ThrowIfNull(route);
        BusEvent command;
        lock (gate)
        {
            if (person.Role != Staff.Controller || items.FirstOrDefault(i => i.Id == itemId) is not { State: InboxItemState.Open, Kind: InboxItemKind.DispatchTruck, TruckId: { } truckId } item ||
                !RouteCheck.For(envelope, truckId).Any(r => r.Allowed && r.Nodes.SequenceEqual(route, StringComparer.Ordinal)))
            {
                return null;
            }

            var number = ++commands;
            var commandId = $"{FleetCommand.Controller}-cmd-{number:D4}";
            command = BusEvent.Create(
                $"{Source}-dispatch-{number:D4}",
                Subjects.FleetCommandProposed,
                latest ?? item.SimTimeMs,
                Source,
                new FleetCommand(commandId, truckId, [.. route], FleetCommand.Controller, $"dispatched by hand from the inbox by {person.Name}", [item.EventId]));
            items = items.Replace(item, item with { State = InboxItemState.Sent, CommandId = commandId, Comment = $"via {string.Join(" > ", route)}", Rejection = null });
        }

        Changed?.Invoke();
        return command;
    }

    /// <summary>Re-opens an item whose decision or dispatch command could not be published.</summary>
    public void Revert(string itemId)
    {
        lock (gate)
        {
            if (items.FirstOrDefault(i => i.Id == itemId) is not { State: InboxItemState.Sent } item)
            {
                return;
            }

            items = items.Replace(item, item with { State = InboxItemState.Open, DecisionEventId = null, CommandId = null, Comment = null });
        }

        Changed?.Invoke();
    }

    private bool Apply(BusEvent evt)
    {
        switch (evt.Subject)
        {
            case Subjects.CrewPosition:
                var crew = evt.Read<CrewPosition>();
                crews = crews.SetItem(crew.CrewId, crew);
                return false;

            case Subjects.RiskRecommendation:
                var risk = evt.Read<RiskRecommendation>();
                string[] here = [.. crews.Values.Where(c => c.Zone == risk.Zone && c.Headcount > 0).Select(c => c.CrewId)];
                return Offer(new InboxItem(
                    risk.Id, InboxItemKind.WithdrawCrew, evt.Id, risk.Agent, evt.SimTimeMs,
                    $"Withdraw {(here.Length == 0 ? "everyone" : PlainText.Join(here))} from {risk.Zone}",
                    $"{risk.Tarp.Id} at {Lower(risk.Tarp.Level)}: {risk.Recommendation}",
                    risk.Tarp.Level, [], risk.Evidence, risk.Rationale,
                    Zone: risk.Zone,
                    Why: PlainText.LevelLine(risk.Zone, risk.Tarp.Level, risk.Evidence, id => subjects.GetValueOrDefault(id))), risk.DecisionType);

            case Subjects.FleetRecommendation:
                var fleet = evt.Read<FleetRecommendation>();
                return Offer(new InboxItem(
                    fleet.Id, InboxItemKind.ManualDispatch, evt.Id, fleet.Agent, evt.SimTimeMs,
                    WaitsTitle(fleet.TruckId),
                    $"Fleet dispatch gave up re-planning {fleet.TruckId}.",
                    null, [], fleet.Evidence, fleet.Rationale, TruckId: fleet.TruckId,
                    Why: $"Fleet Dispatch found no safe route for {fleet.TruckId}"), fleet.DecisionType);

            case Subjects.MaintenanceWindowProposed:
                var window = evt.Read<MaintenanceWindow>();
                var offered = Offer(new InboxItem(
                    window.Id, InboxItemKind.MaintenanceWindow, evt.Id, window.Agent, evt.SimTimeMs,
                    window.BroughtForward ? $"Repair {window.Equipment} in {window.Zone} now" : $"Service {window.Equipment} at the next shift change",
                    $"{SimClock.Format(window.StartSimTimeMs)} to {SimClock.Format(window.EndSimTimeMs)}{(window.BroughtForward ? ", brought forward" : "")}; needs a {window.RequiredQualification} — {window.Reason}",
                    null, [], window.Evidence, window.Rationale,
                    Zone: window.Zone, StartsAtSimTimeMs: window.StartSimTimeMs, RequiredQualification: window.RequiredQualification,
                    Why: window.BroughtForward
                        ? $"{window.Zone} is empty and closed anyway; the work needs a {window.RequiredQualification}"
                        : $"{window.Equipment} vibration is rising"), window.DecisionType);
                return Supersede(window.Supersedes) | offered;

            case Subjects.ShiftRosterProposed:
                var roster = evt.Read<ShiftRosterProposal>();
                var joined = items.Any(i => i.Kind == InboxItemKind.MaintenanceWindow && i.Zone == roster.FromZone);
                rosters = rosters.SetItem(roster.CrewId, roster);
                return joined | Offer(new InboxItem(
                    roster.Id, InboxItemKind.ShiftRoster, evt.Id, roster.Agent, evt.SimTimeMs,
                    $"Move {roster.CrewId} to {roster.ToZone} for the rest of the shift",
                    $"Until {SimClock.Format(roster.UntilSimTimeMs)}; {(roster.Violations.Count == 0 ? "no violations" : $"{roster.Violations.Count} flagged")}.",
                    null, roster.Violations, roster.Evidence, roster.Rationale,
                    Why: $"{roster.CrewId} was withdrawn from {roster.FromZone}",
                    Flag: roster.Members.FirstOrDefault(m => m.FatigueViolation) is { } tired ? PlainText.FatigueFlag(tired)
                        : roster.SkillGaps is [var gap, ..] ? PlainText.SkillFlag(gap) : null,
                    Person: roster.Members.FirstOrDefault(m => m.FatigueViolation) is { } flaggedMember ? People.Chip(roster.CrewId, flaggedMember) : null), roster.DecisionType);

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
                    DecidedBy = $"{Origins.PersonLabel(decision.Person, decision.Role)} ({(evt.Source == Source ? "inbox" : evt.Source)})",
                    Comment = decision.Comment,
                    DecisionEventId = evt.Id,
                    DecidedAtSimTimeMs = evt.SimTimeMs,
                });
                return true;

            case Subjects.FleetCommandApproved:
                var approvedCommand = evt.Read<FleetCommand>();
                proposers = proposers.SetItem(approvedCommand.Id, approvedCommand.ProposedBy);
                return false;

            case Subjects.FleetState:
                return OnFleetState(evt.Read<FleetState>(), evt);

            case Subjects.EnvelopeVerdict:
                var verdict = evt.Read<EnvelopeVerdict>();
                if (items.FirstOrDefault(i => i.State == InboxItemState.Sent && i.CommandId == verdict.CommandId) is not { } sent || verdict.Approved)
                {
                    return false; // approved: done once the truck reports driving it
                }

                items = items.Replace(sent, sent with
                {
                    State = InboxItemState.Open,
                    CommandId = null,
                    Comment = null,
                    Rejection = $"The envelope rejected {sent.Comment}: {string.Join("; ", verdict.Violations.Select(v => $"{v.Rule} {v.Detail}"))}. Choose another route.",
                });
                return true;

            default:
                return false;
        }
    }

    /// <summary>Opens a dispatch item for a truck that waits in manual dispatch; closes it when the truck moves on.</summary>
    private bool OnFleetState(FleetState truck, BusEvent evt)
    {
        var current = items.FirstOrDefault(i => i.Kind == InboxItemKind.DispatchTruck && i.TruckId == truck.TruckId && i.IsOpen);
        if (truck is { Type: TruckType.Autonomous, Status: TruckStatus.ManualDispatch })
        {
            if (current is not null)
            {
                return false;
            }

            // Routes are judged when the snapshot is taken (Join): risk, locks and crews change while the truck waits.
            var stopper = StoppedBy(truck);
            items = items.Add(new InboxItem(
                $"dispatch-{truck.TruckId}-{evt.Id}", InboxItemKind.DispatchTruck, evt.Id, stopper ?? evt.Source, evt.SimTimeMs,
                WaitsTitle(truck.TruckId),
                $"{truck.TruckId} (autonomous) waits in manual dispatch at {truck.Node}; its loading point is {truck.LoadingPoint}. Fleet dispatch no longer drives it.",
                null, [], [evt.Id], null, TruckId: truck.TruckId,
                Why: "No agent drives it; a person dispatches it by hand"));
            foreach (var handOver in items.Where(i => i is { Kind: InboxItemKind.ManualDispatch, IsOpen: true } && i.TruckId == truck.TruckId).ToList())
            {
                Supersede(handOver.Id);
            }

            return true;
        }

        if (current is null)
        {
            return false;
        }

        var dispatched = current.CommandId is { } commandId && truck.CommandId == commandId;
        items = items.Remove(current).Add(current with
        {
            State = dispatched ? InboxItemState.Approved : InboxItemState.Superseded,
            DecidedBy = dispatched ? $"{FleetCommand.Controller} (inbox)" : null,
            DecisionEventId = dispatched ? evt.Id : current.DecisionEventId,
            DecidedAtSimTimeMs = evt.SimTimeMs,
        });
        return true;
    }

    // A maintenance window shows Shift Planning's latest flags on the people who would do the work (increment 18e).
    private InboxItem Join(InboxItem item)
    {
        if (item is { IsOpen: true, IsWaitingTruck: true, TruckId: { } truckId })
        {
            return item with
            {
                Title = WaitsTitle(truckId),
                Routes = item.Kind == InboxItemKind.DispatchTruck ? RouteCheck.For(envelope, truckId) : null,
            };
        }

        if (item is not { Kind: InboxItemKind.MaintenanceWindow, Zone: { } zone, RequiredQualification: { } qualification })
        {
            return item;
        }

        var flagged = rosters.Values
            .Where(r => r.FromZone == zone)
            .SelectMany(r => r.Members.Where(m => m.FatigueViolation && m.Qualification == qualification).Select(m => (Roster: r, Member: m)))
            .ToList();
        string[] conflicts =
        [
            .. flagged.SelectMany(f => f.Roster.Violations
                .Where(v => v.StartsWith(f.Member.PersonId + " ", StringComparison.Ordinal))
                .Select(v => $"{Origins.AgentDisplayName(f.Roster.Agent)} flags {v}")),
        ];
        return conflicts.Length == 0
            ? item
            : item with
            {
                Conflicts = conflicts,
                Flag = PlainText.FatigueFlag(flagged[0].Member),
                Person = People.Chip(flagged[0].Roster.CrewId, flagged[0].Member),
                SamePerson = $"Same person, flagged by {Origins.AgentDisplayName(flagged[0].Roster.Agent)}",
            };
    }

    /// <summary>"truck-a waits safely at the decline": where the truck is now (increment 22a).</summary>
    private string WaitsTitle(string truckId) =>
        envelope.Trucks.TryGetValue(truckId, out var truck) ? $"{truckId} waits safely at {PlainText.Place(truck.Node)}" : $"{truckId} waits safely";

    /// <summary>
    /// The agent that stopped the truck (increment 22a): the one that handed it over to a person, else the one whose approved
    /// command it last drove (a kill switch leaves it where that command put it); null if none did.
    /// </summary>
    private string? StoppedBy(FleetState truck) =>
        items.LastOrDefault(i => i.Kind == InboxItemKind.ManualDispatch && i.TruckId == truck.TruckId)?.Agent
        ?? (truck.CommandId is { } id && proposers.TryGetValue(id, out var by) && Feed.AgentNames.Contains(by) ? by : null);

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
        rosters = rosters.Clear();
        crews = crews.Clear();
        subjects.Clear();
        commands = 0;
        envelope = EnvelopeState.Initial;
        proposers = proposers.Clear();
        latest = null;
        waiting = null;
    }

    private static string Lower(TarpLevel level) => level.ToString().ToLowerInvariant();
}
