using Bahamut.Contracts;

namespace Bahamut.Presentation;

/// <summary>
/// What the control room's KPI strip shows (increment 22): the live run's values so far and the radio baseline's at the same
/// simulated time. <paramref name="Scenario"/> is the built-in scenario the run plays; null before it is known, or when the run
/// plays a scenario of its own (then <paramref name="Baseline"/> is null too).
/// </summary>
public sealed record KpiSnapshot(string? Scenario, KpiValues? Live, KpiValues? Baseline)
{
    public static readonly KpiSnapshot Empty = new(null, null, null);
}

/// <summary>
/// The live run's success measures (increment 22), shared by every page like the feed. Takes every bus event at once (not through
/// the reveal: the values add up time, not moments), starts over with each run (<see cref="ScenarioRun.Starts"/>) and clears at a
/// reset. The run's scenario is known once its start is complete (the first event after the start time); from then on the snapshot
/// also carries the baseline's values at the same time.
/// </summary>
public sealed class KpiStrip
{
    private readonly Lock gate = new();
    private readonly HashSet<string> seen = new(StringComparer.Ordinal);
    private readonly List<BusEvent> start = [];
    private KpiMeter? meter;
    private string? scenario;
    private bool identified;
    private KpiSnapshot? cached;

    public KpiSnapshot Snapshot
    {
        get
        {
            lock (gate)
            {
                if (meter?.StartSimTimeMs is null)
                {
                    return KpiSnapshot.Empty;
                }

                var now = meter.LatestSimTimeMs;
                if (cached?.Live?.UntilSimTimeMs != now)
                {
                    cached = new KpiSnapshot(scenario, meter.At(now), scenario is null ? null : RadioBaseline.At(scenario, now));
                }

                return cached;
            }
        }
    }

    public void Add(BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        lock (gate)
        {
            if (ScenarioRun.Starts(evt))
            {
                meter = new KpiMeter();
                seen.Clear();
                start.Clear();
                scenario = null;
                identified = false;
            }

            if (evt.Subject == Subjects.SimStatus && evt.Read<SimStatus>().State == SimState.Ready)
            {
                meter = null; // a reset: nothing to measure until the next run starts
            }

            if (meter is null || Subjects.IsHeartbeat(evt.Subject) || !seen.Add(evt.Id))
            {
                return;
            }

            if (!identified && meter.StartSimTimeMs is { } at && evt.SimTimeMs > at)
            {
                scenario = RadioBaseline.Identify(start);
                identified = true;
            }

            meter.Add(evt);
            if (!identified && evt.SimTimeMs == meter.StartSimTimeMs)
            {
                start.Add(evt);
            }

            cached = null;
        }
    }
}

/// <summary>How the live run compares with the radio baseline on one measure.</summary>
public enum KpiComparison
{
    /// <summary>No baseline, or both the same.</summary>
    Even,

    /// <summary>The run with agents does better.</summary>
    Better,

    /// <summary>The run with agents does worse.</summary>
    Worse,
}

/// <summary>One tile of the KPI strip: a short name, the live and the baseline value as text, and a tooltip saying what it measures.</summary>
public sealed record KpiTile(string Name, string Live, string? Baseline, KpiComparison Comparison, string Tooltip);

/// <summary>The KPI strip's tiles (increment 22), in plain language; every value is a demo value.</summary>
public static class KpiTiles
{
    public const string Label = "Demo values: with agents / radio baseline";

    public static IReadOnlyList<KpiTile> Of(KpiSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Live is not { } live)
        {
            return [];
        }

        var radio = snapshot.Baseline;
        return
        [
            Tile("t / truck-h", live.TonnesPerTruckHour, radio?.TonnesPerTruckHour, "0.0", higherIsBetter: true,
                $"Tonnes loaded per truck-hour: {KpiMeter.TonnesPerTrip:0} t for each truck that reached its loading point, over the hours every truck was on the board."),
            Tile("Autonomy", live.AutonomousUtilization, radio?.AutonomousUtilization, "0%", higherIsBetter: true,
                "Share of the autonomous trucks' time driving to work: en route, with no closed zone ahead."),
            Tile("Stopped, truck-min", live.StoppedMinutes, radio?.StoppedMinutes, "0", higherIsBetter: false,
                "Autonomous truck-minutes not driving to work: idle, halted, waiting for a person, stopped fail-safe or heading for a closed zone."),
            Tile("Exposure, person-min", live.ExposureMinutes, radio?.ExposureMinutes, "0", higherIsBetter: false,
                "Person-minutes in a zone the safety layer has closed (locked or halted). The radio baseline has no agents: people act on the radio after fixed delays."),
            Tile("Fan down, min", live.FanDowntimeMinutes, radio?.FanDowntimeMinutes, "0", higherIsBetter: false,
                "Minutes a failing fan is out of service, booked or expected: a window planned in time (booked by Maintenance or approved by a person) counts its two hours; a fan nobody planned for is expected to fail and be out for four. Over the fan's horizon, hours past the show."),
        ];
    }

    private static KpiTile Tile(string name, double live, double? radio, string format, bool higherIsBetter, string tooltip)
    {
        string Text(double value) => value.ToString(format, System.Globalization.CultureInfo.InvariantCulture);

        // Compare what the strip shows, so equal-looking values never get a colour.
        var comparison = radio is { } r && Text(live) != Text(r)
            ? (live > r) == higherIsBetter ? KpiComparison.Better : KpiComparison.Worse
            : KpiComparison.Even;
        return new(name, Text(live), radio is { } baseline ? Text(baseline) : null, comparison, $"{tooltip} {Label}.");
    }
}
