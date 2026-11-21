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

    /// <summary>The simulated time of the event being decided on (increment 26b).</summary>
    public long Now { get; init; }

    /// <summary>When each truck last reported (truck id to time), for estimating where it is (increment 26b).</summary>
    public ImmutableSortedDictionary<string, long> SeenAt { get; init; } = ImmutableSortedDictionary.Create<string, long>(StringComparer.Ordinal);

    /// <summary>When each truck that is loading began to (truck id to time; increment 26b).</summary>
    public ImmutableSortedDictionary<string, long> LoadingSince { get; init; } = ImmutableSortedDictionary.Create<string, long>(StringComparer.Ordinal);

    /// <summary>Advice given to a driver and not yet followed (truck id to the advised loading point; increment 26b).</summary>
    public ImmutableSortedDictionary<string, string> Advised { get; init; } = ImmutableSortedDictionary.Create<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// A person switched dispatch back on (increment 37): the trigger, until each autonomous truck has reported again (truck id to
    /// trigger); a truck that reports idle is sent on with it. The evidence is the truck's own report, not the switch: live, the
    /// switch is the presenter's event and its id differs from the script's, the fleet's report does not.
    /// </summary>
    public ImmutableSortedDictionary<string, string> HandedBack { get; init; } = ImmutableSortedDictionary.Create<string, string>(StringComparer.Ordinal);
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
/// Load assignment (increment 26b): a new loading point is the open zone where the truck would finish its next load earliest
/// (travel, the queue of trucks loading or heading there, and the load itself; ties by route length, then zone), without people
/// for an autonomous truck. A manned truck's driver gets advice (<c>fleet.advice</c>, advisory) when its loading point closes,
/// and after each dump when another zone finishes its next load earlier; the driver decides (the simulated one follows after a
/// radio delay). The scenario's start plans are not re-planned.
/// Hand-back (increment 37): when a person switches dispatch back on (its kill switch's <c>resume</c>, or <c>agents-on</c>),
/// the fleet hands back the autonomous trucks people hold; dispatch forgets its manual-dispatch list and its open plans (it missed
/// their verdicts while off) and sends each truck that reports idle to its loading point, or the nearest open one, as above. It
/// plans from what it knew before it was switched off; the envelope judges with fresh data.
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

    /// <summary>Versioned prompt of the advice to a manned truck's driver (Prompts/fleet-advice.prompt.txt, increment 26b).</summary>
    public static PromptTemplate AdvicePrompt { get; } =
        PromptTemplate.FromEmbeddedResource(typeof(FleetDispatchAgent).Assembly, "fleet-advice.prompt.txt");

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
        Subjects.KillSwitch(AgentName), // only "resume" reaches the agent (it is off at "kill")
        Subjects.HumanCommand,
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
        state = state with { Now = evt.SimTimeMs };
        switch (evt.Subject)
        {
            case var subject when subject == Subjects.KillSwitch(AgentName) && !evt.Read<ControlCommand>().SwitchesOff:
                return AgentStep<FleetDispatchState>.Unchanged(TakeBack(state, "a person switched Fleet Dispatch back on"));

            case Subjects.HumanCommand when HumanCommand.FromPerson(evt) is { Kind: HumanCommand.AgentsOn }:
                return AgentStep<FleetDispatchState>.Unchanged(TakeBack(state, "a person switched the agents back on"));

            case Subjects.FleetState when evt.Read<FleetState>() is { Type: TruckType.Autonomous } handed && state.HandedBack.TryGetValue(handed.TruckId, out var back):
                state = Track(state, handed, state.Trucks.GetValueOrDefault(handed.TruckId)?.Status);
                state = state with { Trucks = state.Trucks.SetItem(handed.TruckId, handed), HandedBack = state.HandedBack.Remove(handed.TruckId) };
                return handed is { Status: TruckStatus.Idle }
                    ? SendOn(state, handed, back, evt.Id)
                    : AgentStep<FleetDispatchState>.Unchanged(state);

            case Subjects.FleetState:
                var truck = evt.Read<FleetState>();
                var was = state.Trucks.GetValueOrDefault(truck.TruckId)?.Status;
                state = Track(state, truck, was);
                if (truck.Type == TruckType.Manned)
                {
                    state = state with { Trucks = state.Trucks.SetItem(truck.TruckId, truck) };
                    return truck.Status == TruckStatus.Dumping && was != TruckStatus.Dumping
                        ? AdviseNext(state, truck, evt.Id)
                        : AgentStep<FleetDispatchState>.Unchanged(state);
                }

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
                    ? Both(Replan(state, $"{risk.Zone} is at {Level(risk.Level)}", evt.Id), s => AdviseAway(s, risk.Zone, $"{risk.Zone} is at {Level(risk.Level)}", evt.Id))
                    : AgentStep<FleetDispatchState>.Unchanged(state);

            case Subjects.ZoneLock:
                var zoneLock = evt.Read<ZoneLock>();
                state = state with { Locks = zoneLock.Locked ? state.Locks.SetItem(zoneLock.Zone, evt.Id) : state.Locks.Remove(zoneLock.Zone) };
                return zoneLock.Locked
                    ? Both(Replan(state, $"{zoneLock.Zone} is locked ({zoneLock.Reason})", evt.Id), s => AdviseAway(s, zoneLock.Zone, $"{zoneLock.Zone} is locked ({zoneLock.Reason})", evt.Id))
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

    /// <summary>Switched back on by a person: the trucks people held are dispatch's again, and the open plans are stale.</summary>
    private static FleetDispatchState TakeBack(FleetDispatchState state, string trigger) => state with
    {
        Manual = state.Manual.Clear(),
        Pending = state.Pending.Clear(),
        HandedBack = state.Trucks.Values.Where(t => t.Type == TruckType.Autonomous)
            .ToImmutableSortedDictionary(t => t.TruckId, _ => trigger, StringComparer.Ordinal),
    };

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
            var destination = state.IsClosed(truck.Route[^1]) || state.HasPeople(truck.Route[^1]) ? NewDestination(state, truck) : truck.Route[^1];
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
    /// Where a truck that is sent on goes: the crusher with a load; otherwise its loading point, or the open one where it finishes
    /// its next load earliest when its own is closed or has people (null when there is none).
    /// </summary>
    private static string? Destination(FleetDispatchState state, FleetState truck) =>
        truck.Loaded ? MineLayout.Crusher
        : state.IsClosed(truck.LoadingPoint) || state.HasPeople(truck.LoadingPoint) ? NewDestination(state, truck)
        : truck.LoadingPoint;

    /// <summary>The open loading zone without crews where the truck finishes its next load earliest, or null if there is none.</summary>
    private static string? NewDestination(FleetDispatchState state, FleetState truck) =>
        Options(state, truck, state.Now, withPeople: false).Where(o => o.Zone != truck.Node).Select(o => o.Zone).FirstOrDefault();

    // ---- Load assignment (increment 26b) ----------------------------------------------------------

    /// <summary>A loading zone for a truck: when it would finish its next load there, and how far it drives.</summary>
    public sealed record LoadOption(string Zone, long FinishSimTimeMs, int Metres);

    /// <summary>
    /// The open loading zones (without people unless <paramref name="withPeople"/>) for a truck leaving its node at
    /// <paramref name="departs"/>, earliest finish first: travel on the shortest route, the queue of other trucks loading there or
    /// heading there (first come, first served), and the load itself; ties by route length, then zone.
    /// </summary>
    public static IReadOnlyList<LoadOption> Options(FleetDispatchState state, FleetState truck, long departs, bool withPeople)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(truck);
        var options = new List<LoadOption>();
        foreach (var zone in MineLayout.LoadingZones.Where(z => !state.IsClosed(z) && (withPeople || !state.HasPeople(z))))
        {
            var metres = zone == truck.Node ? 0 : MineLayout.RouteLength(MineLayout.Routes(truck.Node, zone)[0]) ?? int.MaxValue;
            var arrives = departs + Travel(metres);
            var starts = Math.Max(arrives, FreeAt(state, zone, truck.TruckId, arrives));
            options.Add(new LoadOption(zone, starts + HaulCycle.LoadTime, metres));
        }

        return [.. options.OrderBy(o => o.FinishSimTimeMs).ThenBy(o => o.Metres).ThenBy(o => o.Zone, StringComparer.Ordinal)];
    }

    /// <summary>When <paramref name="zone"/> is free for a truck arriving at <paramref name="arrives"/>: after every other truck loading there or arriving before it.</summary>
    private static long FreeAt(FleetDispatchState state, string zone, string self, long arrives)
    {
        var queue = new List<(long At, string Truck)>();
        foreach (var other in state.Trucks.Values.Where(t => t.TruckId != self))
        {
            var seen = state.SeenAt.GetValueOrDefault(other.TruckId, state.Now);
            if (other.Status == TruckStatus.Loading && other.Node == zone)
            {
                queue.Add((state.LoadingSince.GetValueOrDefault(other.TruckId, seen), other.TruckId));
            }
            else if (!other.Loaded && (state.Advised.GetValueOrDefault(other.TruckId) == zone ||
                                       (other.Status == TruckStatus.EnRoute && other.Route.Count > 0 && other.Route[^1] == zone && !state.Advised.ContainsKey(other.TruckId))))
            {
                var metres = other.Node == zone ? 0 : MineLayout.RouteLength(MineLayout.Routes(other.Node, zone)[0]) ?? 0;
                queue.Add((seen + Travel(metres), other.TruckId));
            }
        }

        var free = long.MinValue;
        foreach (var (at, _) in queue.Where(q => q.At <= arrives).OrderBy(q => q.At).ThenBy(q => q.Truck, StringComparer.Ordinal))
        {
            free = Math.Max(free, at) + HaulCycle.LoadTime;
        }

        return free;
    }

    private static long Travel(int metres) => (long)Math.Ceiling(metres * 60_000.0 / MineLayout.TruckMetresPerMinute);

    /// <summary>Keeps track of when trucks reported and began loading, and drops advice a driver has followed.</summary>
    private static FleetDispatchState Track(FleetDispatchState state, FleetState truck, TruckStatus? was)
    {
        var loading = truck.Status == TruckStatus.Loading
            ? (was == TruckStatus.Loading ? state.LoadingSince : state.LoadingSince.SetItem(truck.TruckId, state.Now))
            : state.LoadingSince.Remove(truck.TruckId);
        var advised = state.Advised.TryGetValue(truck.TruckId, out var zone) && zone == truck.LoadingPoint ? state.Advised.Remove(truck.TruckId) : state.Advised;
        return state with { SeenAt = state.SeenAt.SetItem(truck.TruckId, state.Now), LoadingSince = loading, Advised = advised };
    }

    /// <summary>Every manned truck that loads in <paramref name="zone"/>, which just closed, gets advice to load elsewhere.</summary>
    private AgentStep<FleetDispatchState> AdviseAway(FleetDispatchState state, string zone, string trigger, string triggerId)
    {
        var outputs = new List<AgentOutput>();
        foreach (var truck in state.Trucks.Values.Where(t => t.Type == TruckType.Manned && state.Advised.GetValueOrDefault(t.TruckId, t.LoadingPoint) == zone))
        {
            // A truck on its way left the node it last passed when it reported there; the driver keeps the road driven so far.
            var departs = truck.Status == TruckStatus.EnRoute ? state.SeenAt.GetValueOrDefault(truck.TruckId, state.Now) : state.Now;
            if (Options(state, truck, departs, withPeople: true).FirstOrDefault(o => o.Zone != zone) is { } best)
            {
                (state, var output) = Advise(state, truck, best, $"{trigger}; {truck.TruckId} loads there", triggerId);
                outputs.Add(output);
            }
        }

        return new AgentStep<FleetDispatchState>(state, outputs);
    }

    /// <summary>A manned truck began dumping: if another open zone finishes its next load earlier than its own, its driver gets advice.</summary>
    private AgentStep<FleetDispatchState> AdviseNext(FleetDispatchState state, FleetState truck, string triggerId)
    {
        var empty = truck with { Loaded = false };
        var options = Options(state, empty, state.Now + HaulCycle.DumpTime, withPeople: true);
        var own = options.FirstOrDefault(o => o.Zone == truck.LoadingPoint);
        var best = options.FirstOrDefault();
        if (best is null || best.Zone == truck.LoadingPoint || (own is not null && own.FinishSimTimeMs <= best.FinishSimTimeMs))
        {
            return AgentStep<FleetDispatchState>.Unchanged(state);
        }

        var why = own is null
            ? $"{truck.LoadingPoint} is closed"
            : $"{best.Zone} finishes its next load at {SimClock.Format(best.FinishSimTimeMs)}, {truck.LoadingPoint} not before {SimClock.Format(own.FinishSimTimeMs)}";
        var (next, output) = Advise(state, truck, best, why, triggerId);
        return new AgentStep<FleetDispatchState>(next, [output]);
    }

    /// <summary>Advice to a manned truck's driver: load at <paramref name="best"/> from now on (advisory; the driver decides).</summary>
    private (FleetDispatchState State, AgentOutput Output) Advise(FleetDispatchState state, FleetState truck, LoadOption best, string trigger, string triggerId)
    {
        var step = $"load at {best.Zone}, where the next load would be done at {SimClock.Format(best.FinishSimTimeMs)}";
        var draft = new FleetAdvice(
            Id: $"advice-{truck.TruckId}-{triggerId}",
            Agent: AgentName,
            AgentVersion: Version,
            TruckId: truck.TruckId,
            LoadingPoint: best.Zone,
            Reason: trigger,
            DecisionType: DecisionType.Advisory,
            Evidence: [triggerId],
            InputHash: "");
        draft = draft with { InputHash = Hashing.Sha256Of(draft) };
        var final = draft;
        var output = new AgentOutput(
            Subjects.FleetAdvice,
            final,
            new RationaleRequest(
                final.InputHash,
                AdvicePrompt.Render([new("truck", truck.TruckId), new("node", truck.Node), new("trigger", trigger), new("step", step)]),
                $"{Capitalise(truck.TruckId)} gets advice because {trigger}. Fleet Dispatch advises its driver to {step}; the driver decides."),
            rationale => final with { Rationale = rationale });
        return (state with { Advised = state.Advised.SetItem(truck.TruckId, best.Zone) }, output);
    }

    /// <summary>Two steps on one event: the first's state goes into the second, and both outputs are kept.</summary>
    private static AgentStep<FleetDispatchState> Both(AgentStep<FleetDispatchState> first, Func<FleetDispatchState, AgentStep<FleetDispatchState>> second)
    {
        var then = second(first.State);
        return new AgentStep<FleetDispatchState>(then.State, [.. first.Outputs, .. then.Outputs]);
    }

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
