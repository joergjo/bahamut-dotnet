using System.Text.RegularExpressions;
using Bahamut.Agents.ShiftPlanning;
using Bahamut.Contracts;

namespace Bahamut.Presentation;

/// <summary>
/// Who sees a worker's hours (increment 31, POPIA, <c>docs/governance.md</c>): only the safety officer, who decides on the
/// fatigue rule, sees how long a person would work ("10 h 35 min"). Everyone else, and a viewer nobody signed in, sees that
/// the person is over the limit ("over 10 h"), not by how much. The payloads, the log on disk and the model's text keep the
/// number; this is what the screen shows.
/// </summary>
public static partial class WorkerData
{
    /// <summary>The fatigue limit in words: "10 h".</summary>
    public static string Limit { get; } = SimClock.Hours(ShiftPlanningAgent.MaxHoursPerShift);

    /// <summary>A flag without the number, for a chip or a figure on the map: "over 10 h".</summary>
    public static string OverLimit { get; } = $"over {Limit}";

    /// <summary>True if <paramref name="viewer"/> may see a worker's hours: the safety officer only.</summary>
    public static bool SeesHours(StaffMember? viewer) => viewer?.Role == Staff.SafetyOfficer;

    /// <summary>The hours of a flag as <paramref name="viewer"/> sees them: "10 h 35 min", or "over 10 h".</summary>
    public static string Hours(string hours, StaffMember? viewer)
    {
        ArgumentNullException.ThrowIfNull(hours);
        return SeesHours(viewer) ? hours : OverLimit;
    }

    /// <summary>A text as <paramref name="viewer"/> sees it: unchanged for the safety officer, <see cref="WithoutHours"/> for anyone else.</summary>
    public static string For(string text, StaffMember? viewer)
    {
        ArgumentNullException.ThrowIfNull(text);
        return SeesHours(viewer) ? text : WithoutHours(text);
    }

    /// <summary>
    /// The text with a worker's hours replaced by the limit they break, in every form a flag takes:
    /// <list type="bullet">
    /// <item>The roster's violation: "crew-a-fitter (fitter) would work 10 h 35 min by T+08:00:00, more than 10 h per shift"
    /// reads "... would work more than 10 h per shift by T+08:00:00".</item>
    /// <item>A card's flag: "Fitter would work 10 h 35 min (limit 10 h)" reads "Fitter would work over 10 h".</item>
    /// <item>A callout: "flag: fitter would work 10 h 35 min" reads "flag: fitter would work over 10 h" (no longer than before: the callout is narrow).</item>
    /// </list>
    /// </summary>
    public static string WithoutHours(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        text = ByShiftChange().Replace(text, "would work more than ${limit} per shift by ${until}");
        text = WithLimit().Replace(text, "would work over ${limit}");
        return Bare().Replace(text, $"would work {OverLimit}");
    }

    private const string HoursPattern = @"\d+ h(?: \d+ min)?";

    [GeneratedRegex($@"would work {HoursPattern} by (?<until>T[+-][\d:]+), more than (?<limit>{HoursPattern}) per shift")]
    private static partial Regex ByShiftChange();

    [GeneratedRegex($@"would work {HoursPattern} \(limit (?<limit>{HoursPattern})\)")]
    private static partial Regex WithLimit();

    [GeneratedRegex($@"would work {HoursPattern}")]
    private static partial Regex Bare();
}
