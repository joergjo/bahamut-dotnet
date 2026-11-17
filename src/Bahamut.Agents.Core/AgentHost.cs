using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;

namespace Bahamut.Agents.Core;

/// <summary>
/// Runs an agent against the bus. Uses a single subscription on <see cref="Subjects.All"/> and filters
/// locally, so the agent sees events in exactly the order the bus delivered them.
/// Honours its kill-switch: "kill" stops publishing, "resume" starts again.
/// </summary>
public sealed class AgentHost<TState>(
    IAgent<TState> agent,
    IEventBus bus,
    IRationaleProvider rationale,
    TextWriter log)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var state = agent.InitialState;
        var killSwitch = Subjects.KillSwitch(agent.Name);
        var killed = false;
        var sequence = 0;

        log.WriteLine($"[{agent.Name} {agent.Version}] listening on {string.Join(", ", agent.Subscriptions)}");

        await foreach (var evt in bus.SubscribeAsync(Subjects.All, cancellationToken))
        {
            if (evt.Subject == killSwitch)
            {
                killed = evt.Read<ControlCommand>().Action != "resume";
                log.WriteLine($"[{agent.Name}] kill-switch {(killed ? "ENGAGED" : "released")} at {evt.SimTime}");
                continue;
            }

            if (killed || !SubjectMatcher.MatchesAny(agent.Subscriptions, evt.Subject))
            {
                continue;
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

                var outEvent = BusEvent.Create($"{agent.Name}-{++sequence:D4}", output.Subject, evt.SimTimeMs, agent.Name, payload);
                await bus.PublishAsync(outEvent, cancellationToken);
                log.WriteLine($"[{agent.Name}] {outEvent.SimTime} -> {outEvent.Subject} ({outEvent.Id})");
            }
        }
    }
}
