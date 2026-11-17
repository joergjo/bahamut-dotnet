namespace Bahamut.Contracts.Messaging;

/// <summary>
/// Runs an <see cref="IEventComponent"/> against a bus: one subscription on <see cref="Subjects.All"/>,
/// events handled strictly in delivery order, outputs published as they come.
/// </summary>
public sealed class ComponentHost(IEventComponent component, IEventBus bus, TextWriter log)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await foreach (var evt in bus.SubscribeAsync(Subjects.All, cancellationToken))
        {
            foreach (var output in await component.HandleAsync(evt, cancellationToken))
            {
                await bus.PublishAsync(output, cancellationToken);
                log.WriteLine($"[{component.Name}] {output.SimTime} -> {output.Subject} ({output.Id})");
            }
        }
    }
}
