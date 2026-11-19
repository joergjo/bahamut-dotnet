using Bahamut.Contracts;

namespace Bahamut.Presentation;

/// <summary>
/// The control room's "Agent activity" column (increment 18b): what the agents produced, what the safety layer
/// decided and what people did, newest first. A view over the feed's entries; the full feed stays on <c>/log</c>.
/// <list type="bullet">
/// <item>In: agent outputs, safety-layer events (locks, halts and their lifting, envelope verdicts), people's
/// decisions (inbox approvals and rejections, dispatch by hand) and kill switches.</item>
/// <item>Out: sensor readings, fleet telemetry, world events (blast, crew positions; the map shows them), the
/// simulator's status and commands, and the approved command the envelope publishes next to its verdict (the
/// verdict already says "approved").</item>
/// </list>
/// </summary>
public static class ActivityStream
{
    /// <summary>How many entries the column keeps; older ones stay in the log.</summary>
    public const int DefaultLimit = 40;

    private static readonly string ApprovedCommand = EventText.ShortSubject(Subjects.FleetCommandApproved);
    private static readonly string KillSwitchPrefix = EventText.ShortSubject(Subjects.KillSwitchPrefix);

    /// <summary>Whether the activity column shows <paramref name="entry"/>.</summary>
    public static bool Shows(FeedEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Category switch
        {
            FeedCategory.Agent or FeedCategory.Decision => true,
            FeedCategory.Safety => entry.Subject != ApprovedCommand,
            FeedCategory.Control => entry.Subject.StartsWith(KillSwitchPrefix, StringComparison.Ordinal),
            _ => false,
        };
    }

    /// <summary>The entries the column shows, newest first, at most <paramref name="limit"/>.</summary>
    public static IReadOnlyList<FeedEntry> Of(IEnumerable<FeedEntry> entries, int limit = DefaultLimit)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        return [.. entries.Where(Shows).OrderByDescending(e => e.Sequence).Take(limit)];
    }
}
