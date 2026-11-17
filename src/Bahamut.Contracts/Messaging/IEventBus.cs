namespace Bahamut.Contracts.Messaging;

public interface IEventBus : IAsyncDisposable
{
    Task PublishAsync(BusEvent evt, CancellationToken cancellationToken = default);

    /// <summary>
    /// Subscribes to a NATS-style subject pattern ("*" = one token, ">" = rest).
    /// Use one subscription per component to keep the event order deterministic.
    /// </summary>
    IAsyncEnumerable<BusEvent> SubscribeAsync(string subjectPattern, CancellationToken cancellationToken = default);
}
