using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Scenario;

namespace Bahamut.Simulator;

/// <summary>
/// Runs the <see cref="FleetSimulator"/> inside the live simulator. Script events are fed in-process
/// right after they are published; events from other components (approved commands, halts, agent
/// output for the clock) arrive through one bus subscription. A lock keeps the fleet single-threaded.
/// </summary>
public sealed class LiveFleet(FleetSimulator fleet, IEventBus bus, TextWriter log)
{
    private readonly SemaphoreSlim gate = new(1, 1);

    public async Task FeedAsync(BusEvent evt, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            foreach (var output in await fleet.HandleAsync(evt, cancellationToken))
            {
                await bus.PublishAsync(output, cancellationToken);
                log.WriteLine($"  {output.SimTime}  -> {output.Subject,-34} {output.Payload.GetRawText()}");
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
            if (evt.Source is not (ScenarioCompiler.Source or FleetSimulator.ComponentName))
            {
                await FeedAsync(evt, cancellationToken);
            }
        }
    }
}
