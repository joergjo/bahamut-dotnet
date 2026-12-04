using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Scenario;

namespace Bahamut.Simulator;

/// <summary>
/// Runs the simulated world (fleet, crews) inside the live simulator. Script events are fed in-process
/// right after they are published; events from other components (approved commands, halts, decisions,
/// recommendations) arrive through one bus subscription. A lock keeps the world single-threaded, and
/// each event goes to the components in order, as in the kernel.
/// </summary>
public sealed class LiveWorld(IReadOnlyList<IEventComponent> components, IEventBus bus, TextWriter log)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly HashSet<string> own = [ScenarioCompiler.Source, .. components.Select(c => c.Name)];

    public async Task FeedAsync(BusEvent evt, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var queue = new Queue<BusEvent>([evt]);
            while (queue.TryDequeue(out var next))
            {
                foreach (var component in components)
                {
                    foreach (var answer in await component.HandleAsync(next, cancellationToken))
                    {
                        var output = Causes.Stamp(component, next, answer);
                        await bus.PublishAsync(output, cancellationToken);
                        log.WriteLine($"  {output.SimTime}  -> {output.Subject,-34} {output.Payload.GetRawText()}");

                        // World output is also news for the other world components (e.g. a crew move).
                        queue.Enqueue(output);
                    }
                }
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task ListenAsync(CancellationToken cancellationToken)
    {
        await foreach (var evt in bus.SubscribeAsync(Subjects.All, cancellationToken))
        {
            if (!own.Contains(evt.Source))
            {
                await FeedAsync(evt, cancellationToken);
            }
        }
    }
}
