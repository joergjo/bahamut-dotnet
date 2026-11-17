using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;

namespace Bahamut.Safety.Envelope;

/// <summary>
/// Event component around <see cref="EnvelopeRules"/>: keeps the state and numbers its output events
/// ("safety-envelope-0001"), stamped with the proposal's simulated time.
/// </summary>
public sealed class SafetyEnvelope : IEventComponent
{
    public const string ComponentName = "safety-envelope";

    private EnvelopeState state = EnvelopeState.Initial;
    private int sequence;

    public string Name => ComponentName;

    public EnvelopeState State => state;

    public Task<IReadOnlyList<BusEvent>> HandleAsync(BusEvent evt, CancellationToken cancellationToken)
    {
        var (next, outputs) = EnvelopeRules.Apply(state, evt);
        state = next;
        IReadOnlyList<BusEvent> published =
        [
            .. outputs.Select(o => BusEvent.Create($"{ComponentName}-{++sequence:D4}", o.Subject, evt.SimTimeMs, ComponentName, o.Payload)),
        ];
        return Task.FromResult(published);
    }
}
