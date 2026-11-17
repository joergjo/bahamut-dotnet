using System.Collections.Immutable;
using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;

namespace Bahamut.Scenario;

/// <summary>
/// The simulated fleet. Learns its trucks from the scenario's initial <c>fleet.state</c> events and
/// drives them along their routes at <see cref="MineLayout.TruckMetresPerMinute"/>. Positions are
/// brought up to date whenever an event arrives (no clock ticks), and every change is published as
/// <c>fleet.state</c>, stamped with the time of that event.
/// <para>It executes only two things: <c>fleet.cmd.approved</c> (a new route, or a stop when the route
/// is just the truck's node; only if valid and the truck is not halted) and <c>fleet.halt</c> (stop
/// autonomous trucks in the zone). Proposals and anything else are never executed.</para>
/// <para>Fallback to manual: autonomous trucks take their jobs from <see cref="Dispatcher"/>. When its
/// kill switch is engaged, every autonomous truck that is not halted stops where it is with status
/// <see cref="TruckStatus.ManualDispatch"/> and from then on ignores commands proposed by that agent,
/// even after a resume; only a person can dispatch it again. Manned trucks carry on.</para>
/// </summary>
public sealed class FleetSimulator : IEventComponent
{
    public const string ComponentName = "fleet-sim";

    /// <summary>The agent the autonomous trucks take their jobs from (the fleet dispatch agent).</summary>
    public const string Dispatcher = "fleet-dispatch";

    private ImmutableSortedDictionary<string, Truck> trucks = ImmutableSortedDictionary.Create<string, Truck>(StringComparer.Ordinal);
    private long now = long.MinValue;
    private int sequence;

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
            truck.State.Status == TruckStatus.Halted ||
            (truck.State.Status == TruckStatus.ManualDispatch && command.ProposedBy == Dispatcher) ||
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
        trucks = trucks.SetItem(command.TruckId, new Truck(next, now));
        changed.Add(next);
    }

    private void Halt(FleetHalt halt, List<FleetState> changed)
    {
        foreach (var (id, truck) in trucks)
        {
            if (truck.State is { Type: TruckType.Autonomous, Status: not TruckStatus.Halted } state && state.Node == halt.Zone)
            {
                var next = state with { Status = TruckStatus.Halted, Route = [] };
                trucks = trucks.SetItem(id, truck with { State = next });
                changed.Add(next);
            }
        }
    }

    /// <summary>The dispatcher is gone: autonomous trucks stop where they are and wait for a person.</summary>
    private void FallBackToManual(List<FleetState> changed)
    {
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

    private sealed record Truck(FleetState State, long DepartedSimTimeMs);
}
