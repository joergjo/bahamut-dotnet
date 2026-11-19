namespace Bahamut.Presentation;

/// <summary>
/// The control room's "Needs a person" list (increment 18b): the open inbox items, the one the simulator waits for at a
/// gate first, then newest first (the latest recommendation is what the audience just saw happen).
/// </summary>
public static class NeedsAPerson
{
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
        return [.. inbox.Open.OrderByDescending(i => i.Id == awaited).ThenByDescending(i => i.SimTimeMs)];
    }
}
