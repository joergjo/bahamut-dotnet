using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;

namespace Bahamut.Agents.Core;

/// <summary>
/// Wraps an <see cref="IAgent{TState}"/> as an event component: keeps its state, filters its
/// subscriptions, honours its kill-switch ("kill" stops output, "resume" starts again), attaches
/// rationales and numbers its output events ("safety-risk-0001"). While switched on it publishes a
/// <see cref="Heartbeat"/> on every clock tick (increment 20). A person's site-wide switch (<c>human.command</c>
/// <c>agents-off</c> from a people's source, increment 21) silences it like its own kill switch until <c>agents-on</c>; the two
/// are kept apart, so an agent switched off on its own stays off after <c>agents-on</c>. An agent that subscribes to its own
/// kill-switch subject or to <c>human.command</c> sees the event that switches it back on from off (increment 37: Fleet Dispatch takes
/// back the trucks it gave up); it never sees one while it is off. The live
/// <see cref="AgentHost{TState}"/> and the demo kernel both use it, so they behave identically.
/// </summary>
public sealed class AgentComponent<TState>(IAgent<TState> agent, IRationaleProvider rationale, TextWriter? log = null) : IEventComponent
{
    private readonly string killSwitch = Subjects.KillSwitch(agent.Name);
    private TState state = agent.InitialState;
    private bool killed;
    private bool allOff;
    private int sequence;

    public string Name => agent.Name;

    /// <summary>Silent: its own kill switch is engaged, or a person switched all agents off.</summary>
    public bool IsKilled => killed || allOff;

    public async Task<IReadOnlyList<BusEvent>> HandleAsync(BusEvent evt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(evt);

        var wasOff = IsKilled;
        if (evt.Subject == killSwitch)
        {
            killed = evt.Read<ControlCommand>().SwitchesOff;
            log?.WriteLine($"[{agent.Name}] kill-switch {(killed ? "ENGAGED" : "released")} at {evt.SimTime}");
            if (IsKilled || !wasOff || !SubjectMatcher.MatchesAny(agent.Subscriptions, evt.Subject))
            {
                return [];
            }
        }
        else if (HumanCommand.FromPerson(evt) is { Kind: HumanCommand.AgentsOff or HumanCommand.AgentsOn } command)
        {
            allOff = command.Kind == HumanCommand.AgentsOff;
            log?.WriteLine($"[{agent.Name}] all agents {(allOff ? "switched OFF" : "switched on")} at {evt.SimTime}");
            if (IsKilled || !wasOff || !SubjectMatcher.MatchesAny(agent.Subscriptions, evt.Subject))
            {
                return [];
            }
        }

        if (IsKilled)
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
