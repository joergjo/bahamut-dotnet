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
/// which receives the same messages in publish order.
/// </summary>
public sealed class NatsEventBus : IEventBus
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

    public ValueTask DisposeAsync() => _connection.DisposeAsync();
}
