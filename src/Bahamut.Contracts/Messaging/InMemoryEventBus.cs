using System.Threading.Channels;

namespace Bahamut.Contracts.Messaging;

/// <summary>
/// In-process bus for tests and offline runs. Subscriptions are registered immediately when
/// <see cref="SubscribeAsync"/> is called, so nothing published afterwards is missed.
/// </summary>
public sealed class InMemoryEventBus : IEventBus
{
    private readonly Lock _gate = new();
    private readonly List<Subscription> _subscriptions = [];
    private readonly List<BusEvent> _log = [];

    /// <summary>Everything ever published, in order (the in-memory audit trail).</summary>
    public IReadOnlyList<BusEvent> Log
    {
        get
        {
            lock (_gate)
            {
                return [.. _log];
            }
        }
    }

    public int SubscriberCount
    {
        get
        {
            lock (_gate)
            {
                return _subscriptions.Count;
            }
        }
    }

    public Task PublishAsync(BusEvent evt, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            _log.Add(evt);
            foreach (var sub in _subscriptions)
            {
                if (SubjectMatcher.Matches(sub.Pattern, evt.Subject))
                {
                    sub.Channel.Writer.TryWrite(evt);
                }
            }
        }

        return Task.CompletedTask;
    }

    public IAsyncEnumerable<BusEvent> SubscribeAsync(string subjectPattern, CancellationToken cancellationToken = default)
    {
        var sub = new Subscription(subjectPattern, Channel.CreateUnbounded<BusEvent>());
        lock (_gate)
        {
            _subscriptions.Add(sub);
        }

        cancellationToken.Register(() =>
        {
            lock (_gate)
            {
                _subscriptions.Remove(sub);
            }

            sub.Channel.Writer.TryComplete();
        });

        return sub.Channel.Reader.ReadAllAsync(cancellationToken);
    }

    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            foreach (var sub in _subscriptions)
            {
                sub.Channel.Writer.TryComplete();
            }

            _subscriptions.Clear();
        }

        return ValueTask.CompletedTask;
    }

    private sealed record Subscription(string Pattern, Channel<BusEvent> Channel);
}
