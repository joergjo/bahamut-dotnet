using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;

namespace Bahamut.Agents.Core;

/// <summary>
/// Runs an agent's decision function over a recorded event sequence without a bus or LLM.
/// Used for tests and to prove that a replay yields the same recommendations.
/// </summary>
public static class AgentReplay
{
    public static IReadOnlyList<AgentOutput> Run<TState>(IAgent<TState> agent, IEnumerable<BusEvent> events)
    {
        var state = agent.InitialState;
        var outputs = new List<AgentOutput>();

        foreach (var evt in events)
        {
            if (!SubjectMatcher.MatchesAny(agent.Subscriptions, evt.Subject))
            {
                continue;
            }

            var step = agent.Decide(state, evt);
            state = step.State;
            outputs.AddRange(step.Outputs);
        }

        return outputs;
    }
}
