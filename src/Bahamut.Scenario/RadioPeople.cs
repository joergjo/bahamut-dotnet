using System.Collections.Immutable;
using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;

namespace Bahamut.Scenario;

/// <summary>
/// The people of the radio baseline (increment 22): how the mine works without agents. Only the deterministic safety layer
/// warns them (a <c>zone.lock</c> or <c>fleet.halt</c> from the exclusion zone controller); they react over the radio after
/// fixed delays (demo values):
/// <list type="bullet">
/// <item><see cref="DispatchDelay"/> after a zone closes, the controller stops every truck whose route still leads into it, where
/// it is (a single-node route). Without agents there is no envelope to judge it, so the command goes straight to the fleet
/// (<c>fleet.cmd.approved</c>, proposed by <see cref="FleetCommand.Controller"/>).</item>
/// <item><see cref="RedispatchDelay"/> after a zone closes, the controller sends every empty manned truck whose loading point it is
/// to the nearest loading point that is open (increment 36): the shortest fixed route from where it is, which makes that zone its
/// loading point. Only on a closure: after a dump the driver goes back to the same loading point, as the standing order says, and
/// a loaded truck is left to its haul. Autonomous trucks stay stopped; by radio nobody re-plans them.</item>
/// <item><see cref="WithdrawalDelay"/> after a zone closes, the shift boss evacuates it (<c>human.command</c>), if people are still
/// there.</item>
/// </list>
/// A call is made only if the zone is still closed when it is due. People act when the clock ticks: on the safety layer's
/// heartbeat at or after the due time, which comes after the fleet's moves at that tick, so a stop names the node the truck is at.
/// It is used only in the kernel's baseline run, never live; its events come from the script's source (<see cref="ScenarioRun.Source"/>),
/// as every person's event in a kernel run does.
/// </summary>
public sealed class RadioPeople(long? dispatchDelay = null, long? withdrawalDelay = null, long? redispatchDelay = null) : IEventComponent
{
    public const string ComponentName = "radio";

    /// <summary>The role that stands for the shift boss on the radio.</summary>
    public const string ShiftBoss = "shift-boss";

    /// <summary>Default time from a zone closing until the controller has stopped the trucks heading there (demo value).</summary>
    public static readonly long DefaultDispatchDelay = SimClock.Minutes(5);

    /// <summary>Default time from a zone closing until the shift boss has called the crews out (demo value).</summary>
    public static readonly long DefaultWithdrawalDelay = SimClock.Minutes(10);

    /// <summary>Default time from a zone closing until the controller has sent its manned trucks to another loading point (demo value).</summary>
    public static readonly long DefaultRedispatchDelay = SimClock.Minutes(10);

    private const string SafetySource = "exclusion-zone";
    private static readonly string SafetyHeartbeat = Subjects.Heartbeat(Heartbeat.SafetyLayer);

    private ImmutableSortedDictionary<string, FleetState> trucks = ImmutableSortedDictionary.Create<string, FleetState>(StringComparer.Ordinal);
    private ImmutableSortedDictionary<string, CrewPosition> crews = ImmutableSortedDictionary.Create<string, CrewPosition>(StringComparer.Ordinal);
    private ImmutableSortedSet<string> locked = ImmutableSortedSet.Create<string>(StringComparer.Ordinal);
    private ImmutableSortedSet<string> halted = ImmutableSortedSet.Create<string>(StringComparer.Ordinal);
    private ImmutableList<Call> calls = [];
    private int sequence;
    private int commands;

    public string Name => ComponentName;

    public long DispatchDelay { get; } = dispatchDelay ?? DefaultDispatchDelay;

    public long WithdrawalDelay { get; } = withdrawalDelay ?? DefaultWithdrawalDelay;

    public long RedispatchDelay { get; } = redispatchDelay ?? DefaultRedispatchDelay;

    public Task<IReadOnlyList<BusEvent>> HandleAsync(BusEvent evt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(evt);
        var outputs = new List<(string Subject, object Payload)>();

        switch (evt.Subject)
        {
            case Subjects.FleetState:
                var truck = evt.Read<FleetState>();
                trucks = trucks.SetItem(truck.TruckId, truck);
                break;

            case Subjects.CrewPosition:
                var crew = evt.Read<CrewPosition>();
                crews = crews.SetItem(crew.CrewId, crew);
                break;

            case Subjects.ZoneLock when evt.Source == SafetySource:
                var zoneLock = evt.Read<ZoneLock>();
                Close(zoneLock.Zone, evt.SimTimeMs, () => locked = zoneLock.Locked ? locked.Add(zoneLock.Zone) : locked.Remove(zoneLock.Zone));
                break;

            // A truck's own halt (rule X6 ahead) closes no zone, so nobody calls on the radio for it.
            case Subjects.FleetHalt when evt.Source == SafetySource && evt.Read<FleetHalt>() is { TruckId: null }:
                var halt = evt.Read<FleetHalt>();
                Close(halt.Zone, evt.SimTimeMs, () => halted = halted.Add(halt.Zone));
                break;

            case Subjects.FleetHaltLifted when evt.Source == SafetySource && evt.Read<FleetHaltLifted>() is { TruckId: null }:
                halted = halted.Remove(evt.Read<FleetHaltLifted>().Zone);
                break;

            case var subject when subject == SafetyHeartbeat:
                foreach (var call in calls.Where(c => c.DueSimTimeMs <= evt.SimTimeMs).ToList())
                {
                    calls = calls.Remove(call);
                    if (IsClosed(call.Zone))
                    {
                        outputs.AddRange(call.Kind switch
                        {
                            CallKind.Stop => Stop(call.Zone),
                            CallKind.Redispatch => Redispatch(call.Zone),
                            _ => Withdraw(call.Zone),
                        });
                    }
                }

                break;
        }

        IReadOnlyList<BusEvent> published =
        [
            .. outputs.Select(o => BusEvent.Create($"{ComponentName}-{++sequence:D4}", o.Subject, evt.SimTimeMs, ScenarioRun.Source, o.Payload)),
        ];
        return Task.FromResult(published);
    }

    /// <summary>Applies a change to the closed zones; if <paramref name="zone"/> was open and is closed now, the radio calls are due later.</summary>
    private void Close(string zone, long at, Action change)
    {
        var wasClosed = IsClosed(zone);
        change();
        if (!wasClosed && IsClosed(zone))
        {
            calls = calls
                .Add(new(zone, at + DispatchDelay, CallKind.Stop))
                .Add(new(zone, at + RedispatchDelay, CallKind.Redispatch))
                .Add(new(zone, at + WithdrawalDelay, CallKind.Withdraw));
        }
    }

    private bool IsClosed(string zone) => locked.Contains(zone) || halted.Contains(zone);

    /// <summary>The controller stops every truck whose route still leads into <paramref name="zone"/>, where it is.</summary>
    private IEnumerable<(string, object)> Stop(string zone)
    {
        foreach (var truck in trucks.Values.Where(t => t.Status == TruckStatus.EnRoute && Ahead(t).Contains(zone)))
        {
            var command = new FleetCommand($"{ComponentName}-cmd-{++commands:D4}", truck.TruckId, [truck.Node], FleetCommand.Controller, $"radio: stop, {zone} is closed");
            yield return (Subjects.FleetCommandApproved, command);
        }
    }

    /// <summary>
    /// The controller sends every empty manned truck whose loading point is <paramref name="zone"/> to the nearest open loading
    /// point: the shortest fixed route from its node (ties by zone name). Open means not closed as far as the radio knows; a zone
    /// the truck stands in has no route and is left out.
    /// </summary>
    private IEnumerable<(string, object)> Redispatch(string zone)
    {
        foreach (var truck in trucks.Values.Where(t => t is { Type: TruckType.Manned, Loaded: false } && t.LoadingPoint == zone &&
                                                       t.Status is TruckStatus.Idle or TruckStatus.EnRoute or TruckStatus.Loading))
        {
            var nearest = MineLayout.LoadingZones
                .Where(z => !IsClosed(z) && z != truck.Node)
                .Select(z => (Zone: z, Route: HaulCycle.Leg(truck.Node, z)))
                .OrderBy(c => MineLayout.RouteLength(c.Route))
                .ThenBy(c => c.Zone, StringComparer.Ordinal)
                .FirstOrDefault();
            if (nearest.Route is null)
            {
                continue;
            }

            var command = new FleetCommand($"{ComponentName}-cmd-{++commands:D4}", truck.TruckId, nearest.Route, FleetCommand.Controller, $"radio: {zone} is closed, load at {nearest.Zone}");
            yield return (Subjects.FleetCommandApproved, command);
        }
    }

    /// <summary>The shift boss calls every crew in <paramref name="zone"/> out, if anyone is still there.</summary>
    private IEnumerable<(string, object)> Withdraw(string zone)
    {
        if (crews.Values.Any(c => c.Zone == zone && c.Headcount > 0))
        {
            yield return (Subjects.HumanCommand, new HumanCommand(HumanCommand.Evacuate, ShiftBoss, zone, $"radio: {zone} is closed, everybody out", Person: Staff.RadioShiftBoss.Name));
        }
    }

    /// <summary>The nodes a truck en route has still to enter.</summary>
    private static IEnumerable<string> Ahead(FleetState truck)
    {
        var at = -1;
        for (var i = 0; i < truck.Route.Count; i++)
        {
            if (truck.Route[i] == truck.Node)
            {
                at = i;
            }
        }

        return truck.Route.Skip(at + 1);
    }

    private enum CallKind
    {
        Stop,
        Redispatch,
        Withdraw,
    }

    private sealed record Call(string Zone, long DueSimTimeMs, CallKind Kind);
}
