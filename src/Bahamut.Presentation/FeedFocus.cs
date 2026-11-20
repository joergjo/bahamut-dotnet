namespace Bahamut.Presentation;

/// <summary>The evidence chain of a feed entry: what the inbox's "Ask" shows in the feed.</summary>
public static class FeedFocus
{
    /// <summary>
    /// The ids of every entry <paramref name="focusId"/> names as evidence, and what those name in turn,
    /// as far as the feed holds them. The focused id itself is not included. A person's decision names the recommendation or
    /// proposal it decided (increment 27), so its chain is that item and the item's own evidence.
    /// </summary>
    public static IReadOnlySet<string> ChainOf(IReadOnlyList<FeedEntry> entries, string focusId)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(focusId);
        var byId = entries.GroupBy(e => e.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
        var items = entries.Where(e => e.ItemId is not null).GroupBy(e => e.ItemId!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last().Id, StringComparer.Ordinal);
        var chain = new HashSet<string>(StringComparer.Ordinal);
        var next = new Queue<string>([focusId]);
        while (next.TryDequeue(out var id))
        {
            if (!byId.TryGetValue(id, out var entry))
            {
                continue;
            }

            IEnumerable<string> named = entry.Decides is { } decided && items.TryGetValue(decided, out var item) ? [.. entry.Evidence, item] : entry.Evidence;
            foreach (var evidence in named.Where(e => e != focusId && chain.Add(e)))
            {
                next.Enqueue(evidence);
            }
        }

        return chain;
    }
}
