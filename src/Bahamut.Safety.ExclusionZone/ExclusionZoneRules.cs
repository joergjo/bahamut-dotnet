using System.Collections.Immutable;
using System.Globalization;
using Bahamut.Contracts;

namespace Bahamut.Safety.ExclusionZone;

/// <summary>
/// Locked zones: blast locks with the simulated time from which each may be released, and gas locks,
/// held until the methane reading drops. A zone is locked while it holds either.
/// </summary>
public sealed record ExclusionZoneState(ImmutableSortedDictionary<string, long> LockedUntil, ImmutableSortedSet<string> GasLocked)
{
    public static ExclusionZoneState Initial { get; } = new(
        ImmutableSortedDictionary.Create<string, long>(StringComparer.Ordinal),
        ImmutableSortedSet.Create<string>(StringComparer.Ordinal));

    public bool IsLocked(string zone) => LockedUntil.ContainsKey(zone) || GasLocked.Contains(zone);
}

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
/// <item>X3: only simulated-world events count (<see cref="WorldSubjects"/>), also for advancing time;
/// agent output, control commands and kill-switches never change what the controller does.</item>
/// <item>X4: a methane reading of <see cref="GasLockPercent"/> or more locks its zone ("flammable gas") and
/// halts autonomous vehicles there, once until released; a reading below <see cref="GasReleasePercent"/>
/// releases it (hysteresis, so a reading hovering at the limit does not toggle the lock).</item>
/// </list>
/// A zone held by both a blast lock and a gas lock is released only when both have ended.
/// </summary>
/// <remarks>Window and thresholds are demo values, not taken from any real mine standard.</remarks>
public static class ExclusionZoneRules
{
    public static readonly long ReentryWindow = SimClock.Minutes(30);

    public const double HaltMagnitude = 1.5;

    /// <summary>X4: methane in percent by volume from which a zone is locked (the methane TARP's orange level).</summary>
    public const double GasLockPercent = MethaneTarp.Orange;

    /// <summary>X4: methane in percent by volume below which a gas lock is released (the methane TARP's yellow level).</summary>
    public const double GasReleasePercent = MethaneTarp.Yellow;

    public const string BlastReentry = "blast re-entry";

    public const string ReentryWindowElapsed = "re-entry window elapsed";

    public const string FlammableGas = "flammable gas";

    /// <summary>The only subjects the controller reads (X3).</summary>
    public static IReadOnlyList<string> WorldSubjects { get; } =
    [
        Subjects.BlastFired,
        Subjects.SensorSeismic,
        Subjects.SensorVentVibration,
        Subjects.SensorGas,
        Subjects.CrewPosition,
        Subjects.FleetState,
    ];

    public static (ExclusionZoneState State, IReadOnlyList<SafetyOutput> Outputs) Apply(ExclusionZoneState state, BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(evt);

        if (!WorldSubjects.Contains(evt.Subject))
        {
            return (state, []);
        }

        var now = evt.SimTimeMs;
        var blastZone = evt.Subject == Subjects.BlastFired ? evt.Read<BlastFired>().Zone : null;
        var methane = evt.Subject == Subjects.SensorGas && evt.Read<GasReading>() is { Gas: GasReading.Methane } reading ? reading : null;
        var next = state;
        var outputs = new List<SafetyOutput>();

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

        // X4: release a gas lock once methane in its zone has dropped below the release level.
        if (methane is not null && methane.Percent < GasReleasePercent && next.GasLocked.Contains(methane.Zone))
        {
            next = next with { GasLocked = next.GasLocked.Remove(methane.Zone) };
            Release(methane.Zone, Inv($"methane {methane.Percent:0.0#}%, below {GasReleasePercent:0.0}%"));
        }

        // X1: lock (or extend the lock on) the blast zone.
        if (blastZone is not null)
        {
            var until = now + ReentryWindow;
            next = next with { LockedUntil = next.LockedUntil.SetItem(blastZone, until) };
            outputs.Add(new SafetyOutput(Subjects.ZoneLock, new ZoneLock(blastZone, Locked: true, BlastReentry, until)));
        }

        // X2: halt autonomous vehicles near a strong enough seismic event.
        if (evt.Subject == Subjects.SensorSeismic && evt.Read<SeismicEvent>() is { Magnitude: >= HaltMagnitude } seismic)
        {
            var reason = Inv($"seismic event M{seismic.Magnitude:0.0}, threshold M{HaltMagnitude:0.0}");
            outputs.Add(new SafetyOutput(Subjects.FleetHalt, new FleetHalt(seismic.NearZone, reason)));
        }

        // X4: lock the zone and halt autonomous vehicles there when methane reaches the lock level.
        if (methane is { Percent: >= GasLockPercent } && !next.GasLocked.Contains(methane.Zone))
        {
            next = next with { GasLocked = next.GasLocked.Add(methane.Zone) };
            outputs.Add(new SafetyOutput(Subjects.ZoneLock, new ZoneLock(methane.Zone, Locked: true, FlammableGas)));
            outputs.Add(new SafetyOutput(Subjects.FleetHalt, new FleetHalt(
                methane.Zone,
                Inv($"methane {methane.Percent:0.0#}%, threshold {GasLockPercent:0.0}%"))));
        }

        return (next, outputs);
    }

    private static string Inv(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
