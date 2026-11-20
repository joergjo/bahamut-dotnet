using System.Globalization;

namespace Bahamut.Contracts;

/// <summary>
/// Simulated time is the only clock agents may use. It keeps runs and replays deterministic.
/// Text form: "T+mm:ss" or "T+hh:mm:ss" (also "T-...").
/// </summary>
public static class SimClock
{
    public static long Parse(string text)
    {
        var s = text.Trim();
        if (s.Length < 3 || s[0] != 'T' || (s[1] != '+' && s[1] != '-'))
        {
            throw new FormatException($"Simulation time '{text}' must look like T+12:00 or T+01:12:00.");
        }

        var sign = s[1] == '-' ? -1 : 1;
        var parts = s[2..].Split(':').Select(p => int.Parse(p, CultureInfo.InvariantCulture)).ToArray();
        var (h, m, sec) = parts.Length switch
        {
            2 => (0, parts[0], parts[1]),
            3 => (parts[0], parts[1], parts[2]),
            _ => throw new FormatException($"Simulation time '{text}' must have two or three parts."),
        };
        return sign * (h * 3600L + m * 60L + sec) * 1000L;
    }

    public static string Format(long simTimeMs)
    {
        var sign = simTimeMs < 0 ? "-" : "+";
        var t = TimeSpan.FromMilliseconds(Math.Abs(simTimeMs));
        return string.Create(CultureInfo.InvariantCulture, $"T{sign}{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}");
    }

    public static long Minutes(int minutes) => minutes * 60_000L;

    /// <summary>
    /// A duration in hours as people read it, rounded to whole minutes: 10.58 → "10 h 35 min", 10.0 → "10 h", 0.5 → "0 h 30 min".
    /// </summary>
    public static string Hours(double hours)
    {
        var total = (long)Math.Round(hours * 60, MidpointRounding.AwayFromZero);
        var (h, m) = (total / 60, total % 60);
        return m == 0
            ? string.Create(CultureInfo.InvariantCulture, $"{h} h")
            : string.Create(CultureInfo.InvariantCulture, $"{h} h {m} min");
    }
}
