namespace Bahamut.Contracts;

/// <summary>
/// Fictional demo mine: four mining sections plus a ramp section, arranged in a line.
/// </summary>
public static class MineLayout
{
    public static readonly IReadOnlyList<string> Zones =
        ["section-1", "section-2", "section-3", "section-4", "section-5-ramp"];

    private static readonly Dictionary<string, string[]> Adjacent = new()
    {
        ["section-1"] = ["section-2"],
        ["section-2"] = ["section-1", "section-3"],
        ["section-3"] = ["section-2", "section-4"],
        ["section-4"] = ["section-3", "section-5-ramp"],
        ["section-5-ramp"] = ["section-4"],
    };

    public static IReadOnlyList<string> Neighbours(string zone) =>
        Adjacent.TryGetValue(zone, out var neighbours) ? neighbours : [];

    public static bool IsKnown(string zone) => Adjacent.ContainsKey(zone);
}
