using System.Collections.Concurrent;
using Bahamut.Contracts;

namespace Bahamut.Agents.Core;

/// <summary>
/// Keeps the model off the decision path (decision 0007). A cached rationale is returned at once.
/// On a cache miss the template text is returned at once, so the agent publishes without waiting,
/// and the model writes its text into the cache in the background, for the next run (the show).
/// A failed, empty or truncated answer is never cached (<see cref="CachedRationaleProvider"/>).
/// <para>Call <see cref="DrainAsync"/> on shutdown: it waits for pending model calls up to a timeout,
/// then cancels the rest and reports which cache entries were not written.</para>
/// </summary>
public sealed class BackgroundRationaleProvider(CachedRationaleProvider cache, IRationaleProvider fallback, TextWriter? log = null)
    : IRationaleProvider, IDisposable
{
    private readonly ConcurrentDictionary<string, Task> pending = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource stopping = new();
    private volatile bool draining;

    /// <summary>Number of model calls still running.</summary>
    public int Pending => pending.Count;

    public async Task<Rationale> GetAsync(RationaleRequest request, CancellationToken cancellationToken)
    {
        if (await cache.TryReadAsync(request, cancellationToken) is { } cached)
        {
            return cached;
        }

        if (!draining)
        {
            Start(request);
        }

        return await fallback.GetAsync(request, cancellationToken);
    }

    /// <summary>
    /// Stops starting model calls, waits up to <paramref name="timeout"/> for the pending ones, cancels
    /// whatever is still running and returns the cache files that were not written (logged as well).
    /// </summary>
    public async Task<IReadOnlyList<string>> DrainAsync(TimeSpan timeout)
    {
        draining = true;
        var waiting = pending.ToArray();
        if (waiting.Length == 0)
        {
            return [];
        }

        log?.WriteLine($"[rationale] waiting up to {timeout.TotalSeconds:0} s for {waiting.Length} model call(s) to fill the cache");
        var all = Task.WhenAll(waiting.Select(p => p.Value));
        if (await Task.WhenAny(all, Task.Delay(timeout)) != all)
        {
            await stopping.CancelAsync();
            await all;
        }

        string[] missing = [.. waiting.Select(p => p.Key).Where(file => !File.Exists(file)).Order(StringComparer.Ordinal)];
        foreach (var file in missing)
        {
            log?.WriteLine($"[rationale] not written: {file}");
        }

        return missing;
    }

    public void Dispose() => stopping.Dispose();

    private void Start(RationaleRequest request)
    {
        var file = cache.CacheFile(request);
        if (pending.ContainsKey(file))
        {
            return;
        }

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!pending.TryAdd(file, completion.Task))
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await cache.GetAsync(request, stopping.Token);
                if (File.Exists(file))
                {
                    log?.WriteLine($"[rationale] cached {cache.ModelTag} text for {request.PromptVersion} {request.InputHash}");
                }
            }
            catch (OperationCanceledException)
            {
                // Cancelled by DrainAsync after its timeout; reported there.
            }
            catch (Exception ex)
            {
                log?.WriteLine($"[rationale] background call failed ({ex.GetType().Name}); nothing cached");
            }
            finally
            {
                pending.TryRemove(file, out _);
                completion.SetResult();
            }
        });
    }
}
