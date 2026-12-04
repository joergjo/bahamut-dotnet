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

    /// <summary>
    /// True if <paramref name="output"/>, which the last <see cref="HandleAsync"/> returned for <paramref name="trigger"/>,
    /// follows from the trigger; false if it only follows from time passing, which the component catches up on with whatever
    /// event arrives (the fleet simulator's haul cycle). Only an output that follows from its trigger inherits the trigger's
    /// cause (<see cref="Causes.Stamp"/>, increment 30a).
    /// </summary>
    bool Follows(BusEvent trigger, BusEvent output) => true;
}
