using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Scenario;

namespace Bahamut.Demo.Kernel;

/// <summary>
/// Runs a compiled scenario and all components synchronously in one process. Rules:
/// <list type="number">
/// <item>Scenario events enter one at a time, in script order; presenter pauses are skipped.</item>
/// <item>Each event goes to every component in registration order (safety layer before agents).</item>
/// <item>Their outputs join a FIFO queue, which is drained completely before the next scenario event,
/// just as live agents react before the next sensor reading arrives.</item>
/// </list>
/// The result is the full event log in processing order: the basis of the golden-log test. Clock ticks
/// (<c>sim.tick</c>, <see cref="ClockTicks"/>) are processed like any scenario event but not logged: they
/// carry nothing but the time, and what they cause (a truck arriving, a lock released) is logged. The same goes for the
/// heartbeats they trigger (increment 20): their absence is what matters, and what it causes (a fail-safe stop, an E4
/// rejection) is logged.
/// <para>The bus permissions hold here too (increment 29, <see cref="BusPermissions"/>): an output on a subject its component's
/// process may not publish stops the run, as NATS refuses it live. Scheduled events are not checked: tests feed forged ones on
/// purpose, to show that the components ignore what does not come from the right source.</para>
/// </summary>
public sealed class DemoKernel
{
    /// <summary>Upper bound of events triggered by one scenario event; guards against feedback loops.</summary>
    public const int MaxEventsPerScenarioEvent = 1_000;

    private readonly IReadOnlyList<IEventComponent> components;

    public DemoKernel(IEnumerable<IEventComponent> components)
    {
        ArgumentNullException.ThrowIfNull(components);
        this.components = [.. components];
        var duplicate = this.components.GroupBy(c => c.Name, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw new ArgumentException($"Component '{duplicate.Key}' is registered twice.", nameof(components));
        }
    }

    public IReadOnlyList<string> ComponentNames => [.. components.Select(c => c.Name)];

    public async Task<IReadOnlyList<BusEvent>> RunAsync(IEnumerable<ScheduledItem> items, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        var log = new List<BusEvent>();
        var queue = new Queue<BusEvent>();

        foreach (var item in items)
        {
            if (item.IsPause || item.IsCaption)
            {
                continue;
            }

            queue.Enqueue(item.Event!);
            var processed = 0;
            while (queue.TryDequeue(out var evt))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (++processed > MaxEventsPerScenarioEvent)
                {
                    throw new InvalidOperationException(
                        $"Scenario event {item.Event!.Id} triggered more than {MaxEventsPerScenarioEvent} events; components are feeding each other in a loop.");
                }

                if (evt.Subject != Subjects.SimTick && !Subjects.IsHeartbeat(evt.Subject))
                {
                    log.Add(evt);
                }

                foreach (var component in components)
                {
                    foreach (var answer in await component.HandleAsync(evt, cancellationToken))
                    {
                        var output = Causes.Stamp(component, evt, answer);
                        if (BusPermissions.ForSource(component.Name) is { } process && !process.MayPublish(output.Subject))
                        {
                            throw new InvalidOperationException(
                                $"{component.Name} published {output.Id} on {output.Subject}, which its process ({process.Process}) may not publish (BusPermissions).");
                        }

                        if (output.SimTimeMs != evt.SimTimeMs)
                        {
                            throw new InvalidOperationException(
                                $"{component.Name} answered {evt.Id} at {evt.SimTime} with {output.Id} at {output.SimTime}; outputs must carry the triggering event's simulated time.");
                        }

                        queue.Enqueue(output);
                    }
                }
            }
        }

        return log;
    }
}
