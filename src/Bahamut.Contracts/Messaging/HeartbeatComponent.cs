namespace Bahamut.Contracts.Messaging;

/// <summary>
/// Publishes a <see cref="Heartbeat"/> under its name on every clock tick (increment 20). The safety host runs one as
/// <see cref="Heartbeat.SafetyLayer"/> next to its components, the kernel registers the same one in the safety group, so the
/// fleet simulator sees the same heartbeats in both. It reacts to nothing else.
/// </summary>
public sealed class HeartbeatComponent(string name) : IEventComponent
{
    public string Name => name;

    public Task<IReadOnlyList<BusEvent>> HandleAsync(BusEvent evt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(evt);
        IReadOnlyList<BusEvent> published = evt.Subject == Subjects.SimTick ? [Heartbeat.At(name, evt.SimTimeMs)] : [];
        return Task.FromResult(published);
    }
}
