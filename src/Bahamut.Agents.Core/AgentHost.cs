using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;

namespace Bahamut.Agents.Core;

/// <summary>
/// Runs an agent against the bus. Uses a single subscription on <see cref="Subjects.All"/> and filters
/// locally, so the agent sees events in exactly the order the bus delivered them. Decision, kill-switch
/// and rationale handling live in <see cref="AgentComponent{TState}"/>, shared with the demo kernel.
/// </summary>
public sealed class AgentHost<TState>(
    IAgent<TState> agent,
    IEventBus bus,
    IRationaleProvider rationale,
    TextWriter log)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var component = new AgentComponent<TState>(agent, rationale, log);
        log.WriteLine($"[{agent.Name} {agent.Version}] listening on {string.Join(", ", agent.Subscriptions)}");

        await foreach (var evt in bus.SubscribeAsync(Subjects.All, cancellationToken))
        {
            foreach (var outEvent in await component.HandleAsync(evt, cancellationToken))
            {
                await bus.PublishAsync(outEvent, cancellationToken);
                log.WriteLine($"[{agent.Name}] {outEvent.SimTime} -> {outEvent.Subject} ({outEvent.Id})");
            }
        }
    }
}
