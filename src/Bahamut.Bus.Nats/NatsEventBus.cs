using System.Runtime.CompilerServices;
using System.Text.Json;
using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;

namespace Bahamut.Bus.Nats;

/// <summary>
/// NATS JetStream bus. Every event is published into one of two streams (file storage, increment 31,
/// <see cref="AuditStreams"/>): <see cref="StreamName"/>, the audit trail, and <see cref="WorkerDataStreamName"/>, worker data
/// with a short retention. Together they are the source for replays. Live consumers use a plain core subscription,
/// which receives the same messages in publish order. The web UI reads the streams back for an incident report (increment
/// 30a, <see cref="IEventRecord"/>) with an ordered consumer, which only it may create (<see cref="BusPermissions.StreamRead"/>).
/// </summary>
public sealed class NatsEventBus : IEventBus, IEventRecord
{
    public const string StreamName = AuditStreams.OperationsName;
    public const string WorkerDataStreamName = AuditStreams.WorkerDataName;

    private readonly NatsConnection _connection;
    private readonly NatsJSContext _jetStream;

    private NatsEventBus(NatsConnection connection)
    {
        _connection = connection;
        _jetStream = new NatsJSContext(connection);
    }

    /// <summary>
    /// Connects as the bus user <paramref name="user"/> (increment 29, <see cref="BusPermissions"/>): NATS lets the process publish
    /// only its own subjects. It signs in with the user's demo password.
    /// </summary>
    public static async Task<NatsEventBus> ConnectAsync(string url, string user, CancellationToken cancellationToken = default)
    {
        BusPermissions.For(user);
        var connection = new NatsConnection(new NatsOpts
        {
            Url = url,
            Name = $"bahamut-{user}",
            AuthOpts = new NatsAuthOpts { Username = user, Password = BusPermissions.DemoPassword(user) },
        });
        await connection.ConnectAsync();

        var bus = new NatsEventBus(connection);
        foreach (var stream in AuditStreams.All)
        {
            await bus._jetStream.CreateOrUpdateStreamAsync(Config(stream), cancellationToken);
        }

        return bus;
    }

    /// <summary>The JetStream configuration of <paramref name="stream"/>: its subjects, file storage and its retention.</summary>
    public static StreamConfig Config(AuditStream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return new StreamConfig(stream.Name, [.. stream.Subjects])
        {
            Storage = StreamConfigStorage.File,
            MaxAge = stream.MaxAge,
            Description = stream.Purpose,
        };
    }

    public async Task PublishAsync(BusEvent evt, CancellationToken cancellationToken = default)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(evt, BahamutJson.Options);
        var ack = await _jetStream.PublishAsync(evt.Subject, data, cancellationToken: cancellationToken);
        ack.EnsureSuccess();
    }

    public async IAsyncEnumerable<BusEvent> SubscribeAsync(
        string subjectPattern,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var msg in _connection.SubscribeAsync<byte[]>(subjectPattern, cancellationToken: cancellationToken))
        {
            if (msg.Data is not { Length: > 0 } data)
            {
                continue;
            }

            var evt = JsonSerializer.Deserialize<BusEvent>(data, BahamutJson.Options);
            if (evt is not null)
            {
                yield return evt;
            }
        }
    }

    public async Task<IReadOnlyList<RecordedEvent>> ReadAsync(AuditStream stream, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var info = await _jetStream.GetStreamAsync(stream.Name, cancellationToken: cancellationToken);
        if (info.Info.State.Messages == 0)
        {
            return [];
        }

        // An ordered consumer reads the whole stream once, in order, with no acks; it stops when it has caught up (messages
        // published while it reads may or may not be included).
        var consumer = await _jetStream.CreateOrderedConsumerAsync(stream.Name, cancellationToken: cancellationToken);
        var events = new List<RecordedEvent>();
        await foreach (var msg in consumer.ConsumeAsync<byte[]>(cancellationToken: cancellationToken))
        {
            if (msg.Data is { Length: > 0 } data && JsonSerializer.Deserialize<BusEvent>(data, BahamutJson.Options) is { } evt)
            {
                events.Add(new RecordedEvent(evt, msg.Metadata?.Timestamp ?? DateTimeOffset.MinValue));
            }

            if (msg.Metadata is not { NumPending: > 0 })
            {
                break;
            }
        }

        return events;
    }

    public ValueTask DisposeAsync() => _connection.DisposeAsync();
}
