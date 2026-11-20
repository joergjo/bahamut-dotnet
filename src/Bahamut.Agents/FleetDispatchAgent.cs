using System.Collections.Immutable;
using Bahamut.Agents.Core;
using Bahamut.Contracts;

namespace Bahamut.Agents.FleetDispatch;

/// <summary>An open re-plan for one truck: the routes still to try and what was rejected so far.</summary>
public sealed record DispatchPlan(
    string TruckId,
    string Destination,
    string Trigger,
    ImmutableList<string> Evidence,
    int Attempt,
    string CommandId,
    ImmutableList<IReadOnlyList<string>> RemainingRoutes,
    ImmutableList<string> Rejections);

public sealed record FleetDispatchState(
    ImmutableSortedDictionary<string, FleetState> Trucks,
    ImmutableSortedDictionary<string, (TarpLevel Level, string EventId)> Levels,
    ImmutableSortedDictionary<string, string> Locks,
    ImmutableSortedDictionary<string, CrewPosition> Crews,
    ImmutableSortedDictionary<string, DispatchPlan> Pending,
    ImmutableSortedSet<string> Manual,
    int Commands)
{
    public TarpLevel LevelOf(string zone) => Levels.TryGetValue(zone, out var l) ? l.Level : TarpLevel.Green;

    public bool IsClosed(string zone) => Locks.ContainsKey(zone) || LevelOf(zone) >= TarpLevel.Orange;

    /// <summary>A crew with people works in <paramref name="zone"/>: no autonomous truck goes there (increment 19).</summary>
    public bool HasPeople(string zone) => Crews.Values.Any(c => c.Zone == zone && c.Headcount > 0);
}

/// <summary>
/// Fleet Dispatch Agent (autonomy L3: acts within the envelope). When a zone turns orange or above or
/// gets locked, every autonomous truck whose remaining route enters a closed zone is re-planned:
/// <list type="number">
/// <item>Destination: kept if still open, otherwise the nearest loading zone that is not locked, below
/// orange and free of crews (autonomous trucks do not load where people work).</item>
/// <item>Routes: the fixed routes to it, shortest first. Dispatch does not judge them; the safety
/// envelope does. On rejection the next route is proposed.</item>
/// <item>After <see cref="MaxAttempts"/> rejections (or with no route or destination left) it proposes a
/// stop where the truck is and recommends manual dispatch; a person decides.</item>
/// </list>
/// When a loading zone opens (its lock is released, or a survey report clears it), every idle autonomous truck whose
/// loading point it is gets sent there the same way: fixed routes, shortest first, judged by the envelope (increment 18g).
/// Dispatch trusts a survey report: the zone counts as open for its planning until a newer lock event says otherwise.
/// The safety layer does not read survey reports, so a wrong report cannot open a locked zone.
/// People (increment 19): a zone with people is never a destination, and when a crew moves into a zone on a truck's
/// remaining route, that truck is re-planned the same way. The scenario's start plan is not re-planned for the crews
/// already there at the start (decided with the user, 2026-11-19); the envelope (E7) and the exclusion zone controller
/// (X6) keep trucks out of zones with people.
/// Fail-safe (increment 20): when a truck the fleet simulator stopped for a missing safety heartbeat is idle again, it is sent
/// to its loading point the same way.
/// Haul cycle (increment 26a): the fleet proposes an autonomous truck's next leg itself (<see cref="HaulCycle.Proposer"/>, the
/// shortest route). When the envelope rejects one, dispatch takes over that leg: the other fixed routes to the crusher with a
/// load, or to the loading point without (the nearest open one if it is closed or has people), then manual dispatch as above.
/// A loaded truck that is sent on goes to the crusher first.
/// Deterministic: fixed rules, simulated time, ids from a counter in the state.
/// </summary>
public sealed class FleetDispatchAgent : IAgent<FleetDispatchState>
{
    public const string AgentName = "fleet-dispatch";
    public const int MaxAttempts = 3;
    public const string ManualDispatch = "Manual dispatch";

    /// <summary>Versioned rationale prompt (Prompts/fleet-dispatch.prompt.txt), loaded once so <see cref="Decide"/> stays free of I/O.</summary>
    public static PromptTemplate RationalePrompt { get; } =
        PromptTemplate.FromEmbeddedResource(typeof(FleetDispatchAgent).Assembly, "fleet-dispatch.prompt.txt");

    public string Name => AgentName;

    public string Version => "0.1.0";

    public IReadOnlyList<string> Subscriptions { get; } =
    [
        Subjects.RiskZone,
        Subjects.ZoneLock,
        Subjects.FleetState,
        Subjects.CrewPosition,
        Subjects.EnvelopeVerdict,
        Subjects.SurveyReport,
    ];

    public FleetDispatchState InitialState { get; } = new(
        ImmutableSortedDictionary.Create<string, FleetState>(StringComparer.Ordinal),
        ImmutableSortedDictionary.Create<string, (TarpLevel, string)>(StringComparer.Ordinal),
        ImmutableSortedDictionary.Create<string, string>(StringComparer.Ordinal),
        ImmutableSortedDictionary.Create<string, CrewPosition>(StringComparer.Ordinal),
        ImmutableSortedDictionary.Create<string, DispatchPlan>(StringComparer.Ordinal),
        ImmutableSortedSet.Create<string>(StringComparer.Ordinal),
        Commands: 0);

    public AgentStep<FleetDispatchState> Decide(FleetDispatchState state, BusEvent evt)
    {
        switch (evt.Subject)
        {
            case Subjects.FleetState:
                var truck = evt.Read<FleetState>();
                var was = state.Trucks.GetValueOrDefault(truck.TruckId)?.Status;
                var trigger = (was, truck.Status) switch
                {
                    (TruckStatus.FailSafe, TruckStatus.Idle) => $"the safety layer is back after a fail-safe stop of {truck.TruckId}",
                    (TruckStatus.ManualDispatch, TruckStatus.Idle) => $"a person switched autonomy back on for {truck.TruckId}",
                    (TruckStatus.Halted, TruckStatus.Idle) => $"the halt of {truck.TruckId} is lifted",
                    _ => null,
                };
                state = state with { Trucks = state.Trucks.SetItem(truck.TruckId, truck) };
                return trigger is not null
                    ? SendOn(state, truck, trigger, evt.Id)
                    : AgentStep<FleetDispatchState>.Unchanged(state);

            case Subjects.CrewPosition:
                var crew = evt.Read<CrewPosition>();
                var moved = state.Crews.TryGetValue(crew.CrewId, out var before) && before.Zone != crew.Zone && crew.Headcount > 0;
                state = state with { Crews = state.Crews.SetItem(crew.CrewId, crew) };
                return moved
                    ? Replan(state, $"{crew.CrewId} moved into {crew.Zone}", evt.Id, zone => zone == crew.Zone)
                    : AgentStep<FleetDispatchState>.Unchanged(state);

            case Subjects.RiskZone:
                var risk = evt.Read<RiskZone>();
                state = state with { Levels = state.Levels.SetItem(risk.Zone, (risk.Level, evt.Id)) };
                return risk.Level >= TarpLevel.Orange
                    ? Replan(state, $"{risk.Zone} is at {Level(risk.Level)}", evt.Id)
                    : AgentStep<FleetDispatchState>.Unchanged(state);

            case Subjects.ZoneLock:
                var zoneLock = evt.Read<ZoneLock>();
                state = state with { Locks = zoneLock.Locked ? state.Locks.SetItem(zoneLock.Zone, evt.Id) : state.Locks.Remove(zoneLock.Zone) };
                return zoneLock.Locked
                    ? Replan(state, $"{zoneLock.Zone} is locked ({zoneLock.Reason})", evt.Id)
                    : SendToOpened(state, zoneLock.Zone, $"{zoneLock.Zone} is open again ({zoneLock.Reason})", evt.Id);

            case Subjects.SurveyReport:
                var report = evt.Read<SurveyReport>();
                if (report.Status != SurveyReport.Cleared)
                {
                    return AgentStep<FleetDispatchState>.Unchanged(state);
                }

                state = state with { Locks = state.Locks.Remove(report.Zone) };
                return SendToOpened(state, report.Zone, $"a survey report cleared {report.Zone} for re-entry", evt.Id);

            case Subjects.EnvelopeVerdict:
                return OnVerdict(state, evt.Read<EnvelopeVerdict>(), evt.Id);

            default:
                return AgentStep<FleetDispatchState>.Unchanged(state);
        }
    }

    // ---- Re-planning -----------------------------------------------------------------------------

    /// <summary>
    /// Starts a re-plan for every autonomous truck whose remaining route enters a closed zone (or, with
    /// <paramref name="blocked"/>, a zone it names: one a crew just moved into).
    /// </summary>
    private AgentStep<FleetDispatchState> Replan(FleetDispatchState state, string trigger, string triggerId, Func<string, bool>? blocked = null)
    {
        blocked ??= state.IsClosed;
        var outputs = new List<AgentOutput>();
        foreach (var truck in state.Trucks.Values)
        {
            if (truck is not { Type: TruckType.Autonomous, Status: TruckStatus.EnRoute } ||
                state.Pending.ContainsKey(truck.TruckId) ||
                state.Manual.Contains(truck.TruckId) ||
                !Remaining(truck).Any(blocked))
            {
                continue;
            }

            var evidence = ImmutableList.Create(triggerId);
            var destination = state.IsClosed(truck.Route[^1]) || state.HasPeople(truck.Route[^1]) ? NewDestination(state, truck.Node) : truck.Route[^1];
            var routes = destination is null ? [] : MineLayout.Routes(truck.Node, destination).ToImmutableList();
            var plan = new DispatchPlan(truck.TruckId, destination ?? "none", trigger, evidence, 0, "", routes, []);
            (state, var output) = Next(state, plan);
            outputs.AddRange(output);
        }

        return new AgentStep<FleetDispatchState>(state, outputs);
    }

    /// <summary>
    /// <paramref name="zone"/> has opened: every idle autonomous truck that loads there and is not there yet is sent to it
    /// (fixed routes, shortest first, the envelope decides).
    /// </summary>
    private AgentStep<FleetDispatchState> SendToOpened(FleetDispatchState state, string zone, string trigger, string triggerId)
    {
        if (state.IsClosed(zone) || state.HasPeople(zone))
        {
            return AgentStep<FleetDispatchState>.Unchanged(state); // still orange or above, or people work there
        }

        var outputs = new List<AgentOutput>();
        foreach (var truck in state.Trucks.Values)
        {
            if (truck is not { Type: TruckType.Autonomous, Status: TruckStatus.Idle, Loaded: false } ||
                truck.LoadingPoint != zone ||
                truck.Node == zone ||
                state.Pending.ContainsKey(truck.TruckId) ||
                state.Manual.Contains(truck.TruckId))
            {
                continue;
            }

            var routes = MineLayout.Routes(truck.Node, zone).ToImmutableList();
            var plan = new DispatchPlan(truck.TruckId, zone, trigger, ImmutableList.Create(triggerId), 0, "", routes, []);
            (state, var output) = Next(state, plan);
            outputs.AddRange(output);
        }

        return new AgentStep<FleetDispatchState>(state, outputs);
    }

    /// <summary>
    /// The fail-safe stop is over (the safety layer's heartbeat is back, increment 20), a person switched autonomy back on
    /// (increment 21), or the safety layer lifted the truck's halt (X5, increment 25): the truck is sent to its loading point, or to the nearest open one when its own is closed or has people
    /// (fixed routes, shortest first, the envelope decides).
    /// </summary>
    private AgentStep<FleetDispatchState> SendOn(FleetDispatchState state, FleetState truck, string trigger, string triggerId)
    {
        if (truck.Type != TruckType.Autonomous || state.Pending.ContainsKey(truck.TruckId) || state.Manual.Contains(truck.TruckId))
        {
            return AgentStep<FleetDispatchState>.Unchanged(state);
        }

        var destination = Destination(state, truck);
        if (destination == truck.Node)
        {
            return AgentStep<FleetDispatchState>.Unchanged(state); // already where it loads
        }

        var routes = destination is null ? [] : MineLayout.Routes(truck.Node, destination).ToImmutableList();
        var plan = new DispatchPlan(truck.TruckId, destination ?? "none", trigger, ImmutableList.Create(triggerId), 0, "", routes, []);
        var (next, outputs) = Next(state, plan);
        return new AgentStep<FleetDispatchState>(next, outputs);
    }

    private AgentStep<FleetDispatchState> OnVerdict(FleetDispatchState state, EnvelopeVerdict verdict, string verdictId)
    {
        var plan = state.Pending.Values.FirstOrDefault(p => p.CommandId == verdict.CommandId);
        if (plan is null)
        {
            return verdict.Approved || !verdict.CommandId.StartsWith(HaulCycle.Proposer + "-", StringComparison.Ordinal)
                ? AgentStep<FleetDispatchState>.Unchanged(state)
                : TakeOverLeg(state, verdict, verdictId);
        }

        if (verdict.Approved)
        {
            return AgentStep<FleetDispatchState>.Unchanged(state with { Pending = state.Pending.Remove(plan.TruckId) });
        }

        var reasons = string.Join("; ", verdict.Violations.Select(v => $"{v.Rule} {v.Detail}"));
        var rejected = plan with
        {
            Evidence = plan.Evidence.Add(verdictId),
            Rejections = plan.Rejections.Add($"attempt {plan.Attempt} rejected ({reasons})"),
        };
        var (next, outputs) = Next(state, rejected);
        return new AgentStep<FleetDispatchState>(next, outputs);
    }

    /// <summary>Proposes the next route of the plan, or gives up: stop where the truck is, recommend manual dispatch.</summary>
    private (FleetDispatchState State, IReadOnlyList<AgentOutput> Outputs) Next(FleetDispatchState state, DispatchPlan plan)
    {
        var truck = state.Trucks[plan.TruckId];
        var number = state.Commands + 1;
        var commandId = $"{AgentName}-cmd-{number:D4}";
        state = state with { Commands = number };

        if (plan.Attempt < MaxAttempts && plan.RemainingRoutes.Count > 0)
        {
            var route = plan.RemainingRoutes[0];
            var attempt = plan.Attempt + 1;
            var step = $"propose route {Path(route)} to {plan.Destination} (attempt {attempt} of {MaxAttempts})";
            var reason = $"{plan.Trigger}; new route to {plan.Destination}, attempt {attempt} of {MaxAttempts}";
            var proposal = Proposal(commandId, truck, route, reason, plan, step);
            var pending = plan with { Attempt = attempt, CommandId = commandId, RemainingRoutes = plan.RemainingRoutes.RemoveAt(0) };
            return (state with { Pending = state.Pending.SetItem(plan.TruckId, pending) }, [proposal]);
        }

        // Give up: stop on the spot (a single-node route) and hand the truck to a person.
        // The step names why it gives up, so the rationale does not read as if the trigger caused the stop (increment 18g).
        var why = plan.Rejections.IsEmpty
            ? "there is no route to an open loading zone"
            : $"the safety envelope rejected {(plan.Rejections.Count == 1 ? "the only route" : $"all {plan.Rejections.Count} routes")} proposed";
        var stopStep = $"stop {truck.TruckId} at {truck.Node} and recommend manual dispatch, because {why}";
        var stop = Proposal(commandId, truck, [truck.Node], $"{plan.Trigger}; no approved route, stop and hand over to manual dispatch", plan, stopStep);
        var recommendation = Recommend(truck, plan, stopStep);
        state = state with { Pending = state.Pending.Remove(plan.TruckId), Manual = state.Manual.Add(plan.TruckId) };
        return (state, [stop, recommendation]);
    }

    private AgentOutput Proposal(string commandId, FleetState truck, IReadOnlyList<string> route, string reason, DispatchPlan plan, string step)
    {
        var draft = new FleetCommand(commandId, truck.TruckId, route, AgentName, reason, plan.Evidence);
        var inputHash = Hashing.Sha256Of(draft);
        var fallback = Fallback(truck, plan, step);
        return new AgentOutput(
            Subjects.FleetCommandProposed,
            draft,
            new RationaleRequest(inputHash, Render(truck, plan, step), fallback),
            rationale => draft with { Rationale = rationale });
    }

    private AgentOutput Recommend(FleetState truck, DispatchPlan plan, string step)
    {
        var draft = new FleetRecommendation(
            Id: $"rec-{truck.TruckId}-manual-{plan.Evidence[^1]}",
            Agent: AgentName,
            AgentVersion: Version,
            TruckId: truck.TruckId,
            Recommendation: $"{ManualDispatch} for {truck.TruckId} at {truck.Node}: no route was approved by the safety envelope.",
            DecisionType: DecisionType.HumanDecision,
            Evidence: plan.Evidence,
            InputHash: "");
        draft = draft with { InputHash = Hashing.Sha256Of(draft) };
        var final = draft;
        return new AgentOutput(
            Subjects.FleetRecommendation,
            final,
            new RationaleRequest(final.InputHash, Render(truck, plan, step), Fallback(truck, plan, step)),
            rationale => final with { Rationale = rationale });
    }

    private static RenderedPrompt Render(FleetState truck, DispatchPlan plan, string step) =>
        RationalePrompt.Render(
        [
            new("truck", truck.TruckId),
            new("node", truck.Node),
            new("trigger", plan.Trigger),
            new("step", step),
            new("previous", plan.Rejections.IsEmpty ? "none" : string.Join("; ", plan.Rejections)),
        ]);

    private static string Fallback(FleetState truck, DispatchPlan plan, string step)
    {
        var previous = plan.Rejections.IsEmpty ? "" : $" Earlier: {string.Join("; ", plan.Rejections)}.";
        return $"{Capitalise(truck.TruckId)} at {truck.Node} is re-planned because {plan.Trigger}. Next step: {step}.{previous} The safety envelope decides whether the route may be driven.";
    }

    /// <summary>
    /// The envelope rejected a haul-cycle leg (increment 26a): dispatch tries the other fixed routes of that leg, or a new loading
    /// point when the truck's own is closed or has people, then gives up as usual.
    /// </summary>
    private AgentStep<FleetDispatchState> TakeOverLeg(FleetDispatchState state, EnvelopeVerdict verdict, string verdictId)
    {
        if (!state.Trucks.TryGetValue(verdict.TruckId, out var truck) || truck.Type != TruckType.Autonomous ||
            state.Pending.ContainsKey(truck.TruckId) || state.Manual.Contains(truck.TruckId))
        {
            return AgentStep<FleetDispatchState>.Unchanged(state);
        }

        var stop = HaulCycle.NextStop(truck);
        var destination = Destination(state, truck);
        var reasons = string.Join("; ", verdict.Violations.Select(v => $"{v.Rule} {v.Detail}"));
        var trigger = $"the safety envelope rejected {truck.TruckId}'s haul-cycle leg to {stop} ({reasons})";
        var tried = HaulCycle.Leg(truck.Node, stop);
        var routes = destination is null || destination == truck.Node
            ? []
            : MineLayout.Routes(truck.Node, destination).Where(r => destination != stop || !r.SequenceEqual(tried, StringComparer.Ordinal)).ToImmutableList();
        var plan = new DispatchPlan(truck.TruckId, destination ?? "none", trigger, ImmutableList.Create(verdictId), 0, "", routes, []);
        var (next, outputs) = Next(state, plan);
        return new AgentStep<FleetDispatchState>(next, outputs);
    }

    /// <summary>
    /// Where a truck that is sent on goes: the crusher with a load; otherwise its loading point, or the nearest open one when its
    /// own is closed or has people (null when there is none).
    /// </summary>
    private static string? Destination(FleetDispatchState state, FleetState truck) =>
        truck.Loaded ? MineLayout.Crusher
        : state.IsClosed(truck.LoadingPoint) || state.HasPeople(truck.LoadingPoint) ? NewDestination(state, truck.Node)
        : truck.LoadingPoint;

    /// <summary>The nearest open loading zone without crews, or null if there is none.</summary>
    private static string? NewDestination(FleetDispatchState state, string from) =>
        MineLayout.LoadingZones
            .Where(z => z != from && !state.IsClosed(z) && !state.HasPeople(z))
            .Select(z => (Zone: z, Length: MineLayout.Routes(from, z).Select(r => MineLayout.RouteLength(r)).FirstOrDefault()))
            .Where(x => x.Length is not null)
            .OrderBy(x => x.Length)
            .ThenBy(x => x.Zone, StringComparer.Ordinal)
            .Select(x => x.Zone)
            .FirstOrDefault();

    /// <summary>Nodes the truck has yet to enter on its current route.</summary>
    private static IEnumerable<string> Remaining(FleetState truck)
    {
        var at = truck.Route.ToList().IndexOf(truck.Node);
        return at < 0 ? truck.Route : truck.Route.Skip(at + 1);
    }

    private static string Path(IReadOnlyList<string> route) => string.Join(" > ", route);

    private static string Level(TarpLevel level) => level.ToString().ToLowerInvariant();

    private static string Capitalise(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
