using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Scenario;

namespace Bahamut.Simulator;

/// <summary>
/// Plays a compiled scenario onto the bus. Pacing is the only thing that depends on real time;
/// event content and order come entirely from the scenario.
/// </summary>
public sealed class SimulationRunner(
    IEventBus bus,
    TextWriter log,
    Func<string, Task>? onPause = null,
    Func<BusEvent, CancellationToken, Task>? onPublished = null)
{
    public async Task RunAsync(IReadOnlyList<ScheduledItem> items, double timeScale, bool fast, CancellationToken cancellationToken)
    {
        long? previous = null;
        foreach (var item in items)
        {
            if (!fast && previous is { } prev && item.SimTimeMs > prev && timeScale > 0)
            {
                var wait = TimeSpan.FromMilliseconds((item.SimTimeMs - prev) / timeScale);
                await Task.Delay(wait, cancellationToken);
            }

            previous = item.SimTimeMs;

            if (item.IsPause)
            {
                log.WriteLine($"  {Contracts.SimClock.Format(item.SimTimeMs)}  || {item.PauseNote}");
                if (onPause is not null)
                {
                    await onPause(item.PauseNote ?? "");
                }

                continue;
            }

            var evt = item.Event!;
            await bus.PublishAsync(evt, cancellationToken);
            log.WriteLine($"  {evt.SimTime}  -> {evt.Subject,-34} {evt.Payload.GetRawText()}");
            if (onPublished is not null)
            {
                await onPublished(evt, cancellationToken);
            }
        }
    }
}
