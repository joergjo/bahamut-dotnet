using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Presentation;

namespace Bahamut.Web;

/// <summary>
/// Background service: subscribes to every bus event (<see cref="Subjects.All"/>) and adds it to the shared
/// <see cref="Inbox"/>, <see cref="LiveControl"/>, <see cref="KpiStrip"/> and <see cref="ShowMode"/> at once, and to the <see cref="Feed"/> and <see cref="MineMap"/> through
/// the <see cref="RevealPump"/> (step by step at a busy moment, increment 18e); they fan it out to all open pages. If the bus is
/// unreachable or the subscription ends, it reconnects after <see cref="RetryDelay"/>. It only reads; the inbox and the
/// presenter panel publish through <see cref="BusPublisher"/>.
/// </summary>
public sealed class FeedListener(
    Feed feed,
    RevealPump reveal,
    Inbox inbox,
    LiveControl panel,
    KpiStrip kpis,
    ShowMode mode,
    Func<CancellationToken, Task<IEventBus>> connect,
    ILogger<FeedListener> logger,
    TimeProvider time) : BackgroundService
{
    public static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var bus = await connect(stoppingToken);
                feed.SetBusConnected(true);
                logger.LogInformation("Feed listening on {Subjects}", Subjects.All);
                await foreach (var evt in bus.SubscribeAsync(Subjects.All, stoppingToken))
                {
                    inbox.Add(evt);
                    kpis.Add(evt);
                    mode.Add(evt);
                    panel.Add(evt);
                    reveal.Add(evt);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("Bus unavailable ({Message}); retrying in {Delay}", ex.Message, RetryDelay);
            }
            finally
            {
                feed.SetBusConnected(false);
            }

            await Task.Delay(RetryDelay, time, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }
}
