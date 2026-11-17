namespace Bahamut.Contracts.Messaging;

/// <summary>
/// Anything that reacts to bus events: agents (via <c>AgentComponent</c>) and, later, the
/// deterministic safety layer. It sees every event in delivery order and returns the events it
/// publishes in response, all stamped with the triggering event's simulated time.
/// </summary>
public interface IEventComponent
{
    string Name { get; }

    Task<IReadOnlyList<BusEvent>> HandleAsync(BusEvent evt, CancellationToken cancellationToken);
}
