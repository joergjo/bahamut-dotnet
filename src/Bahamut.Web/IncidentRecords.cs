using Bahamut.Contracts.Messaging;

namespace Bahamut.Web;

/// <summary>The latest run as the record keeps it, and when it was read.</summary>
/// <param name="WorkerDataAgedOut">The run is older than the worker-data stream keeps anything (<see cref="RunRecord.WorkerDataAgedOut"/>).</param>
public sealed record RecordRead(RunRecord Run, DateTimeOffset ReadAt, bool WorkerDataAgedOut);

/// <summary>
/// Reads the run back from the record for the incident report (increment 30a): a connection of its own as the web's bus user,
/// both streams, then closed. Not the feed the screen shows: the report is what the record holds. Null if the bus cannot be
/// reached within <see cref="Timeout"/>.
/// </summary>
public sealed class IncidentRecords(Func<CancellationToken, Task<IEventBus>> connect, TimeProvider time, ILogger<IncidentRecords> logger)
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public async Task<RecordRead?> ReadAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        try
        {
            await using var bus = await connect(timeout.Token);
            if (bus is not IEventRecord record)
            {
                logger.LogWarning("The bus keeps no record; no incident report");
                return null;
            }

            var run = await RunRecord.ReadLatestAsync(record, timeout.Token);
            var now = time.GetUtcNow();
            return new RecordRead(run, now, run.WorkerDataAgedOut(now));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Could not read the record ({Message})", ex.Message);
            return null;
        }
    }
}
