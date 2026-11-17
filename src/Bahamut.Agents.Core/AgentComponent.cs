using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;

namespace Bahamut.Agents.Core;

/// <summary>
/// Wraps an <see cref="IAgent{TState}"/> as an event component: keeps its state, filters its
/// subscriptions, honours its kill-switch ("kill" stops output, "resume" starts again), attaches
/// rationales and numbers its output events ("safety-risk-0001"). The live
/// <see cref="AgentHost{TState}"/> and the demo kernel both use it, so they behave identically.
/// </summary>
public sealed class AgentComponent<TState>(IAgent<TState> agent, IRationaleProvider rationale, TextWriter? log = null) : IEventComponent
{
    private readonly string killSwitch = Subjects.KillSwitch(agent.Name);
    private TState state = agent.InitialState;
    private bool killed;
    private int sequence;

    public string Name => agent.Name;

    public bool IsKilled => killed;

    public async Task<IReadOnlyList<BusEvent>> HandleAsync(BusEvent evt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(evt);

        if (evt.Subject == killSwitch)
        {
            killed = evt.Read<ControlCommand>().Action != "resume";
            log?.WriteLine($"[{agent.Name}] kill-switch {(killed ? "ENGAGED" : "released")} at {evt.SimTime}");
            return [];
        }

        if (killed || !SubjectMatcher.MatchesAny(agent.Subscriptions, evt.Subject))
        {
            return [];
        }

        var step = agent.Decide(state, evt);
        state = step.State;

        var published = new List<BusEvent>(step.Outputs.Count);
        foreach (var output in step.Outputs)
        {
            var payload = output.Payload;
            if (output.Rationale is { } request && output.AttachRationale is { } attach)
            {
                payload = attach(await rationale.GetAsync(request, cancellationToken));
            }

            published.Add(BusEvent.Create($"{agent.Name}-{++sequence:D4}", output.Subject, evt.SimTimeMs, agent.Name, payload));
        }

        return published;
    }
}
