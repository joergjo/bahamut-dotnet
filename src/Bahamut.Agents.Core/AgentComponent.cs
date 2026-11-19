using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;

namespace Bahamut.Agents.Core;

/// <summary>
/// Wraps an <see cref="IAgent{TState}"/> as an event component: keeps its state, filters its
/// subscriptions, honours its kill-switch ("kill" stops output, "resume" starts again), attaches
/// rationales and numbers its output events ("safety-risk-0001"). While switched on it publishes a
/// <see cref="Heartbeat"/> on every clock tick (increment 20). The live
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
            killed = evt.Read<ControlCommand>().SwitchesOff;
            log?.WriteLine($"[{agent.Name}] kill-switch {(killed ? "ENGAGED" : "released")} at {evt.SimTime}");
            return [];
        }

        if (killed)
        {
            return [];
        }

        // A sign of life on every clock tick while switched on (increment 20); not an agent output, so it has its own ids.
        var published = new List<BusEvent>();
        if (evt.Subject == Subjects.SimTick)
        {
            published.Add(Heartbeat.At(agent.Name, evt.SimTimeMs));
        }

        if (!SubjectMatcher.MatchesAny(agent.Subscriptions, evt.Subject))
        {
            return published;
        }

        var step = agent.Decide(state, evt);
        state = step.State;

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
