namespace Bahamut.Presentation;

/// <summary>The evidence chain of a feed entry: what the inbox's "Ask" shows in the feed.</summary>
public static class FeedFocus
{
    /// <summary>
    /// The ids of every entry <paramref name="focusId"/> names as evidence, and what those name in turn,
    /// as far as the feed holds them. The focused id itself is not included.
    /// </summary>
    public static IReadOnlySet<string> ChainOf(IReadOnlyList<FeedEntry> entries, string focusId)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(focusId);
        var byId = entries.GroupBy(e => e.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
        var chain = new HashSet<string>(StringComparer.Ordinal);
        var next = new Queue<string>([focusId]);
        while (next.TryDequeue(out var id))
        {
            if (!byId.TryGetValue(id, out var entry))
            {
                continue;
            }

            foreach (var evidence in entry.Evidence.Where(e => e != focusId && chain.Add(e)))
            {
                next.Enqueue(evidence);
            }
        }

        return chain;
    }
}
