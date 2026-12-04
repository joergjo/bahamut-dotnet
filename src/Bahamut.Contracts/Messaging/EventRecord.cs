namespace Bahamut.Contracts.Messaging;

/// <summary>An event as a stream keeps it (increment 30a): the event and when the server stored it.</summary>
public sealed record RecordedEvent(BusEvent Event, DateTimeOffset StoredAt);

/// <summary>
/// Reads what the bus has kept (increment 30a, the incident report): every event one of <see cref="AuditStreams.All"/> holds,
/// oldest first. The NATS bus reads its JetStream streams; the in-memory bus its own log. Only the web UI reads the record,
/// for a person; no component does.
/// </summary>
public interface IEventRecord
{
    /// <summary>Everything <paramref name="stream"/> holds now, oldest first; empty if it holds nothing.</summary>
    Task<IReadOnlyList<RecordedEvent>> ReadAsync(AuditStream stream, CancellationToken cancellationToken);
}

/// <summary>
/// The latest scenario run as the record keeps it (increment 30a): both streams merged in the order the server stored them,
/// from the run's first event (<see cref="ScenarioRun.Starts"/>) on. The streams keep every run there has been, with ids that
/// repeat from run to run, so a report about this run must not read the ones before it. The first event may be in either
/// stream: the main scenario starts with a crew's position, which is worker data.
/// </summary>
/// <param name="Events">The run's events, oldest first; empty if the record holds no run.</param>
/// <param name="StartedAt">When the server stored the run's first event; null if the record holds no run.</param>
public sealed record RunRecord(IReadOnlyList<BusEvent> Events, DateTimeOffset? StartedAt)
{
    public static RunRecord Empty { get; } = new([], null);

    /// <summary>The latest run in <paramref name="operations"/> (the audit trail) and <paramref name="workerData"/>.</summary>
    public static RunRecord Latest(IReadOnlyList<RecordedEvent> operations, IReadOnlyList<RecordedEvent> workerData)
    {
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentNullException.ThrowIfNull(workerData);
        List<RecordedEvent> merged =
        [
            .. operations.Select((e, i) => (e, Stream: 0, i))
                .Concat(workerData.Select((e, i) => (e, Stream: 1, i)))
                .OrderBy(x => x.e.StoredAt).ThenBy(x => x.Stream).ThenBy(x => x.i)
                .Select(x => x.e),
        ];
        var start = merged.FindLastIndex(e => ScenarioRun.Starts(e.Event));
        if (start < 0)
        {
            return Empty;
        }

        // Across the two streams the stored time is the only order; what was stored at the same instant as the first event
        // belongs to the run, whichever stream it is in.
        var startedAt = merged[start].StoredAt;
        while (start > 0 && merged[start - 1].StoredAt == startedAt)
        {
            start--;
        }

        return new RunRecord([.. merged.Skip(start).Select(e => e.Event)], startedAt);
    }

    /// <summary>
    /// True if the worker-data stream may no longer hold this run's worker data at <paramref name="now"/>: the run started longer
    /// ago than the stream keeps anything (<see cref="AuditStreams.WorkerData"/>, POPIA).
    /// </summary>
    public bool WorkerDataAgedOut(DateTimeOffset now) => StartedAt is { } started && now - started > AuditStreams.WorkerData.MaxAge;

    /// <summary>Reads both streams from <paramref name="record"/> and returns the latest run.</summary>
    public static async Task<RunRecord> ReadLatestAsync(IEventRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        var operations = await record.ReadAsync(AuditStreams.Operations, cancellationToken);
        var workerData = await record.ReadAsync(AuditStreams.WorkerData, cancellationToken);
        return Latest(operations, workerData);
    }
}
