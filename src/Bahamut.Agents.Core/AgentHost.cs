using Bahamut.Contracts.Messaging;

namespace Bahamut.Agents.Core;

/// <summary>
/// Runs an agent against the bus through <see cref="ComponentHost"/>. Decision, kill-switch and
/// rationale handling live in <see cref="AgentComponent{TState}"/>, shared with the demo kernel.
/// </summary>
public sealed class AgentHost<TState>(
    IAgent<TState> agent,
    IEventBus bus,
    IRationaleProvider rationale,
    TextWriter log)
{
    public Task RunAsync(CancellationToken cancellationToken)
    {
        log.WriteLine($"[{agent.Name} {agent.Version}] listening on {string.Join(", ", agent.Subscriptions)}");
        // A fresh component per scenario run: initial state, kill switch released (decision 0009).
        return new ComponentHost(() => new AgentComponent<TState>(agent, rationale, log), bus, log).RunAsync(cancellationToken);
    }
}
