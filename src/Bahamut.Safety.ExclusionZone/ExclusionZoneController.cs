using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;

namespace Bahamut.Safety.ExclusionZone;

/// <summary>
/// Event component around <see cref="ExclusionZoneRules"/>: keeps the state and numbers its output
/// events ("exclusion-zone-0001"), stamped with the triggering event's simulated time.
/// </summary>
public sealed class ExclusionZoneController : IEventComponent
{
    public const string ComponentName = "exclusion-zone";

    private ExclusionZoneState state = ExclusionZoneState.Initial;
    private int sequence;

    public string Name => ComponentName;

    public ExclusionZoneState State => state;

    public Task<IReadOnlyList<BusEvent>> HandleAsync(BusEvent evt, CancellationToken cancellationToken)
    {
        var (next, outputs) = ExclusionZoneRules.Apply(state, evt);
        state = next;
        IReadOnlyList<BusEvent> published =
        [
            .. outputs.Select(o => BusEvent.Create($"{ComponentName}-{++sequence:D4}", o.Subject, evt.SimTimeMs, ComponentName, o.Payload)),
        ];
        return Task.FromResult(published);
    }
}
