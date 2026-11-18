using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;

namespace Bahamut.Web;

/// <summary>
/// Publishes the UI's own events (the inbox's decisions) on the bus. Connects on first use and again after a
/// failure; a failed publish throws, so the caller can tell the person and re-open the item.
/// </summary>
public sealed class BusPublisher(Func<CancellationToken, Task<IEventBus>> connect, ILogger<BusPublisher> logger) : IAsyncDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private IEventBus? bus;

    public async Task PublishAsync(BusEvent evt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(evt);
        await gate.WaitAsync(cancellationToken);
        try
        {
            bus ??= await connect(cancellationToken);
            await bus.PublishAsync(evt, cancellationToken);
            logger.LogInformation("Published {Subject} {Id}", evt.Subject, evt.Id);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("Publishing {Id} failed: {Message}", evt.Id, ex.Message);
            if (bus is not null)
            {
                await bus.DisposeAsync();
                bus = null;
            }

            throw;
        }
        finally
        {
            gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (bus is not null)
        {
            await bus.DisposeAsync();
        }

        gate.Dispose();
    }
}
