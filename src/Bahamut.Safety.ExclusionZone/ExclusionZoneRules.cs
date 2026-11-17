using System.Collections.Immutable;
using System.Globalization;
using Bahamut.Contracts;

namespace Bahamut.Safety.ExclusionZone;

/// <summary>Locked zones with the simulated time from which each may be released.</summary>
public sealed record ExclusionZoneState(ImmutableSortedDictionary<string, long> LockedUntil)
{
    public static ExclusionZoneState Initial { get; } = new(ImmutableSortedDictionary.Create<string, long>(StringComparer.Ordinal));
}

/// <summary>Something the controller publishes: a subject and its payload.</summary>
public sealed record SafetyOutput(string Subject, object Payload);

/// <summary>
/// Fixed exclusion-zone rules on simulated time. Not an agent: no LLM, no rationale, no kill-switch,
/// and it can only restrict (lock zones, halt vehicles); a lock is lifted only when its window ends.
/// <list type="bullet">
/// <item>X1: <c>blast.fired</c> locks the blast zone ("blast re-entry") for <see cref="ReentryWindow"/>;
/// a new blast extends the lock. The release is published with the first world event at or after the
/// end of the window (the kernel has no clock ticks), never earlier.</item>
/// <item>X2: a seismic event of magnitude <see cref="HaltMagnitude"/> or more halts autonomous vehicles in its zone, immediately.</item>
/// <item>X3: only simulated-world events count (<see cref="WorldSubjects"/>), also for advancing time;
/// agent output, control commands and kill-switches never change what the controller does.</item>
/// </list>
/// </summary>
/// <remarks>Window and threshold are demo values, not taken from any real mine standard.</remarks>
public static class ExclusionZoneRules
{
    public static readonly long ReentryWindow = SimClock.Minutes(30);

    public const double HaltMagnitude = 1.5;

    public const string BlastReentry = "blast re-entry";

    public const string ReentryWindowElapsed = "re-entry window elapsed";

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
        var locked = state.LockedUntil;
        var outputs = new List<SafetyOutput>();

        // X1: release every expired lock, except a zone being blasted again right now.
        foreach (var (zone, until) in state.LockedUntil)
        {
            if (until <= now && zone != blastZone)
            {
                locked = locked.Remove(zone);
                outputs.Add(new SafetyOutput(Subjects.ZoneLock, new ZoneLock(zone, Locked: false, ReentryWindowElapsed)));
            }
        }

        // X1: lock (or extend the lock on) the blast zone.
        if (blastZone is not null)
        {
            var until = now + ReentryWindow;
            locked = locked.SetItem(blastZone, until);
            outputs.Add(new SafetyOutput(Subjects.ZoneLock, new ZoneLock(blastZone, Locked: true, BlastReentry, until)));
        }

        // X2: halt autonomous vehicles near a strong enough seismic event.
        if (evt.Subject == Subjects.SensorSeismic && evt.Read<SeismicEvent>() is { Magnitude: >= HaltMagnitude } seismic)
        {
            var reason = string.Create(CultureInfo.InvariantCulture, $"seismic event M{seismic.Magnitude:0.0}, threshold M{HaltMagnitude:0.0}");
            outputs.Add(new SafetyOutput(Subjects.FleetHalt, new FleetHalt(seismic.NearZone, reason)));
        }

        return (state with { LockedUntil = locked }, outputs);
    }
}
