using Bahamut.Contracts;

namespace Bahamut.Presentation;

/// <summary>
/// The control room's "Agent activity" column (increment 18b): what the agents produced, what the safety layer
/// decided and what people did, newest first. A view over the feed's entries; the full feed stays on <c>/log</c>.
/// <list type="bullet">
/// <item>In: agent outputs, safety-layer events (locks, halts and their lifting, envelope verdicts), people's
/// decisions (inbox approvals and rejections, dispatch by hand), kill switches, and survey reports (increment 18g: the
/// report an agent acts on in act 5, so the audience sees where the bad data came from).</item>
/// <item>Out: sensor readings, fleet telemetry, world events (blast, crew positions; the map shows them), the
/// simulator's status and commands, and the approved command or booked window the envelope publishes next to its verdict
/// (the verdict already says "approved" or "booked", increment 23).</item>
/// </list>
/// </summary>
public static class ActivityStream
{
    /// <summary>How many entries the column keeps; older ones stay in the log.</summary>
    public const int DefaultLimit = 40;

    private static readonly string ApprovedCommand = EventText.ShortSubject(Subjects.FleetCommandApproved);
    private static readonly string BookedWindow = EventText.ShortSubject(Subjects.MaintenanceWindowBooked);
    private static readonly string KillSwitchPrefix = EventText.ShortSubject(Subjects.KillSwitchPrefix);
    private static readonly string SurveyReport = EventText.ShortSubject(Subjects.SurveyReport);

    /// <summary>Whether the activity column shows <paramref name="entry"/>.</summary>
    public static bool Shows(FeedEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Category switch
        {
            FeedCategory.Agent or FeedCategory.Decision => true,
            FeedCategory.Safety => entry.Subject != ApprovedCommand && entry.Subject != BookedWindow,
            FeedCategory.Control => entry.Subject.StartsWith(KillSwitchPrefix, StringComparison.Ordinal),
            FeedCategory.World => entry.Subject == SurveyReport,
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

    // A route proposal and its verdict, or a booking and its verdict (increment 23): one line each, matched by command or window id.
    private static readonly HashSet<string> Proposals = [EventText.ShortSubject(Subjects.FleetCommandProposed), EventText.ShortSubject(Subjects.MaintenanceWindowProposed)];
    private static readonly HashSet<string> Verdicts = [EventText.ShortSubject(Subjects.EnvelopeVerdict), EventText.ShortSubject(Subjects.MaintenanceVerdict)];

    /// <summary>
    /// The column's lines (increment 18f): one plain line per entry, newest first, at most <paramref name="limit"/>. A route
    /// proposal and the envelope's verdict on it are one line, placed where the proposal is: the proposal alone while the
    /// verdict has not arrived (or is held back by the reveal), then the whole line ("Route via the ramp: rejected, runs
    /// next to orange section-4").
    /// </summary>
    public static IReadOnlyList<ActivityLine> Lines(IReadOnlyList<FeedEntry> entries, int limit = DefaultLimit)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        var shown = entries.Where(Shows).ToList();
        var proposals = shown.Where(e => Proposals.Contains(e.Subject) && e.CommandId is not null).Select(e => e.CommandId!).ToHashSet(StringComparer.Ordinal);
        var verdicts = shown
            .Where(e => Verdicts.Contains(e.Subject) && e.CommandId is not null && proposals.Contains(e.CommandId))
            .GroupBy(e => e.CommandId!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
        return
        [
            .. shown
                .Where(e => !(Verdicts.Contains(e.Subject) && e.CommandId is not null && verdicts.ContainsKey(e.CommandId)))
                .OrderByDescending(e => e.Sequence)
                .Take(limit)
                .Select(e => Proposals.Contains(e.Subject) && e.CommandId is not null && verdicts.TryGetValue(e.CommandId, out var verdict)
                    ? new ActivityLine(e, verdict.Plain, verdict)
                    : new ActivityLine(e, e.Plain, null)),
        ];
    }

    /// <summary>
    /// What <paramref name="entry"/> builds on (increment 18c): the outputs of agents, the safety layer and people it
    /// names as evidence, in its evidence order, and how many world events (sensor readings, blasts, positions) it
    /// names besides. Evidence the feed no longer holds is left out.
    /// </summary>
    public static (IReadOnlyList<FeedEntry> Outputs, int WorldEvents) BuildsOn(IReadOnlyList<FeedEntry> entries, FeedEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(entry);
        var byId = entries.GroupBy(e => e.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
        var named = entry.Evidence.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
        return ([.. named.Where(e => e.Provenance != Provenance.World)], named.Count(e => e.Provenance == Provenance.World));
    }
}

/// <summary>
/// One line of the activity column (increment 18f): an entry with its plain text; a route proposal also carries the
/// envelope's verdict on it, whose text the line then shows.
/// </summary>
public sealed record ActivityLine(FeedEntry Entry, string Text, FeedEntry? Verdict)
{
    /// <summary>The line's tone: the verdict's once it is there (a rejection is a warning), else the entry's.</summary>
    public FeedTone Tone => Verdict?.Tone ?? Entry.Tone;

    /// <summary>The ids this line stands for (the proposal and its verdict), for highlighting a chain.</summary>
    public IReadOnlyList<string> Ids => Verdict is null ? [Entry.Id] : [Entry.Id, Verdict.Id];

    /// <summary>The safety rule behind the line, for the tooltip: the verdict's broken rules, or a safety-layer entry's rule.</summary>
    public string? Rule => Verdict?.Rule ?? Entry.Rule;
}
