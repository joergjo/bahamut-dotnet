namespace Bahamut.Contracts;

/// <summary>
/// The demo's methane TARP (TARP-GAS-001): trigger levels for a methane reading in percent by volume.
/// Safety Risk scores readings against it, and the exclusion zone controller locks a zone at
/// <see cref="Orange"/> and releases it below <see cref="Yellow"/> (decision record "Methane scenario").
/// </summary>
/// <remarks>Demo values, not taken from any real TARP or mine standard.</remarks>
public static class MethaneTarp
{
    public const string Id = "TARP-GAS-001";

    /// <summary>From this reading on: yellow (watch, check ventilation).</summary>
    public const double Yellow = 0.5;

    /// <summary>From this reading on: orange (withdraw people; the safety layer locks the zone and halts autonomous vehicles).</summary>
    public const double Orange = 1.0;

    /// <summary>From this reading on: red (evacuate).</summary>
    public const double Red = 2.0;

    /// <summary>The TARP level of a methane reading on its own.</summary>
    public static TarpLevel Level(double percent) => percent switch
    {
        >= Red => TarpLevel.Red,
        >= Orange => TarpLevel.Orange,
        >= Yellow => TarpLevel.Yellow,
        _ => TarpLevel.Green,
    };

    /// <summary>The reading's threshold for <paramref name="level"/> (yellow, orange or red).</summary>
    public static double Threshold(TarpLevel level) => level switch
    {
        TarpLevel.Yellow => Yellow,
        TarpLevel.Orange => Orange,
        TarpLevel.Red => Red,
        _ => throw new ArgumentOutOfRangeException(nameof(level), level, "Green has no threshold."),
    };
}
