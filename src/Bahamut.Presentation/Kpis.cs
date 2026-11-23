using System.Collections.Immutable;
using System.Globalization;
using Bahamut.Contracts;
using Bahamut.Safety.Envelope;
using Bahamut.Safety.ExclusionZone;

namespace Bahamut.Presentation;

/// <summary>
/// The capstone's success measures for one run, from the start of the run to <see cref="UntilSimTimeMs"/> (increment 22). All are
/// demo values from a simulated mine, never real figures.
/// </summary>
/// <param name="Trips">Loads dumped at the crusher (increment 26a; <see cref="KpiMeter.TonnesPerTrip"/> each).</param>
/// <param name="TruckHours">Hours every truck of the run was on the board, together.</param>
/// <param name="TonnesPerTruckHour">Tonnes delivered per truck-hour: loads times the fixed load, over truck-hours.</param>
/// <param name="AutonomousUtilization">Share of the autonomous trucks' time under autonomy: driving a route with a task that
/// leads into no zone the safety layer has closed (increment 32; 0 to 1; 1 when there are no autonomous trucks).</param>
/// <param name="StoppedMinutes">Autonomous truck-minutes not under autonomy: idle with no task, halted, in manual dispatch,
/// stopped fail-safe, or driving towards a closed zone (increment 32).</param>
/// <param name="ExposureMinutes">Person-minutes in a zone the safety layer has closed (locked, or halted by the exclusion zone
/// controller): the hazard reference both runs share, with or without agents.</param>
/// <param name="FanDowntimeMinutes">
/// Minutes a fan is out of service, booked or expected (increment 23): planned windows (booked by an agent or approved by a
/// person) in full, or, for a fan nobody planned in time, the expected unplanned failure (<see cref="KpiMeter.FanRepair"/>).
/// Over the fan's own horizon, not up to <paramref name="UntilSimTimeMs"/>: a window at the next shift change lies hours after
/// the show.
/// </param>
public sealed record KpiValues(
    long UntilSimTimeMs,
    int Trips,
    double TruckHours,
    double TonnesPerTruckHour,
    double AutonomousUtilization,
    double StoppedMinutes,
    double ExposureMinutes,
    double FanDowntimeMinutes)
{
    /// <summary>One line for the kernel's console and the tests, e.g. "13.6 t/truck-h · autonomy 29% · ...".</summary>
    public string Line() => string.Create(
        CultureInfo.InvariantCulture,
        $"{TonnesPerTruckHour:0.0} t/truck-h ({Trips} loads, {TruckHours:0.00} truck-h) · autonomy {AutonomousUtilization:0%} · not driving to work {StoppedMinutes:0} truck-min · exposure {ExposureMinutes:0} person-min · fan out of service, booked or expected {FanDowntimeMinutes:0} min");
}

/// <summary>
/// Measures a run's <see cref="KpiValues"/> from its event stream, one event at a time, in time order (increment 22). Deterministic:
/// it reads only the events and their simulated time. The run starts with the first event it sees; state carries forward between
/// events, so time with nothing happening counts too (<see cref="At"/> adds the time up to any later moment).
/// <list type="bullet">
/// <item>A load is a truck arriving at its loading point (<c>fleet.state</c> idle at it, after being en route).</item>
/// <item>A zone is closed while locked (<c>zone.lock</c>) or halted (<c>fleet.halt</c> until <c>fleet.halt.lifted</c>), both only
/// from the exclusion zone controller, as in the envelope and the fleet.</item>
/// <item>An autonomous truck is under autonomy only while it drives towards work (increment 32): en route, with no closed zone
/// ahead. A truck with no task, or one heading for a closed zone, does not count, in either run; so a kill switch that hands
/// idle trucks to people costs nothing, and a truck stopped by radio counts as stopped like one stopped by an agent.</item>
/// <item>Fan downtime, planned against unplanned (increment 23; one rule for both runs, demo values): a fan with rising
/// vibration fails <see cref="FanFailsAfter"/> after its first rising reading and is then out for <see cref="FanRepair"/>, unless a
/// planned window for it starts before that. A planned window is one the envelope booked for an agent (<c>maint.window.booked</c>)
/// or a person approved (<c>human.decision</c>); it counts its whole length. An approved window that supersedes a booking
/// replaces it; a person's cancel-booking removes it. The radio baseline has no Maintenance, so its fan is expected to fail.</item>
/// </list>
/// </summary>
public sealed class KpiMeter
{
    /// <summary>Tonnes per load (demo value; a fixed load per trip).</summary>
    public const double TonnesPerTrip = 60;

    /// <summary>How long after its first rising vibration reading a fan nobody serviced fails (demo value, increment 23).</summary>
    public static readonly long FanFailsAfter = SimClock.Minutes(10 * 60);

    /// <summary>How long a failed fan is out of service (demo value, increment 23): twice a planned window.</summary>
    public static readonly long FanRepair = SimClock.Minutes(4 * 60);

    private const double MsPerMinute = 60_000;

    private ImmutableSortedDictionary<string, FleetState> trucks = ImmutableSortedDictionary.Create<string, FleetState>(StringComparer.Ordinal);
    private ImmutableSortedDictionary<string, CrewPosition> crews = ImmutableSortedDictionary.Create<string, CrewPosition>(StringComparer.Ordinal);
    private ImmutableSortedDictionary<string, MaintenanceWindow> proposed = ImmutableSortedDictionary.Create<string, MaintenanceWindow>(StringComparer.Ordinal);
    private ImmutableSortedDictionary<string, MaintenanceWindow> planned = ImmutableSortedDictionary.Create<string, MaintenanceWindow>(StringComparer.Ordinal);
    private ImmutableSortedDictionary<string, long> rising = ImmutableSortedDictionary.Create<string, long>(StringComparer.Ordinal);
    private ImmutableSortedSet<string> locked = ImmutableSortedSet.Create<string>(StringComparer.Ordinal);
    private ImmutableSortedSet<string> halted = ImmutableSortedSet.Create<string>(StringComparer.Ordinal);
    private long? start;
    private long last;
    private int trips;
    private double truckMs;
    private double autonomousMs;
    private double stoppedMs;
    private double exposureMs;

    /// <summary>When the run started (the first event's time), or null before any event.</summary>
    public long? StartSimTimeMs => start;

    /// <summary>The latest simulated time seen.</summary>
    public long LatestSimTimeMs => last;

    /// <summary>The values of a whole event log, up to <paramref name="untilSimTimeMs"/> (the end of the run).</summary>
    public static KpiValues Measure(IEnumerable<BusEvent> events, long untilSimTimeMs)
    {
        ArgumentNullException.ThrowIfNull(events);
        var meter = new KpiMeter();
        foreach (var evt in events)
        {
            meter.Add(evt);
        }

        return meter.At(untilSimTimeMs);
    }

    public void Add(BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        if (start is null)
        {
            start = last = evt.SimTimeMs;
        }
        else if (evt.SimTimeMs > last)
        {
            var (truck, autonomous, stopped, exposure) = Rates();
            var span = evt.SimTimeMs - last;
            truckMs += truck * span;
            autonomousMs += autonomous * span;
            stoppedMs += stopped * span;
            exposureMs += exposure * span;
            last = evt.SimTimeMs;
        }

        switch (evt.Subject)
        {
            case Subjects.FleetState:
                var state = evt.Read<FleetState>();
                if (trucks.TryGetValue(state.TruckId, out var before) && before.Loaded && !state.Loaded)
                {
                    trips++; // a load dumped at the crusher (increment 26a)
                }

                trucks = trucks.SetItem(state.TruckId, state);
                break;

            case Subjects.CrewPosition:
                var crew = evt.Read<CrewPosition>();
                crews = crews.SetItem(crew.CrewId, crew);
                break;

            case Subjects.ZoneLock when evt.Source == ExclusionZoneController.ComponentName:
                var zoneLock = evt.Read<ZoneLock>();
                locked = zoneLock.Locked ? locked.Add(zoneLock.Zone) : locked.Remove(zoneLock.Zone);
                break;

            // A truck's own halt (rule X6 ahead) closes no zone; the truck counts as stopped by its status.
            case Subjects.FleetHalt when evt.Source == ExclusionZoneController.ComponentName && evt.Read<FleetHalt>() is { TruckId: null } zoneHalt:
                halted = halted.Add(zoneHalt.Zone);
                break;

            case Subjects.FleetHaltLifted when evt.Source == ExclusionZoneController.ComponentName && evt.Read<FleetHaltLifted>() is { TruckId: null } zoneLift:
                halted = halted.Remove(zoneLift.Zone);
                break;

            case Subjects.SensorVentVibration when evt.Read<VentVibration>() is { Trend: "rising" } vent && !rising.ContainsKey(vent.Fan):
                rising = rising.Add(vent.Fan, evt.SimTimeMs);
                break;

            case Subjects.MaintenanceWindowProposed:
                var window = evt.Read<MaintenanceWindow>();
                proposed = proposed.SetItem(window.Id, window);
                break;

            case Subjects.MaintenanceWindowBooked when evt.Source == SafetyEnvelope.ComponentName:
                var booking = evt.Read<MaintenanceWindow>();
                planned = planned.SetItem(booking.Id, booking);
                break;

            case Subjects.HumanDecision:
                var decision = evt.Read<HumanDecision>();
                if (decision.Outcome == DecisionOutcome.Approved && proposed.TryGetValue(decision.RecommendationId, out var approvedWindow))
                {
                    planned = planned.SetItem(approvedWindow.Id, approvedWindow);
                    if (approvedWindow.Supersedes is { } replaced)
                    {
                        planned = planned.Remove(replaced);
                    }

                    proposed = proposed.Remove(decision.RecommendationId);
                }

                break;

            case Subjects.HumanCommand when HumanCommand.FromPerson(evt) is { Kind: HumanCommand.CancelBooking, Item: { } cancelled }:
                planned = planned.Remove(cancelled);
                break;

            // The envelope took a booking back (increment 34): no longer planned, unless a person approves its window again.
            case Subjects.MaintenanceWindowWithdrawn when evt.Source == SafetyEnvelope.ComponentName:
                planned = planned.Remove(evt.Read<MaintenanceWithdrawal>().WindowId);
                break;
        }
    }

    /// <summary>The values from the run's start to <paramref name="untilSimTimeMs"/> (not before the latest event).</summary>
    public KpiValues At(long untilSimTimeMs)
    {
        var until = Math.Max(untilSimTimeMs, last);
        var span = until - last;
        var (truck, autonomous, stopped, exposure) = Rates();
        var truckHours = (truckMs + (truck * span)) / (60 * MsPerMinute);
        var autonomousTotal = autonomousMs + (autonomous * span);
        var stoppedTotal = stoppedMs + (stopped * span);

        return new KpiValues(
            until,
            trips,
            truckHours,
            truckHours > 0 ? trips * TonnesPerTrip / truckHours : 0,
            autonomousTotal > 0 ? 1 - (stoppedTotal / autonomousTotal) : 1,
            stoppedTotal / MsPerMinute,
            (exposureMs + (exposure * span)) / MsPerMinute,
            FanDowntimeMs() / MsPerMinute);
    }

    // Planned windows in full; for a failing fan with no planned window before its failure, the expected repair instead.
    private double FanDowntimeMs()
    {
        var total = 0.0;
        foreach (var fan in rising.Keys.Union(planned.Values.Select(w => w.Equipment), StringComparer.Ordinal))
        {
            var windows = planned.Values.Where(w => w.Equipment == fan).ToList();
            if (rising.TryGetValue(fan, out var first))
            {
                var inTime = windows.Where(w => w.StartSimTimeMs < first + FanFailsAfter).ToList();
                total += inTime.Count > 0 ? inTime.Sum(w => (double)(w.EndSimTimeMs - w.StartSimTimeMs)) : FanRepair;
            }
            else
            {
                total += windows.Sum(w => (double)(w.EndSimTimeMs - w.StartSimTimeMs));
            }
        }

        return total;
    }

    /// <summary>How many trucks, autonomous trucks, stopped autonomous trucks and people in closed zones there are right now.</summary>
    private (int Trucks, int Autonomous, int Stopped, int Exposed) Rates()
    {
        var autonomous = trucks.Values.Where(t => t.Type == TruckType.Autonomous).ToList();
        var stopped = autonomous.Count(t => !IsProductive(t));
        var exposed = crews.Values.Where(c => IsClosed(c.Zone)).Sum(c => c.Headcount);
        return (trucks.Count, autonomous.Count, stopped, exposed);
    }

    private bool IsClosed(string zone) => locked.Contains(zone) || halted.Contains(zone);

    /// <summary>
    /// Whether an autonomous truck works under autonomy right now (increment 32): it drives a route with a task, and no node it
    /// has still to enter lies in a zone the safety layer has closed (it could not load or pass there); or it loads in an open
    /// zone or dumps at the crusher (increment 26a, waiting its turn included). Idle, halted, in manual dispatch and fail-safe all
    /// count as stopped.
    /// </summary>
    private bool IsProductive(FleetState truck) => truck.Status switch
    {
        TruckStatus.EnRoute => !Ahead(truck).Any(IsClosed),
        TruckStatus.Loading => !IsClosed(truck.Node),
        TruckStatus.Dumping => true,
        _ => false,
    };

    /// <summary>The nodes a truck en route has still to enter (zones are nodes, <see cref="MineLayout"/>).</summary>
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
}
