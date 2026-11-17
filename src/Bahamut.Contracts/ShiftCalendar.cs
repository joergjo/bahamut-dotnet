namespace Bahamut.Contracts;

/// <summary>
/// The demo's shift pattern on simulated time: shifts of <see cref="Length"/> starting at T+00:00
/// (… T-08:00, T+00:00, T+08:00 …). Shared by every agent that plans around shifts. Demo values.
/// </summary>
public static class ShiftCalendar
{
    public static readonly long Length = SimClock.Minutes(8 * 60);

    /// <summary>The first shift change strictly after <paramref name="simTimeMs"/>.</summary>
    public static long NextChange(long simTimeMs) => (long)(Math.Floor((double)simTimeMs / Length) + 1) * Length;
}
