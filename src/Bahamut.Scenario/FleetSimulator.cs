using System.Collections.Immutable;
using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;

namespace Bahamut.Scenario;

/// <summary>
/// The simulated fleet. Learns its trucks from the scenario's initial <c>fleet.state</c> events and
/// drives them along their routes at <see cref="MineLayout.TruckMetresPerMinute"/>. Positions are
/// brought up to date whenever an event arrives (no clock ticks), and every change is published as
/// <c>fleet.state</c>, stamped with the time of that event.
/// <para>It executes only <c>fleet.cmd.approved</c> (a new route, or a stop when the route is just the
/// truck's node; only if valid and the truck is not halted), <c>fleet.halt</c> (stop autonomous trucks in
/// the zone, or the one truck it names, rule X6 ahead and proximity) and <c>fleet.halt.lifted</c> (those trucks may be dispatched
/// again: idle, or back in manual dispatch). A truck stopped both by its zone's halt and by a halt that names it moves again
/// only when both are lifted (increment 25). Proposals and anything else are never executed.</para>
/// <para>Haul cycle (increment 26a, <see cref="HaulCycle"/>): a truck that reaches its loading point empty loads there
/// (<see cref="TruckStatus.Loading"/>), one truck at a time, then hauls the load to the crusher, dumps it
/// (<see cref="TruckStatus.Dumping"/>), one truck at a time, and drives back. A manned truck's driver drives each leg at once. An
/// autonomous truck's leg is a proposal (<c>fleet.cmd.proposed</c> by <see cref="HaulCycle.Proposer"/>, the shortest fixed
/// route) that the envelope judges; the truck waits idle until it is approved, and Fleet Dispatch takes over when it is
/// rejected. Without an envelope (<paramref name="judgedLegs"/> false, the radio baseline) autonomous trucks drive their legs at
/// once too. A truck in manual dispatch, or while autonomy is off or the fail-safe holds, does not cycle; a stop command ends a
/// truck's cycle where it is. A truck interrupted while loading or dumping starts that over when it is idle there again.</para>
/// <para>Drivers (increment 26b): a manned truck's driver follows Fleet Dispatch's advice (<c>fleet.advice</c> from
/// <see cref="Dispatcher"/>) after <see cref="HaulCycle.DriverDelay"/>: the advised zone becomes its loading point. Empty, the
/// truck turns there from the node it last passed (keeping the road it has driven) or stops loading and drives there; loaded,
/// it goes there after its next dump. Autonomous trucks take no advice; they move only on approved commands.</para>
/// <para>Fallback to manual: autonomous trucks take their jobs from <see cref="Dispatcher"/>. When its
/// kill switch is engaged, every autonomous truck that is not halted stops where it is with status
/// <see cref="TruckStatus.ManualDispatch"/>. A person's approval of a "Manual dispatch" recommendation
/// (<c>fleet.recommendation</c>) does the same for its truck. A truck in manual dispatch belongs to people:
/// it ignores commands proposed by the dispatcher or the haul cycle from then on, even after a resume or after a person
/// dispatched it (<see cref="FleetCommand.Controller"/>). Manned trucks carry on.</para>
/// <para>Fail-safe (increment 20): the safety layer publishes a heartbeat on every clock tick. When a tick arrives after
/// <see cref="Heartbeat.MissedLimit"/> ticks without one, every autonomous truck that is idle, en route, loading or dumping stops
/// where it is with status <see cref="TruckStatus.FailSafe"/> and ignores commands. The next heartbeat makes those trucks idle
/// again (or puts them back in manual dispatch); they move only when dispatch or a person sends them. This is the haulage system's
/// own behaviour, like the fallback to manual: the safety layer cannot stop trucks when it is gone.</para>
/// <para>People's switches (increment 21, <c>human.command</c> from a people's source): <c>autonomy-off</c> stops every autonomous
/// truck that is idle, en route, loading or dumping in manual dispatch, and the dispatcher's commands are ignored while it holds
/// (halted and fail-safe trucks stay stopped and wait for a person afterwards). <c>autonomy-on</c> lifts it: trucks waiting only
/// because of it become idle, and dispatch sends them on; trucks handed to people stay with people. <c>agents-off</c> is the
/// site-wide kill switch and hands every truck to people, as the dispatcher's own kill switch does. A halt is lifted only by the
/// exclusion zone controller (<see cref="HaltSource"/>), so nothing an agent publishes lifts a person's stop-work.</para>
/// <para>Hand-back (increment 37): when a person switches <see cref="Dispatcher"/> back on from off (its kill switch's <c>resume</c>,
/// or <c>agents-on</c>) and it is on again, every autonomous truck people hold goes back to it, unless a person has dispatched
/// that truck by hand since: a truck waiting in manual dispatch becomes idle (dispatch sends it on), a halted or fail-safe truck
/// waits for its stop to end. Approving one of dispatch's manual-dispatch recommendations hands only that truck to people;
/// switching it on hands them back.</para>
/// </summary>
/// <param name="watchSafetyLayer">False turns the fail-safe off, for <c>--fast</c> runs that publish ticks faster than any
/// heartbeat can answer.</param>
/// <param name="judgedLegs">False lets autonomous trucks drive their haul-cycle legs without the envelope (the radio baseline,
/// which has none).</param>
public sealed class FleetSimulator(bool watchSafetyLayer = true, bool judgedLegs = true) : IEventComponent
{
    public const string ComponentName = "fleet-sim";

    /// <summary>The agent the autonomous trucks take their jobs from (the fleet dispatch agent).</summary>
    public const string Dispatcher = "fleet-dispatch";

    /// <summary>The only source of <c>fleet.halt.lifted</c> the fleet obeys (the exclusion zone controller).</summary>
    public const string HaltSource = "exclusion-zone";

    private ImmutableSortedDictionary<string, Truck> trucks = ImmutableSortedDictionary.Create<string, Truck>(StringComparer.Ordinal);
    private ImmutableSortedDictionary<string, string> recommendations = ImmutableSortedDictionary.Create<string, string>(StringComparer.Ordinal);
    private ImmutableSortedDictionary<string, long> busyUntil = ImmutableSortedDictionary.Create<string, long>(StringComparer.Ordinal);
    private ImmutableSortedDictionary<string, (string Zone, long Due)> advice = ImmutableSortedDictionary.Create<string, (string, long)>(StringComparer.Ordinal);
    private static readonly string SafetyHeartbeat = Subjects.Heartbeat(Heartbeat.SafetyLayer);

    private long now = long.MinValue;
    private ImmutableHashSet<string> caughtUp = ImmutableHashSet<string>.Empty;
    private int sequence;
    private int legs;
    private int ticksWithoutHeartbeat;
    private bool failSafe;
    private bool autonomyOff;
    private bool dispatcherOff;
    private bool agentsOff;

    public string Name => ComponentName;

    /// <summary>Current state of every truck, by id.</summary>
    public IReadOnlyDictionary<string, FleetState> Trucks => trucks.ToImmutableSortedDictionary(t => t.Key, t => t.Value.State, StringComparer.Ordinal);

    /// <summary>
    /// False for the haul cycle's progress the last event only caught up on (trucks arriving, loading, legs proposed):
    /// it follows from time, so it does not inherit a person's action as its cause (increment 30a).
    /// </summary>
    public bool Follows(BusEvent trigger, BusEvent output)
    {
        ArgumentNullException.ThrowIfNull(output);
        return !caughtUp.Contains(output.Id);
    }

    public Task<IReadOnlyList<BusEvent>> HandleAsync(BusEvent evt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(evt);
        var changed = new List<FleetState>();
        var proposals = new List<FleetCommand>();
        now = Math.Max(now, evt.SimTimeMs);

        // The scenario's initial plan registers a truck; its own state needs no echo, unless it starts loading at once.
        if (evt.Subject == Subjects.FleetState && evt.Source == ScenarioCompiler.Source)
        {
            var state = evt.Read<FleetState>();
            trucks = trucks.SetItem(state.TruckId, new Truck(state, evt.SimTimeMs));
            Settle(state.TruckId, evt.SimTimeMs, changed);
        }

        Advance(changed, proposals);
        FollowAdvice(changed);
        var timeDriven = changed.Count; // the haul cycle's progress up to now: it follows from time, not from this event

        switch (evt.Subject)
        {
            case Subjects.FleetAdvice when evt.Source == Dispatcher && evt.Read<FleetAdvice>() is var advised &&
                                           trucks.TryGetValue(advised.TruckId, out var driven) && driven.State.Type == TruckType.Manned &&
                                           MineLayout.LoadingZones.Contains(advised.LoadingPoint):
                advice = advice.SetItem(advised.TruckId, (advised.LoadingPoint, now + HaulCycle.DriverDelay));
                break;

            case Subjects.FleetCommandApproved:
                Execute(evt.Read<FleetCommand>(), changed);
                break;

            case Subjects.EnvelopeVerdict when evt.Read<EnvelopeVerdict>() is { Approved: false } verdict && trucks.TryGetValue(verdict.TruckId, out var waiting) && waiting.Leg == verdict.CommandId:
                trucks = trucks.SetItem(verdict.TruckId, waiting with { Leg = null }); // Fleet Dispatch takes over
                break;

            case Subjects.FleetHalt:
                Halt(evt.Read<FleetHalt>(), changed);
                break;

            case Subjects.FleetHaltLifted when evt.Source == HaltSource:
                Lift(evt.Read<FleetHaltLifted>(), changed);
                break;

            case Subjects.FleetRecommendation:
                var recommendation = evt.Read<FleetRecommendation>();
                recommendations = recommendations.SetItem(recommendation.Id, recommendation.TruckId);
                break;

            case Subjects.HumanDecision:
                var decision = evt.Read<HumanDecision>();
                if (decision.Outcome == DecisionOutcome.Approved && recommendations.TryGetValue(decision.RecommendationId, out var truckId))
                {
                    recommendations = recommendations.Remove(decision.RecommendationId);
                    HandOver(truckId, changed);
                }

                break;

            case Subjects.HumanCommand when HumanCommand.FromPerson(evt) is { } command:
                switch (command.Kind)
                {
                    case HumanCommand.AutonomyOff:
                        SwitchAutonomyOff(changed);
                        break;
                    case HumanCommand.AutonomyOn:
                        SwitchAutonomyOn(changed);
                        break;
                    case HumanCommand.AgentsOff:
                        agentsOff = true;
                        FallBackToManual(changed);
                        break;
                    case HumanCommand.AgentsOn when agentsOff:
                        agentsOff = false;
                        HandBack(changed);
                        break;
                }

                break;

            case Subjects.SimTick when watchSafetyLayer && ++ticksWithoutHeartbeat > Heartbeat.MissedLimit && !failSafe:
                FailSafe(changed);
                break;

            case var subject when subject == SafetyHeartbeat:
                ticksWithoutHeartbeat = 0;
                if (failSafe)
                {
                    Recover(changed);
                }

                break;

            case var subject when Subjects.IsKillSwitch(subject, out var agent) && agent == Dispatcher:
                var wasOff = dispatcherOff;
                dispatcherOff = evt.Read<ControlCommand>().SwitchesOff;
                if (dispatcherOff)
                {
                    FallBackToManual(changed);
                }
                else if (wasOff)
                {
                    HandBack(changed);
                }

                break;
        }

        IReadOnlyList<BusEvent> published =
        [
            .. changed.Select(s => BusEvent.Create($"{ComponentName}-{++sequence:D4}", Subjects.FleetState, evt.SimTimeMs, ComponentName, s)),
            .. proposals.Select(c => BusEvent.Create($"{ComponentName}-{++sequence:D4}", Subjects.FleetCommandProposed, evt.SimTimeMs, ComponentName, c)),
        ];

        // Every autonomous leg is proposed by the haul cycle as time passes (Advance), never in answer to the event itself.
        caughtUp = [.. published.Take(timeDriven).Concat(published.Skip(changed.Count)).Select(e => e.Id)];
        return Task.FromResult(published);
    }

    /// <summary>
    /// Brings every truck up to <see cref="now"/>: moves trucks en route, starts loading or dumping on arrival, and ends a load
    /// or a dump that is due (the next leg starts at once, or is proposed for an autonomous truck). Each step is published.
    /// </summary>
    private void Advance(List<FleetState> changed, List<FleetCommand> proposals)
    {
        foreach (var id in trucks.Keys)
        {
            for (var steps = 0; steps < 8 && Step(id, changed, proposals); steps++)
            {
            }
        }
    }

    /// <summary>One step of a truck's progress up to <see cref="now"/>; false when nothing changed.</summary>
    private bool Step(string id, List<FleetState> changed, List<FleetCommand> proposals)
    {
        var truck = trucks[id];
        switch (truck.State.Status)
        {
            case TruckStatus.EnRoute:
                var route = truck.State.Route;
                var travelled = (now - truck.DepartedSimTimeMs) * MineLayout.TruckMetresPerMinute / 60_000.0;
                var node = route[0];
                var covered = 0.0;
                for (var i = 1; i < route.Count; i++)
                {
                    covered += MineLayout.RoadLength(route[i - 1], route[i])!.Value;
                    if (covered > travelled)
                    {
                        break;
                    }

                    node = route[i];
                }

                var arrived = node == route[^1];
                var next = truck.State with { Node = node, Status = arrived ? TruckStatus.Idle : TruckStatus.EnRoute };
                if (next == truck.State)
                {
                    return false;
                }

                trucks = trucks.SetItem(id, truck with { State = next });
                if (!arrived || !Settle(id, ArrivalOf(truck), changed))
                {
                    changed.Add(next);
                }

                return true;

            case TruckStatus.Loading or TruckStatus.Dumping when truck.PhaseEndsMs is { } ends && ends <= now:
                var loaded = truck.State.Status == TruckStatus.Loading;
                var done = truck.State with { Loaded = loaded };
                var to = HaulCycle.NextStop(done);
                var leg = HaulCycle.Leg(done.Node, to);
                if (truck.State.Type == TruckType.Manned || !judgedLegs)
                {
                    var driving = done with { Status = TruckStatus.EnRoute, Route = leg, CommandId = null };
                    trucks = trucks.SetItem(id, truck with { State = driving, DepartedSimTimeMs = ends, PhaseEndsMs = null });
                    changed.Add(driving);
                    return true;
                }

                var commandId = $"{HaulCycle.Proposer}-{++legs:D4}";
                var reason = loaded ? $"loaded at {done.Node}: haul the load to the crusher" : $"dumped at the crusher: back to {to}";
                var idle = done with { Status = TruckStatus.Idle, Route = [] };
                trucks = trucks.SetItem(id, truck with { State = idle, PhaseEndsMs = null, Leg = commandId });
                changed.Add(idle);
                proposals.Add(new FleetCommand(commandId, id, leg, HaulCycle.Proposer, reason));
                return false;

            default:
                return false;
        }
    }

    /// <summary>Drivers follow advice that is due: the advised zone becomes the truck's loading point, and an empty truck heads there.</summary>
    private void FollowAdvice(List<FleetState> changed)
    {
        foreach (var (id, (zone, due)) in advice)
        {
            if (due > now || !trucks.TryGetValue(id, out var truck))
            {
                continue;
            }

            advice = advice.Remove(id);
            var state = truck.State with { LoadingPoint = zone };
            if (state.Loaded || state.Node == zone && state.Status != TruckStatus.EnRoute || truck.Stopped || state.Status is not (TruckStatus.EnRoute or TruckStatus.Loading or TruckStatus.Idle))
            {
                trucks = trucks.SetItem(id, truck with { State = state });
                if (!Settle(id, now, changed))
                {
                    changed.Add(state);
                }

                continue;
            }

            if (state.Status == TruckStatus.EnRoute)
            {
                // Turn at the node it last passed: keep the road driven so far, so its position stays where it is.
                var passed = PassedIndex(truck);
                var route = state.Node == zone ? [.. state.Route.Take(passed + 1)] : state.Route.Take(passed).Concat(HaulCycle.Leg(state.Node, zone)).ToList();
                var turning = state with { Route = route, CommandId = null };
                trucks = trucks.SetItem(id, truck with { State = turning });
                changed.Add(turning);
                continue;
            }

            // Loading where it should not, or idle elsewhere: drive to the advised zone now.
            var driving = state with { Status = TruckStatus.EnRoute, Route = HaulCycle.Leg(state.Node, zone), CommandId = null };
            trucks = trucks.SetItem(id, truck with { State = driving, DepartedSimTimeMs = now, PhaseEndsMs = null });
            changed.Add(driving);
        }
    }

    /// <summary>The index in its route of the node a truck en route last passed (a route may pass a node twice after a turn).</summary>
    private int PassedIndex(Truck truck)
    {
        var route = truck.State.Route;
        var travelled = (now - truck.DepartedSimTimeMs) * MineLayout.TruckMetresPerMinute / 60_000.0;
        var covered = 0.0;
        var at = 0;
        for (var i = 1; i < route.Count; i++)
        {
            covered += MineLayout.RoadLength(route[i - 1], route[i])!.Value;
            if (covered > travelled)
            {
                break;
            }

            at = i;
        }

        return at;
    }

    /// <summary>When a truck en route reaches the end of its route.</summary>
    private static long ArrivalOf(Truck truck) =>
        truck.DepartedSimTimeMs + (long)Math.Ceiling(MineLayout.RouteLength(truck.State.Route)!.Value * 60_000.0 / MineLayout.TruckMetresPerMinute);

    /// <summary>
    /// An idle truck at a point of its cycle starts work there from <paramref name="at"/> (or when the truck ahead of it is
    /// done): loading at its loading point when empty, dumping at the crusher when loaded. True when it started.
    /// </summary>
    private bool Settle(string id, long at, List<FleetState> changed)
    {
        var truck = trucks[id];
        var state = truck.State;
        if (state.Status != TruckStatus.Idle || !Cycles(truck))
        {
            return false;
        }

        var (status, duration) = (state.Loaded, state.Node) switch
        {
            (false, var node) when node == state.LoadingPoint && MineLayout.LoadingZones.Contains(node) => (TruckStatus.Loading, HaulCycle.LoadTime),
            (true, MineLayout.Crusher) => (TruckStatus.Dumping, HaulCycle.DumpTime),
            _ => (TruckStatus.Idle, 0L),
        };
        if (status == TruckStatus.Idle)
        {
            return false;
        }

        var starts = Math.Max(at, busyUntil.GetValueOrDefault(state.Node, long.MinValue));
        busyUntil = busyUntil.SetItem(state.Node, starts + duration);
        var working = state with { Status = status, Route = [] };
        trucks = trucks.SetItem(id, truck with { State = working, PhaseEndsMs = starts + duration, Leg = null });
        changed.Add(working);
        return true;
    }

    /// <summary>A truck runs its haul cycle unless people own it, autonomy is off, the fail-safe holds, or a stop ended it.</summary>
    private bool Cycles(Truck truck) =>
        !truck.Stopped && (truck.State.Type == TruckType.Manned || (!truck.Manual && !autonomyOff && !failSafe));

    private void Execute(FleetCommand command, List<FleetState> changed)
    {
        if (!trucks.TryGetValue(command.TruckId, out var truck) ||
            truck.State.Status is TruckStatus.Halted or TruckStatus.FailSafe ||
            ((truck.Manual || autonomyOff) && command.ProposedBy is Dispatcher or HaulCycle.Proposer) ||
            command.Route.Count == 0 ||
            command.Route[0] != truck.State.Node ||
            MineLayout.RouteLength(command.Route) is null)
        {
            return;
        }

        // A single-node route is a stop command: the truck stays where it is and its cycle ends there. A route that ends in a
        // loading zone makes that zone the truck's loading point; other routes keep the old one.
        var next = command.Route.Count == 1
            ? truck.State with { Status = TruckStatus.Idle, Route = [], CommandId = command.Id }
            : truck.State with
            {
                Status = TruckStatus.EnRoute,
                Route = [.. command.Route],
                CommandId = command.Id,
                LoadingPoint = MineLayout.LoadingZones.Contains(command.Route[^1]) ? command.Route[^1] : truck.State.LoadingPoint,
            };
        var byPerson = truck.ByPerson || (truck.Manual && command.ProposedBy is not (Dispatcher or HaulCycle.Proposer));
        trucks = trucks.SetItem(command.TruckId, truck with { State = next, DepartedSimTimeMs = now, PhaseEndsMs = null, Leg = null, Stopped = command.Route.Count == 1, ByPerson = byPerson });
        changed.Add(next);
    }

    private void Halt(FleetHalt halt, List<FleetState> changed)
    {
        foreach (var (id, truck) in trucks)
        {
            // A truck's own halt (rule X6 ahead and proximity) stops that truck wherever it is; a zone's halt every autonomous
            // truck there. Each is remembered, also on a truck that is halted already, so lifting one leaves the other.
            if (truck.State.Type != TruckType.Autonomous || !(halt.TruckId is { } only ? id == only : truck.State.Node == halt.Zone))
            {
                continue;
            }

            var held = halt.TruckId is null ? truck with { ZoneHalt = true } : truck with { OwnHalt = true };
            if (truck.State.Status != TruckStatus.Halted)
            {
                held = held with { State = truck.State with { Status = TruckStatus.Halted, Route = [] }, PhaseEndsMs = null, Leg = null };
                changed.Add(held.State);
            }

            trucks = trucks.SetItem(id, held);
        }
    }

    /// <summary>The halt's causes have cleared: trucks it stopped may be dispatched again, unless another halt still holds them.</summary>
    private void Lift(FleetHaltLifted lift, List<FleetState> changed)
    {
        foreach (var (id, truck) in trucks)
        {
            if (truck.State.Status != TruckStatus.Halted || !(lift.TruckId is { } only ? id == only : truck.State.Node == lift.Zone))
            {
                continue;
            }

            var lifted = lift.TruckId is null ? truck with { ZoneHalt = false } : truck with { OwnHalt = false };
            trucks = trucks.SetItem(id, lifted);
            if (!lifted.ZoneHalt && !lifted.OwnHalt)
            {
                Release(id, changed);
            }
        }
    }

    /// <summary>A stopped truck may move again: it waits for a person or dispatch, or goes back to work if it stands where it works.</summary>
    private void Release(string id, List<FleetState> changed)
    {
        var truck = trucks[id];
        trucks = trucks.SetItem(id, truck with { State = truck.State with { Status = WaitingStatus(truck) } });
        if (!Settle(id, now, changed))
        {
            changed.Add(trucks[id].State);
        }
    }

    /// <summary>The safety layer is silent: autonomous trucks that are idle, en route, loading or dumping stop where they are.</summary>
    private void FailSafe(List<FleetState> changed)
    {
        failSafe = true;
        Stop(TruckStatus.FailSafe, changed);
    }

    /// <summary>The safety layer is back: trucks the fail-safe stopped wait to be sent again, or go back to work where they stand.</summary>
    private void Recover(List<FleetState> changed)
    {
        failSafe = false;
        foreach (var (id, truck) in trucks)
        {
            if (truck.State.Status == TruckStatus.FailSafe)
            {
                Release(id, changed);
            }
        }
    }

    /// <summary>A stopped truck that may move again waits for a person if people own it or autonomy is off; else it is idle.</summary>
    private TruckStatus WaitingStatus(Truck truck) => truck.Manual || autonomyOff ? TruckStatus.ManualDispatch : TruckStatus.Idle;

    /// <summary>A person switched autonomy off: autonomous trucks that are idle, en route, loading or dumping stop and wait in manual dispatch.</summary>
    private void SwitchAutonomyOff(List<FleetState> changed)
    {
        autonomyOff = true;
        Stop(TruckStatus.ManualDispatch, changed);
    }

    /// <summary>A person switched autonomy on again: trucks that wait only because it was off become idle (or go back to work); people keep theirs.</summary>
    private void SwitchAutonomyOn(List<FleetState> changed)
    {
        autonomyOff = false;
        foreach (var (id, truck) in trucks)
        {
            if (truck is { Manual: false, State.Status: TruckStatus.ManualDispatch })
            {
                Release(id, changed);
            }
        }
    }

    /// <summary>Every autonomous truck that is moving or working stops where it is with <paramref name="status"/>.</summary>
    private void Stop(TruckStatus status, List<FleetState> changed)
    {
        foreach (var (id, truck) in trucks)
        {
            if (truck.State is { Type: TruckType.Autonomous, Status: TruckStatus.Idle or TruckStatus.EnRoute or TruckStatus.Loading or TruckStatus.Dumping } state)
            {
                var next = state with { Status = status, Route = [] };
                trucks = trucks.SetItem(id, truck with { State = next, PhaseEndsMs = null, Leg = null });
                changed.Add(next);
            }
        }
    }

    /// <summary>The dispatcher is gone: autonomous trucks stop where they are and wait for a person.</summary>
    private void FallBackToManual(List<FleetState> changed)
    {
        foreach (var id in trucks.Keys)
        {
            HandOver(id, changed);
        }
    }

    /// <summary>
    /// Fleet Dispatch is on again (increment 37): the autonomous trucks people hold go back to it, except the ones a person has
    /// dispatched by hand. A truck waiting in manual dispatch becomes idle, or goes back to work where it stands.
    /// </summary>
    private void HandBack(List<FleetState> changed)
    {
        if (dispatcherOff || agentsOff)
        {
            return;
        }

        foreach (var (id, truck) in trucks)
        {
            if (truck is not { Manual: true, ByPerson: false } || truck.State.Type != TruckType.Autonomous)
            {
                continue;
            }

            trucks = trucks.SetItem(id, truck with { Manual = false });
            if (truck.State.Status == TruckStatus.ManualDispatch && !autonomyOff)
            {
                Release(id, changed);
            }
        }
    }

    /// <summary>A person takes the truck over: if autonomous and not halted, it stops where it is and waits in manual dispatch.</summary>
    private void HandOver(string truckId, List<FleetState> changed)
    {
        if (!trucks.TryGetValue(truckId, out var truck) || truck.State.Type != TruckType.Autonomous)
        {
            return;
        }

        if (truck.State.Status is TruckStatus.Idle or TruckStatus.EnRoute or TruckStatus.Loading or TruckStatus.Dumping)
        {
            var next = truck.State with { Status = TruckStatus.ManualDispatch, Route = [] };
            trucks = trucks.SetItem(truckId, truck with { State = next, Manual = true, PhaseEndsMs = null, Leg = null });
            changed.Add(next);
        }
        else if (truck.State.Status is TruckStatus.Halted or TruckStatus.FailSafe or TruckStatus.ManualDispatch)
        {
            trucks = trucks.SetItem(truckId, truck with { Manual = true });
        }
    }

    /// <param name="Manual">People dispatch this truck; the dispatcher's and the haul cycle's commands are ignored.</param>
    /// <param name="ZoneHalt">A halt of the zone the truck is in holds it.</param>
    /// <param name="OwnHalt">A halt that names this truck holds it (rule X6 ahead and proximity).</param>
    /// <param name="PhaseEndsMs">When its load or dump is done (increment 26a); null otherwise.</param>
    /// <param name="Leg">The haul-cycle leg the truck waits to have approved; null otherwise.</param>
    /// <param name="Stopped">A stop command ended its cycle where it stands; a new route starts it again.</param>
    /// <param name="ByPerson">A person dispatched it by hand while people held it; it stays with people (increment 37).</param>
    private sealed record Truck(
        FleetState State,
        long DepartedSimTimeMs,
        bool Manual = false,
        bool ZoneHalt = false,
        bool OwnHalt = false,
        long? PhaseEndsMs = null,
        string? Leg = null,
        bool Stopped = false,
        bool ByPerson = false);
}
