using Bahamut.Contracts;
using Bahamut.Presentation;

namespace Bahamut.Web;

/// <summary>
/// Background service that paces the control room's views (increment 18e): bus events go through a <see cref="RevealQueue"/>
/// into the shared <see cref="Feed"/> and <see cref="MineMap"/>, so the events of a busy simulated moment appear one step
/// at a time on every page. The inbox and the presenter's controls do not go through it (<see cref="FeedListener"/>).
/// </summary>
public sealed class RevealPump(RevealQueue queue, Feed feed, MineMap map, TimeProvider time) : BackgroundService
{
    private readonly long origin = time.GetTimestamp();
    private readonly SemaphoreSlim arrived = new(0);

    /// <summary>Queues an event; it reaches the feed and the map when the queue says it is due.</summary>
    public void Add(BusEvent evt)
    {
        queue.Add(evt, Now);
        arrived.Release();
    }

    /// <summary>A chapter is held for the presenter's next Continue (increment 18g).</summary>
    public bool ChapterHeld => queue.ChapterHeld;

    /// <summary>Reveals the held chapter (the presenter's Continue at a pause); returns false if none was held.</summary>
    public bool ReleaseChapter()
    {
        var released = queue.Release();
        arrived.Release();
        return released;
    }

    private long Now => (long)time.GetElapsedTime(origin).TotalMilliseconds;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            foreach (var evt in queue.TakeDue(Now))
            {
                feed.Add(evt);
                map.Add(evt);
            }

            var wait = queue.NextDueMs(Now) is { } due ? TimeSpan.FromMilliseconds(Math.Max(1, due - Now)) : Timeout.InfiniteTimeSpan;
            try
            {
                await arrived.WaitAsync(wait, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    public override void Dispose()
    {
        arrived.Dispose();
        base.Dispose();
    }
}
