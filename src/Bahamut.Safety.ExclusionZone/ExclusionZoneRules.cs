using System.Collections.Immutable;
using System.Globalization;
using Bahamut.Contracts;

namespace Bahamut.Safety.ExclusionZone;

/// <summary>
/// Locked zones: blast locks with the simulated time from which each may be released, and gas locks,
/// held until the methane reading drops. A zone is locked while it holds either. <see cref="Halts"/>: the
/// zones whose autonomous vehicles are halted, with what still holds each halt (rule X5).
/// </summary>
public sealed record ExclusionZoneState(
    ImmutableSortedDictionary<string, long> LockedUntil,
    ImmutableSortedSet<string> GasLocked,
    ImmutableSortedDictionary<string, HaltCauses> Halts)
{
    public static ExclusionZoneState Initial { get; } = new(
        ImmutableSortedDictionary.Create<string, long>(StringComparer.Ordinal),
        ImmutableSortedSet.Create<string>(StringComparer.Ordinal),
        ImmutableSortedDictionary.Create<string, HaltCauses>(StringComparer.Ordinal));

    /// <summary>Where every crew with people is (crew id to zone), for rule X6.</summary>
    public ImmutableSortedDictionary<string, string> People { get; init; } = ImmutableSortedDictionary.Create<string, string>(StringComparer.Ordinal);

    /// <summary>Every autonomous truck's latest state (truck id to state): where it is and where it is heading, for rule X6.</summary>
    public ImmutableSortedDictionary<string, FleetState> Autonomous { get; init; } = ImmutableSortedDictionary.Create<string, FleetState>(StringComparer.Ordinal);

    /// <summary>Trucks halted because people are in the zone ahead of them (truck id to the halt, rule X6 ahead, increment 33).</summary>
    public ImmutableSortedDictionary<string, AheadHalt> HaltedAhead { get; init; } = ImmutableSortedDictionary.Create<string, AheadHalt>(StringComparer.Ordinal);

    /// <summary>Trucks halted by a proximity alert (truck id to the halt, rule X6, increment 25), until its quiet window ends.</summary>
    public ImmutableSortedDictionary<string, ProximityHalt> HaltedNear { get; init; } = ImmutableSortedDictionary.Create<string, ProximityHalt>(StringComparer.Ordinal);

    /// <summary>Zones a person stopped work in (zone to the person's role, rule X7); only a person's resume-work releases them.</summary>
    public ImmutableSortedDictionary<string, string> StoppedBy { get; init; } = ImmutableSortedDictionary.Create<string, string>(StringComparer.Ordinal);

    public bool IsLocked(string zone) => LockedUntil.ContainsKey(zone) || GasLocked.Contains(zone) || StoppedBy.ContainsKey(zone);

    public bool HasPeople(string zone) => People.Values.Contains(zone);
}

/// <summary>
/// What holds a zone's halt: a seismic event (until <paramref name="SeismicUntil"/>, the end of its quiet
/// window), flammable gas (until the gas lock is released) and/or people next to an autonomous truck (until the zone
/// has no people any more, <paramref name="People"/>, rule X6) and/or a person's stop-work (until a person resumes work,
/// <paramref name="StopWork"/>, rule X7). The halt is lifted when none holds.
/// </summary>
public sealed record HaltCauses(long? SeismicUntil, bool Gas, bool People = false, bool StopWork = false)
{
    public bool Holds => SeismicUntil is not null || Gas || People || StopWork;
}

/// <summary>A truck halted at <paramref name="Node"/> because people are in <paramref name="Zone"/>, the next zone on its route (rule X6 ahead).</summary>
public sealed record AheadHalt(string Node, string Zone);

/// <summary>
/// A truck halted in <paramref name="Zone"/> because the collision avoidance system saw a person close to it (rule X6,
/// increment 25); it holds until <paramref name="UntilSimTimeMs"/>, the end of the quiet window after the latest alert.
/// </summary>
public sealed record ProximityHalt(string Zone, long UntilSimTimeMs);

/// <summary>Something the controller publishes: a subject and its payload.</summary>
public sealed record SafetyOutput(string Subject, object Payload);

/// <summary>
/// Fixed exclusion-zone rules on simulated time. Not an agent: no LLM, no rationale, no kill-switch,
/// and it can only restrict (lock zones, halt vehicles); a lock is lifted only when its cause is gone
/// (the re-entry window ends, the methane reading drops).
/// <list type="bullet">
/// <item>X1: <c>blast.fired</c> locks the blast zone ("blast re-entry") for <see cref="ReentryWindow"/>;
/// a new blast extends the lock. The release is published with the first world event at or after the
/// end of the window (the kernel has no clock ticks), never earlier.</item>
/// <item>X2: a seismic event of magnitude <see cref="HaltMagnitude"/> or more halts autonomous vehicles in its zone, immediately.</item>
/// <item>X3: only simulated-world events count (<see cref="WorldSubjects"/>, including the clock's ticks), also for advancing time,
/// and a person's commands (<c>human.command</c> from a people's source, <see cref="HumanCommand.FromPerson"/>); agent output,
/// control commands and kill-switches never change what the controller does.</item>
/// <item>X4: a methane reading of <see cref="GasLockPercent"/> or more locks its zone ("flammable gas") and
/// halts autonomous vehicles there, once until released; a reading below <see cref="GasReleasePercent"/>
/// releases it (hysteresis, so a reading hovering at the limit does not toggle the lock).</item>
/// <item>X5: a halt is lifted (<c>fleet.halt.lifted</c>) once all its causes have cleared: a seismic halt
/// after <see cref="SeismicQuietWindow"/> without another seismic event of <see cref="HaltMagnitude"/> or more
/// in the zone (published with the first world event at or after the end of the window, like X1), a gas
/// halt when the zone's gas lock is released, a people halt when the zone has no people any more. Lifting only
/// allows a person or dispatch to move the vehicles again; it moves nothing itself.</item>
/// <item>X6 (increment 19): when people (<c>crew.position</c>, headcount above zero) and an autonomous truck
/// (<c>fleet.state</c>) are in the same zone, halt autonomous vehicles there, once; it holds until the zone has no
/// people any more (X5). A runtime backstop: the envelope's E7 keeps autonomous routes out of zones with people.
/// <b>Ahead</b> (increment 33): when the next node on an autonomous truck's route is a zone with people, or a crew enters
/// that zone while the truck is on its way, halt that truck at the node it last passed (<c>fleet.halt</c> with its truck id;
/// the zone is not closed), once; it holds until the zone ahead has no people any more, then that truck's halt is lifted
/// (X5). So no autonomous truck enters a zone with people, also on a start plan the envelope never judged.
/// <b>Proximity</b> (increment 25): a proximity alert (<c>sensor.proximity</c>) on an autonomous truck halts that truck where it
/// is, at once (<c>fleet.halt</c> with its truck id); a further alert on it extends the halt. It holds for
/// <see cref="ProximityQuietWindow"/> after the latest alert, then that truck's halt is lifted (X5), unless the truck is also
/// halted ahead. An alert on a manned truck halts nothing: its driver decides, and Safety Risk scores the near miss.</item>
/// <item>X7 (increment 21): a person's stop-work locks the zone ("stop-work by safety-officer") and halts autonomous vehicles
/// there, once; only a person's resume-work releases the lock (unless another lock holds) and clears that cause of the halt
/// (X5 lifts it when no other cause holds). Nothing else releases it: not the end of a re-entry window, not the methane
/// dropping, not anything an agent publishes.</item>
/// </list>
/// A zone held by both a blast lock and a gas lock is released only when both have ended.
/// </summary>
/// <remarks>Window and thresholds are demo values, not taken from any real mine standard.</remarks>
public static class ExclusionZoneRules
{
    public static readonly long ReentryWindow = SimClock.Minutes(30);

    public const double HaltMagnitude = 1.5;

    /// <summary>X5: a seismic halt is lifted after this long without another seismic event of <see cref="HaltMagnitude"/> or more in its zone.</summary>
    public static readonly long SeismicQuietWindow = SimClock.Minutes(30);

    /// <summary>X6 proximity: a truck's proximity halt is lifted after this long without another alert on it (increment 25).</summary>
    public static readonly long ProximityQuietWindow = SimClock.Minutes(5);

    /// <summary>X4: methane in percent by volume from which a zone is locked (the methane TARP's orange level).</summary>
    public const double GasLockPercent = MethaneTarp.Orange;

    /// <summary>X4: methane in percent by volume below which a gas lock is released (the methane TARP's yellow level).</summary>
    public const double GasReleasePercent = MethaneTarp.Yellow;

    public const string BlastReentry = "blast re-entry";

    public const string ReentryWindowElapsed = "re-entry window elapsed";

    public const string FlammableGas = "flammable gas";

    /// <summary>Start of an X6 halt's reason ("people and an autonomous truck in section-1").</summary>
    public const string PeopleAndTruck = "people and an autonomous truck";

    /// <summary>Start of an X6 ahead halt's reason ("people ahead in section-4", increment 33).</summary>
    public const string PeopleAhead = "people ahead in";

    /// <summary>Start of an X6 proximity halt's reason ("proximity alert: person within 6 m", increment 25).</summary>
    public const string PersonWithin = "proximity alert: person within";

    /// <summary>Start of an X6 proximity halt's lift reason ("no proximity alert for 5 min").</summary>
    public const string NoProximityAlert = "no proximity alert for";

    /// <summary>Start of an X6 halt's lift reason ("no people in section-1 any more").</summary>
    public const string NoPeople = "no people in";

    /// <summary>Start of an X7 lock's and halt's reason ("stop-work by safety-officer").</summary>
    public const string StopWorkBy = "stop-work by";

    /// <summary>Start of an X7 release's and lift's reason ("work resumed by safety-officer").</summary>
    public const string WorkResumedBy = "work resumed by";

    /// <summary>The only subjects the controller reads (X3).</summary>
    public static IReadOnlyList<string> WorldSubjects { get; } =
    [
        Subjects.BlastFired,
        Subjects.SensorSeismic,
        Subjects.SensorVentVibration,
        Subjects.SensorGas,
        Subjects.SensorProximity,
        Subjects.CrewPosition,
        Subjects.FleetState,
        Subjects.SimTick,
    ];

    public static (ExclusionZoneState State, IReadOnlyList<SafetyOutput> Outputs) Apply(ExclusionZoneState state, BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(evt);

        var command = HumanCommand.FromPerson(evt);
        if (!WorldSubjects.Contains(evt.Subject) && command is null)
        {
            return (state, []);
        }

        var now = evt.SimTimeMs;
        var blastZone = evt.Subject == Subjects.BlastFired ? evt.Read<BlastFired>().Zone : null;
        var methane = evt.Subject == Subjects.SensorGas && evt.Read<GasReading>() is { Gas: GasReading.Methane } reading ? reading : null;
        var seismic = evt.Subject == Subjects.SensorSeismic ? evt.Read<SeismicEvent>() : null;
        var haltingZone = seismic is { Magnitude: >= HaltMagnitude } ? seismic.NearZone : null;
        var proximity = evt.Subject == Subjects.SensorProximity ? evt.Read<ProximityAlert>() : null;
        var next = state;
        var outputs = new List<SafetyOutput>();

        // X6: keep track of where people and autonomous trucks are.
        if (evt.Subject == Subjects.CrewPosition && evt.Read<CrewPosition>() is var crew)
        {
            next = next with { People = crew.Headcount > 0 ? next.People.SetItem(crew.CrewId, crew.Zone) : next.People.Remove(crew.CrewId) };
        }
        else if (evt.Subject == Subjects.FleetState && evt.Read<FleetState>() is { Type: TruckType.Autonomous } truck)
        {
            next = next with { Autonomous = next.Autonomous.SetItem(truck.TruckId, truck) };
        }

        void Release(string zone, string reason)
        {
            if (!next.IsLocked(zone))
            {
                outputs.Add(new SafetyOutput(Subjects.ZoneLock, new ZoneLock(zone, Locked: false, reason)));
            }
        }

        // X1: release every expired blast lock, except a zone being blasted again right now.
        foreach (var (zone, until) in state.LockedUntil)
        {
            if (until <= now && zone != blastZone)
            {
                next = next with { LockedUntil = next.LockedUntil.Remove(zone) };
                Release(zone, ReentryWindowElapsed);
            }
        }

        // X5: a seismic halt's quiet window has ended, except in a zone shaking again right now.
        foreach (var (zone, causes) in state.Halts)
        {
            if (causes.SeismicUntil is { } until && until <= now && zone != haltingZone)
            {
                Clear(zone, c => c with { SeismicUntil = null }, Inv($"no seismic event of M{HaltMagnitude:0.0} or more for {SeismicQuietWindow / 60_000} min"));
            }
        }

        // X4: release a gas lock once methane in its zone has dropped below the release level; X5: that also
        // clears the zone's gas halt.
        if (methane is not null && methane.Percent < GasReleasePercent && next.GasLocked.Contains(methane.Zone))
        {
            var reason = Inv($"methane {methane.Percent:0.0#}%, below {GasReleasePercent:0.0}%");
            next = next with { GasLocked = next.GasLocked.Remove(methane.Zone) };
            Release(methane.Zone, reason);
            Clear(methane.Zone, c => c with { Gas = false }, reason);
        }

        // X1: lock (or extend the lock on) the blast zone.
        if (blastZone is not null)
        {
            var until = now + ReentryWindow;
            next = next with { LockedUntil = next.LockedUntil.SetItem(blastZone, until) };
            outputs.Add(new SafetyOutput(Subjects.ZoneLock, new ZoneLock(blastZone, Locked: true, BlastReentry, until)));
        }

        // X2: halt autonomous vehicles near a strong enough seismic event; X5: it holds for the quiet window.
        if (haltingZone is not null)
        {
            var reason = Inv($"seismic event M{seismic!.Magnitude:0.0}, threshold M{HaltMagnitude:0.0}");
            outputs.Add(new SafetyOutput(Subjects.FleetHalt, new FleetHalt(haltingZone, reason)));
            Hold(haltingZone, c => c with { SeismicUntil = now + SeismicQuietWindow });
        }

        // X4: lock the zone and halt autonomous vehicles there when methane reaches the lock level.
        if (methane is { Percent: >= GasLockPercent } && !next.GasLocked.Contains(methane.Zone))
        {
            next = next with { GasLocked = next.GasLocked.Add(methane.Zone) };
            outputs.Add(new SafetyOutput(Subjects.ZoneLock, new ZoneLock(methane.Zone, Locked: true, FlammableGas)));
            outputs.Add(new SafetyOutput(Subjects.FleetHalt, new FleetHalt(
                methane.Zone,
                Inv($"methane {methane.Percent:0.0#}%, threshold {GasLockPercent:0.0}%"))));
            Hold(methane.Zone, c => c with { Gas = true });
        }

        // X7: a person stops work in a zone (lock and halt), or resumes it; nothing else releases a person's lock.
        if (command is { Kind: HumanCommand.StopWork, Zone: { } stopZone } && !next.StoppedBy.ContainsKey(stopZone))
        {
            var reason = $"{StopWorkBy} {command.Role}";
            next = next with { StoppedBy = next.StoppedBy.SetItem(stopZone, command.Role) };
            outputs.Add(new SafetyOutput(Subjects.ZoneLock, new ZoneLock(stopZone, Locked: true, reason)));
            outputs.Add(new SafetyOutput(Subjects.FleetHalt, new FleetHalt(stopZone, reason)));
            Hold(stopZone, c => c with { StopWork = true });
        }
        else if (command is { Kind: HumanCommand.ResumeWork, Zone: { } resumeZone } && next.StoppedBy.ContainsKey(resumeZone))
        {
            var reason = $"{WorkResumedBy} {command.Role}";
            next = next with { StoppedBy = next.StoppedBy.Remove(resumeZone) };
            Release(resumeZone, reason);
            Clear(resumeZone, c => c with { StopWork = false }, reason);
        }

        // X6: people and an autonomous truck in one zone halt autonomous vehicles there; the halt holds until the people
        // have left (X5).
        foreach (var zone in MineLayout.Zones)
        {
            var held = next.Halts.GetValueOrDefault(zone) is { People: true };
            if (!held && next.HasPeople(zone) && next.Autonomous.Values.Any(t => t.Node == zone))
            {
                outputs.Add(new SafetyOutput(Subjects.FleetHalt, new FleetHalt(zone, $"{PeopleAndTruck} in {zone}")));
                Hold(zone, c => c with { People = true });
            }
            else if (held && !next.HasPeople(zone))
            {
                Clear(zone, c => c with { People = false }, $"{NoPeople} {zone} any more");
            }
        }

        // X6 ahead: halt an autonomous truck on its way into a zone with people at the node it last passed; lift that halt
        // once the zone ahead has no people any more.
        foreach (var (truckId, halt) in next.HaltedAhead)
        {
            if (!next.HasPeople(halt.Zone))
            {
                next = next with { HaltedAhead = next.HaltedAhead.Remove(truckId) };
                if (!next.HaltedNear.ContainsKey(truckId))
                {
                    outputs.Add(new SafetyOutput(Subjects.FleetHaltLifted, new FleetHaltLifted(halt.Node, $"{NoPeople} {halt.Zone} any more", truckId)));
                }
            }
        }

        foreach (var (truckId, truck) in next.Autonomous)
        {
            if (!next.HaltedAhead.ContainsKey(truckId) && NextZone(truck) is { } ahead && next.HasPeople(ahead))
            {
                next = next with { HaltedAhead = next.HaltedAhead.SetItem(truckId, new AheadHalt(truck.Node, ahead)) };
                outputs.Add(new SafetyOutput(Subjects.FleetHalt, new FleetHalt(truck.Node, $"{PeopleAhead} {ahead}", truckId)));
            }
        }

        // X6 proximity: a truck's quiet window has ended (except for a truck alerted again right now); lift its halt unless it
        // is also halted ahead. Then a new alert on an autonomous truck halts it, or extends its halt.
        foreach (var (truckId, halt) in state.HaltedNear)
        {
            if (halt.UntilSimTimeMs <= now && truckId != proximity?.TruckId)
            {
                next = next with { HaltedNear = next.HaltedNear.Remove(truckId) };
                if (!next.HaltedAhead.ContainsKey(truckId))
                {
                    var minutes = ProximityQuietWindow / 60_000;
                    outputs.Add(new SafetyOutput(Subjects.FleetHaltLifted, new FleetHaltLifted(halt.Zone, $"{NoProximityAlert} {minutes} min", truckId)));
                }
            }
        }

        if (proximity is not null && next.Autonomous.ContainsKey(proximity.TruckId))
        {
            var held = next.HaltedNear.ContainsKey(proximity.TruckId);
            var zone = held ? next.HaltedNear[proximity.TruckId].Zone : proximity.Zone;
            next = next with { HaltedNear = next.HaltedNear.SetItem(proximity.TruckId, new ProximityHalt(zone, now + ProximityQuietWindow)) };
            if (!held)
            {
                outputs.Add(new SafetyOutput(Subjects.FleetHalt, new FleetHalt(proximity.Zone, Inv($"{PersonWithin} {proximity.Metres:0.#} m"), proximity.TruckId)));
            }
        }

        return (next, outputs);

        void Hold(string zone, Func<HaltCauses, HaltCauses> change) =>
            next = next with { Halts = next.Halts.SetItem(zone, change(next.Halts.GetValueOrDefault(zone) ?? new HaltCauses(null, false))) };

        // Removes one cause of a zone's halt; lifts the halt when it was the last.
        void Clear(string zone, Func<HaltCauses, HaltCauses> change, string reason)
        {
            if (!next.Halts.TryGetValue(zone, out var causes))
            {
                return;
            }

            var remaining = change(causes);
            if (remaining.Holds)
            {
                next = next with { Halts = next.Halts.SetItem(zone, remaining) };
                return;
            }

            next = next with { Halts = next.Halts.Remove(zone) };
            outputs.Add(new SafetyOutput(Subjects.FleetHaltLifted, new FleetHaltLifted(zone, reason)));
        }
    }

    /// <summary>The zone in an X6 ahead halt's reason ("people ahead in section-4" gives section-4), or null for any other reason.</summary>
    public static string? ZoneAhead(string reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        return reason.StartsWith(PeopleAhead + " ", StringComparison.Ordinal) ? reason[(PeopleAhead.Length + 1)..] : null;
    }

    /// <summary>True for an X6 proximity halt's reason ("proximity alert: person within 6 m", increment 25).</summary>
    public static bool IsProximity(string reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        return reason.StartsWith(PersonWithin, StringComparison.Ordinal);
    }

    /// <summary>The next node on an autonomous truck's route, if the truck is driving and that node is a zone.</summary>
    private static string? NextZone(FleetState truck)
    {
        if (truck.Status != TruckStatus.EnRoute)
        {
            return null;
        }

        var at = -1;
        for (var i = 0; i < truck.Route.Count; i++)
        {
            if (truck.Route[i] == truck.Node)
            {
                at = i;
            }
        }

        return at + 1 < truck.Route.Count && MineLayout.IsKnown(truck.Route[at + 1]) ? truck.Route[at + 1] : null;
    }

    private static string Inv(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
