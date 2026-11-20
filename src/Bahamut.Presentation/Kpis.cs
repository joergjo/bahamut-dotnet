using System.Collections.Immutable;
using System.Globalization;
using Bahamut.Contracts;
using Bahamut.Safety.ExclusionZone;

namespace Bahamut.Presentation;

/// <summary>
/// The capstone's success measures for one run, from the start of the run to <see cref="UntilSimTimeMs"/> (increment 22). All are
/// demo values from a simulated mine, never real figures.
/// </summary>
/// <param name="Trips">Trucks that reached their loading point (a load each, <see cref="KpiMeter.TonnesPerTrip"/>).</param>
/// <param name="TruckHours">Hours every truck of the run was on the board, together.</param>
/// <param name="TonnesPerTruckHour">Tonnes loaded per truck-hour: trips times the fixed load, over truck-hours.</param>
/// <param name="AutonomousUtilization">Share of the autonomous trucks' time under autonomy: not halted, in manual dispatch or
/// stopped fail-safe (0 to 1; 1 when there are no autonomous trucks).</param>
/// <param name="StoppedMinutes">Autonomous truck-minutes halted, in manual dispatch or stopped fail-safe.</param>
/// <param name="ExposureMinutes">Person-minutes in a zone the safety layer has closed (locked, or halted by the exclusion zone
/// controller): the hazard reference both runs share, with or without agents.</param>
/// <param name="FanDowntimeMinutes">Minutes of approved maintenance windows (a fan out of service); none are approved yet.</param>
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
        $"{TonnesPerTruckHour:0.0} t/truck-h ({Trips} loads, {TruckHours:0.00} truck-h) · autonomy {AutonomousUtilization:0%} · stopped or manual {StoppedMinutes:0} truck-min · exposure {ExposureMinutes:0} person-min · fan out of service {FanDowntimeMinutes:0} min");
}

/// <summary>
/// Measures a run's <see cref="KpiValues"/> from its event stream, one event at a time, in time order (increment 22). Deterministic:
/// it reads only the events and their simulated time. The run starts with the first event it sees; state carries forward between
/// events, so time with nothing happening counts too (<see cref="At"/> adds the time up to any later moment).
/// <list type="bullet">
/// <item>A load is a truck arriving at its loading point (<c>fleet.state</c> idle at it, after being en route).</item>
/// <item>A zone is closed while locked (<c>zone.lock</c>) or halted (<c>fleet.halt</c> until <c>fleet.halt.lifted</c>), both only
/// from the exclusion zone controller, as in the envelope and the fleet.</item>
/// <item>A maintenance window counts as fan downtime once a person approves it (<c>human.decision</c>), for the part of it that
/// lies within the run so far.</item>
/// </list>
/// </summary>
public sealed class KpiMeter
{
    /// <summary>Tonnes per load (demo value; a fixed load per trip).</summary>
    public const double TonnesPerTrip = 60;

    private const double MsPerMinute = 60_000;

    private ImmutableSortedDictionary<string, FleetState> trucks = ImmutableSortedDictionary.Create<string, FleetState>(StringComparer.Ordinal);
    private ImmutableSortedDictionary<string, CrewPosition> crews = ImmutableSortedDictionary.Create<string, CrewPosition>(StringComparer.Ordinal);
    private ImmutableSortedDictionary<string, MaintenanceWindow> proposed = ImmutableSortedDictionary.Create<string, MaintenanceWindow>(StringComparer.Ordinal);
    private ImmutableList<MaintenanceWindow> approved = [];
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
                if (trucks.TryGetValue(state.TruckId, out var before) && before.Status == TruckStatus.EnRoute &&
                    state.Status == TruckStatus.Idle && state.Node == state.LoadingPoint)
                {
                    trips++;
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

            case Subjects.FleetHalt when evt.Source == ExclusionZoneController.ComponentName:
                halted = halted.Add(evt.Read<FleetHalt>().Zone);
                break;

            case Subjects.FleetHaltLifted when evt.Source == ExclusionZoneController.ComponentName:
                halted = halted.Remove(evt.Read<FleetHaltLifted>().Zone);
                break;

            case Subjects.MaintenanceWindowProposed:
                var window = evt.Read<MaintenanceWindow>();
                proposed = proposed.SetItem(window.Id, window);
                break;

            case Subjects.HumanDecision:
                var decision = evt.Read<HumanDecision>();
                if (decision.Outcome == DecisionOutcome.Approved && proposed.TryGetValue(decision.RecommendationId, out var booked))
                {
                    approved = approved.Add(booked);
                    proposed = proposed.Remove(decision.RecommendationId);
                }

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
        var from = start ?? until;
        var fanMs = approved.Sum(w => (double)Math.Max(0, Math.Min(w.EndSimTimeMs, until) - Math.Max(w.StartSimTimeMs, from)));

        return new KpiValues(
            until,
            trips,
            truckHours,
            truckHours > 0 ? trips * TonnesPerTrip / truckHours : 0,
            autonomousTotal > 0 ? 1 - (stoppedTotal / autonomousTotal) : 1,
            stoppedTotal / MsPerMinute,
            (exposureMs + (exposure * span)) / MsPerMinute,
            fanMs / MsPerMinute);
    }

    /// <summary>How many trucks, autonomous trucks, stopped autonomous trucks and people in closed zones there are right now.</summary>
    private (int Trucks, int Autonomous, int Stopped, int Exposed) Rates()
    {
        var autonomous = trucks.Values.Where(t => t.Type == TruckType.Autonomous).ToList();
        var stopped = autonomous.Count(t => t.Status is TruckStatus.Halted or TruckStatus.ManualDispatch or TruckStatus.FailSafe);
        var exposed = crews.Values.Where(c => locked.Contains(c.Zone) || halted.Contains(c.Zone)).Sum(c => c.Headcount);
        return (trucks.Count, autonomous.Count, stopped, exposed);
    }
}
