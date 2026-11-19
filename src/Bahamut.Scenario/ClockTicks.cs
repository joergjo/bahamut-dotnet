using Bahamut.Contracts;

namespace Bahamut.Scenario;

/// <summary>
/// The simulated clock (decision 0013). Inserts a <c>sim.tick</c> into a compiled scenario at every whole
/// simulated minute after the start that has no scripted step of its own, up to <see cref="AfterEnd"/> past
/// the last step (captions do not count, so the live run with captions ends where the kernel's does). The kernel and the live simulator play the same list, so both see the same ticks; at a
/// pause or a gate the live clock stops, because the ticks after it wait like every later step.
/// Ticks carry ids of their own (<c>tick-T+00:10:00</c>), so the scripted <c>sim-</c> ids do not shift.
/// </summary>
public static class ClockTicks
{
    public static readonly long Interval = SimClock.Minutes(1);

    /// <summary>How long the clock runs on after the script's last step (a truck dispatched by hand arrives, locks and halts are released).</summary>
    public static readonly long AfterEnd = SimClock.Minutes(60);

    public const string IdPrefix = "tick-";

    /// <summary>The compiled scenario with ticks merged in, in time order.</summary>
    /// <param name="afterEnd">How long to tick on after the last step (default <see cref="AfterEnd"/>; 0 stops with the script).</param>
    public static IReadOnlyList<ScheduledItem> Insert(IReadOnlyList<ScheduledItem> items, long? afterEnd = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0)
        {
            return items;
        }

        var start = items[0].SimTimeMs;
        var end = items.LastOrDefault(i => !i.IsCaption, items[^1]).SimTimeMs + (afterEnd ?? AfterEnd); // a caption or end card after the script ends nothing
        var scripted = items.Where(i => !i.IsCaption).Select(i => i.SimTimeMs).ToHashSet(); // a caption moves nobody's clock
        var first = (long)Math.Floor((double)start / Interval) * Interval + Interval;

        var merged = new List<ScheduledItem>(items.Count + (int)((end - start) / Interval));
        var next = 0;
        for (var at = first; at <= end; at += Interval)
        {
            while (next < items.Count && items[next].SimTimeMs < at)
            {
                merged.Add(items[next++]);
            }

            if (!scripted.Contains(at))
            {
                merged.Add(Tick(at));
            }
        }

        merged.AddRange(items.Skip(next));
        return merged;
    }

    /// <summary>The tick at simulated time <paramref name="at"/>.</summary>
    public static ScheduledItem Tick(long at) =>
        new(at, BusEvent.Create(IdPrefix + SimClock.Format(at), Subjects.SimTick, at, ScenarioRun.Source, new SimTick()), null);

    public static bool IsTick(ScheduledItem item) => item.Event?.Subject == Subjects.SimTick;
}
