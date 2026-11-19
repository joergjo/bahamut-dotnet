using Bahamut.Contracts;

namespace Bahamut.Presentation;

/// <summary>
/// The control room's "Needs a person" list (increment 18b): the open inbox items, the one the simulator waits for at a
/// gate first, then newest first (the latest recommendation is what the audience just saw happen).
/// <para>A maintenance window that starts more than <see cref="LaterThresholdMs"/> after the simulator's time is not
/// listed there but under <see cref="Later"/> (increment 18e): nothing needs deciding now. It is still a proposal for a
/// person; only its place on screen changes.</para>
/// </summary>
public static class NeedsAPerson
{
    /// <summary>How far ahead a maintenance window may start and still need a person now (simulated time).</summary>
    public static readonly long LaterThresholdMs = SimClock.Minutes(60);

    /// <summary>
    /// The open item is a maintenance window that starts later than <see cref="LaterThresholdMs"/> ahead of the latest
    /// simulated time, and the simulator does not wait for it.
    /// </summary>
    public static bool IsLater(InboxSnapshot inbox, InboxItem item)
    {
        ArgumentNullException.ThrowIfNull(inbox);
        ArgumentNullException.ThrowIfNull(item);
        return item is { Kind: InboxItemKind.MaintenanceWindow, StartsAtSimTimeMs: { } start } &&
               start - (inbox.LatestSimTimeMs ?? item.SimTimeMs) > LaterThresholdMs &&
               item.Id != AwaitedItem(inbox);
    }

    /// <summary>Open items that can wait (see <see cref="IsLater"/>), soonest first.</summary>
    public static IReadOnlyList<InboxItem> Later(InboxSnapshot inbox)
    {
        ArgumentNullException.ThrowIfNull(inbox);
        return [.. inbox.Open.Where(i => IsLater(inbox, i)).OrderBy(i => i.StartsAtSimTimeMs)];
    }

    /// <summary>The open item the simulator waits for at a gate, or null (no gate, or the gate names no open item).</summary>
    public static string? AwaitedItem(InboxSnapshot inbox)
    {
        ArgumentNullException.ThrowIfNull(inbox);
        return inbox.Gate?.WaitingFor is { } id && inbox.Open.Any(i => i.Id == id) ? id : null;
    }

    /// <summary>The open items in the order the control room lists them.</summary>
    public static IReadOnlyList<InboxItem> Items(InboxSnapshot inbox)
    {
        ArgumentNullException.ThrowIfNull(inbox);
        var awaited = AwaitedItem(inbox);
        return [.. inbox.Open.Where(i => !IsLater(inbox, i)).OrderByDescending(i => i.Id == awaited).ThenByDescending(i => i.SimTimeMs)];
    }
}
