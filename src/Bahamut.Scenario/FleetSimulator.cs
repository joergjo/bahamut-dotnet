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
/// <para>Fallback to manual: autonomous trucks take their jobs from <see cref="Dispatcher"/>. When its
/// kill switch is engaged, every autonomous truck that is not halted stops where it is with status
/// <see cref="TruckStatus.ManualDispatch"/>. A person's approval of a "Manual dispatch" recommendation
/// (<c>fleet.recommendation</c>) does the same for its truck. A truck in manual dispatch belongs to people:
/// it ignores commands proposed by the dispatcher from then on, even after a resume or after a person
/// dispatched it (<see cref="FleetCommand.Controller"/>). Manned trucks carry on.</para>
/// <para>Fail-safe (increment 20): the safety layer publishes a heartbeat on every clock tick. When a tick arrives after
/// <see cref="Heartbeat.MissedLimit"/> ticks without one, every autonomous truck that is idle or en route stops where it is with
/// status <see cref="TruckStatus.FailSafe"/> and ignores commands. The next heartbeat makes those trucks idle again (or puts them
/// back in manual dispatch); they move only when dispatch or a person sends them. This is the haulage system's own
/// behaviour, like the fallback to manual: the safety layer cannot stop trucks when it is gone.</para>
/// <para>People's switches (increment 21, <c>human.command</c> from a people's source): <c>autonomy-off</c> stops every autonomous
/// truck that is idle or en route in manual dispatch, and the dispatcher's commands are ignored while it holds (halted and
/// fail-safe trucks stay stopped and wait for a person afterwards). <c>autonomy-on</c> lifts it: trucks waiting only because
/// of it become idle, and dispatch sends them on; trucks handed to people stay with people. <c>agents-off</c> is the site-wide
/// kill switch and hands every truck to people, as the dispatcher's own kill switch does. A halt is lifted only by the
/// exclusion zone controller (<see cref="HaltSource"/>), so nothing an agent publishes lifts a person's stop-work.</para>
/// </summary>
/// <param name="watchSafetyLayer">False turns the fail-safe off, for <c>--fast</c> runs that publish ticks faster than any
/// heartbeat can answer.</param>
public sealed class FleetSimulator(bool watchSafetyLayer = true) : IEventComponent
{
    public const string ComponentName = "fleet-sim";

    /// <summary>The agent the autonomous trucks take their jobs from (the fleet dispatch agent).</summary>
    public const string Dispatcher = "fleet-dispatch";

    /// <summary>The only source of <c>fleet.halt.lifted</c> the fleet obeys (the exclusion zone controller).</summary>
    public const string HaltSource = "exclusion-zone";

    private ImmutableSortedDictionary<string, Truck> trucks = ImmutableSortedDictionary.Create<string, Truck>(StringComparer.Ordinal);
    private ImmutableSortedDictionary<string, string> recommendations = ImmutableSortedDictionary.Create<string, string>(StringComparer.Ordinal);
    private static readonly string SafetyHeartbeat = Subjects.Heartbeat(Heartbeat.SafetyLayer);

    private long now = long.MinValue;
    private int sequence;
    private int ticksWithoutHeartbeat;
    private bool failSafe;
    private bool autonomyOff;

    public string Name => ComponentName;

    /// <summary>Current state of every truck, by id.</summary>
    public IReadOnlyDictionary<string, FleetState> Trucks => trucks.ToImmutableSortedDictionary(t => t.Key, t => t.Value.State, StringComparer.Ordinal);

    public Task<IReadOnlyList<BusEvent>> HandleAsync(BusEvent evt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(evt);
        var changed = new List<FleetState>();

        // The scenario's initial plan registers a truck; its own state needs no echo.
        if (evt.Subject == Subjects.FleetState && evt.Source == ScenarioCompiler.Source)
        {
            var state = evt.Read<FleetState>();
            trucks = trucks.SetItem(state.TruckId, new Truck(state, evt.SimTimeMs));
        }

        now = Math.Max(now, evt.SimTimeMs);
        Advance(changed);

        switch (evt.Subject)
        {
            case Subjects.FleetCommandApproved:
                Execute(evt.Read<FleetCommand>(), changed);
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
                        FallBackToManual(changed);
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

            case var subject when Subjects.IsKillSwitch(subject, out var agent) && agent == Dispatcher && evt.Read<ControlCommand>().SwitchesOff:
                FallBackToManual(changed);
                break;
        }

        IReadOnlyList<BusEvent> published =
        [
            .. changed.Select(s => BusEvent.Create($"{ComponentName}-{++sequence:D4}", Subjects.FleetState, evt.SimTimeMs, ComponentName, s)),
        ];
        return Task.FromResult(published);
    }

    /// <summary>Moves every truck that is en route to where it is at <see cref="now"/>.</summary>
    private void Advance(List<FleetState> changed)
    {
        foreach (var (id, truck) in trucks)
        {
            if (truck.State.Status != TruckStatus.EnRoute)
            {
                continue;
            }

            var travelled = (now - truck.DepartedSimTimeMs) * MineLayout.TruckMetresPerMinute / 60_000.0;
            var route = truck.State.Route;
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
            var next = truck.State with
            {
                Node = node,
                Status = arrived ? TruckStatus.Idle : TruckStatus.EnRoute,
            };

            if (next != truck.State)
            {
                trucks = trucks.SetItem(id, truck with { State = next });
                changed.Add(next);
            }
        }
    }

    private void Execute(FleetCommand command, List<FleetState> changed)
    {
        if (!trucks.TryGetValue(command.TruckId, out var truck) ||
            truck.State.Status is TruckStatus.Halted or TruckStatus.FailSafe ||
            ((truck.Manual || autonomyOff) && command.ProposedBy == Dispatcher) ||
            command.Route.Count == 0 ||
            command.Route[0] != truck.State.Node ||
            MineLayout.RouteLength(command.Route) is null)
        {
            return;
        }

        // A single-node route is a stop command: the truck stays where it is. A route that ends in a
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
        trucks = trucks.SetItem(command.TruckId, truck with { State = next, DepartedSimTimeMs = now });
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
                held = held with { State = truck.State with { Status = TruckStatus.Halted, Route = [] } };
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
            if (!lifted.ZoneHalt && !lifted.OwnHalt)
            {
                lifted = lifted with { State = truck.State with { Status = WaitingStatus(truck) } };
                changed.Add(lifted.State);
            }

            trucks = trucks.SetItem(id, lifted);
        }
    }

    /// <summary>The safety layer is silent: autonomous trucks that are idle or en route stop where they are.</summary>
    private void FailSafe(List<FleetState> changed)
    {
        failSafe = true;
        foreach (var (id, truck) in trucks)
        {
            if (truck.State is { Type: TruckType.Autonomous, Status: TruckStatus.Idle or TruckStatus.EnRoute } state)
            {
                var next = state with { Status = TruckStatus.FailSafe, Route = [] };
                trucks = trucks.SetItem(id, truck with { State = next });
                changed.Add(next);
            }
        }
    }

    /// <summary>The safety layer is back: trucks the fail-safe stopped wait to be sent again.</summary>
    private void Recover(List<FleetState> changed)
    {
        failSafe = false;
        foreach (var (id, truck) in trucks)
        {
            if (truck.State is { Status: TruckStatus.FailSafe } state)
            {
                var next = state with { Status = WaitingStatus(truck) };
                trucks = trucks.SetItem(id, truck with { State = next });
                changed.Add(next);
            }
        }
    }

    /// <summary>A stopped truck that may move again waits for a person if people own it or autonomy is off; else it is idle.</summary>
    private TruckStatus WaitingStatus(Truck truck) => truck.Manual || autonomyOff ? TruckStatus.ManualDispatch : TruckStatus.Idle;

    /// <summary>A person switched autonomy off: autonomous trucks that are idle or en route stop and wait in manual dispatch.</summary>
    private void SwitchAutonomyOff(List<FleetState> changed)
    {
        autonomyOff = true;
        foreach (var (id, truck) in trucks)
        {
            if (truck.State is { Type: TruckType.Autonomous, Status: TruckStatus.Idle or TruckStatus.EnRoute } state)
            {
                var next = state with { Status = TruckStatus.ManualDispatch, Route = [] };
                trucks = trucks.SetItem(id, truck with { State = next });
                changed.Add(next);
            }
        }
    }

    /// <summary>A person switched autonomy on again: trucks that wait only because it was off become idle; people keep theirs.</summary>
    private void SwitchAutonomyOn(List<FleetState> changed)
    {
        autonomyOff = false;
        foreach (var (id, truck) in trucks)
        {
            if (truck is { Manual: false, State: { Status: TruckStatus.ManualDispatch } state })
            {
                var next = state with { Status = TruckStatus.Idle };
                trucks = trucks.SetItem(id, truck with { State = next });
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

    /// <summary>A person takes the truck over: if autonomous and not halted, it stops where it is and waits in manual dispatch.</summary>
    private void HandOver(string truckId, List<FleetState> changed)
    {
        if (!trucks.TryGetValue(truckId, out var truck) || truck.State.Type != TruckType.Autonomous)
        {
            return;
        }

        if (truck.State.Status is TruckStatus.Idle or TruckStatus.EnRoute)
        {
            var next = truck.State with { Status = TruckStatus.ManualDispatch, Route = [] };
            trucks = trucks.SetItem(truckId, truck with { State = next, Manual = true });
            changed.Add(next);
        }
        else if (truck.State.Status is TruckStatus.Halted or TruckStatus.FailSafe or TruckStatus.ManualDispatch)
        {
            trucks = trucks.SetItem(truckId, truck with { Manual = true });
        }
    }

    /// <param name="Manual">People dispatch this truck; the dispatcher's commands are ignored.</param>
    /// <param name="ZoneHalt">A halt of the zone the truck is in holds it.</param>
    /// <param name="OwnHalt">A halt that names this truck holds it (rule X6 ahead and proximity).</param>
    private sealed record Truck(FleetState State, long DepartedSimTimeMs, bool Manual = false, bool ZoneHalt = false, bool OwnHalt = false);
}
