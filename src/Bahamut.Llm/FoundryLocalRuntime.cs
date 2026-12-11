using Microsoft.AI.Foundry.Local;
using Microsoft.Extensions.Logging.Abstractions;

namespace Bahamut.Llm;

/// <summary>
/// The process's Foundry Local manager (decision 0023). The SDK allows one per process; it runs in shared-host mode, so
/// the agent hosts and the web UI use one native host and the model is loaded once on the machine. It is created on
/// first use and released when the last user lets go; the shared host exits after its last client.
/// </summary>
internal static class FoundryLocalRuntime
{
    public const string AppName = "bahamut";

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static int users;

    public static async Task<FoundryLocalManager> AcquireAsync(LlmOptions options, CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!FoundryLocalManager.IsInitialized)
            {
                var configuration = new Configuration
                {
                    AppName = AppName,
                    UseSharedHost = true,
                    DisableNonessentialTelemetry = true,
                    ModelCacheDir = options.ModelCacheDir!,
                };

                await FoundryLocalManager.CreateAsync(configuration, NullLogger.Instance, cancellationToken).ConfigureAwait(false);
            }

            users++;
            return FoundryLocalManager.Instance;
        }
        finally
        {
            Gate.Release();
        }
    }

    public static void Release()
    {
        Gate.Wait();
        try
        {
            if (users > 0 && --users == 0 && FoundryLocalManager.IsInitialized)
            {
                FoundryLocalManager.Instance.Dispose();
            }
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>
    /// One model call at a time on this machine. On a Mac (WebGPU) the runtime answers parallel requests far slower than
    /// the same requests one after another: four at once took 50 to 57 s each, one alone 1.4 to 2.4 s (decision 0023). The
    /// lock spans the five processes: an exclusive lock on a file under <c>~/.bahamut</c>, polled until it is free or
    /// <paramref name="cancellationToken"/> ends the wait.
    /// </summary>
    public static async Task<IDisposable> ExclusiveCallAsync(CancellationToken cancellationToken)
    {
        await CallGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CallLockPath)!);
            while (true)
            {
                try
                {
                    var file = new FileStream(CallLockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                    return new CallLock(file);
                }
                catch (IOException)
                {
                    // Another process is calling the model.
                    await Task.Delay(50, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch
        {
            CallGate.Release();
            throw;
        }
    }

    private static readonly SemaphoreSlim CallGate = new(1, 1);

    private static readonly string CallLockPath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "." + AppName, "model-call.lock");

    private sealed class CallLock(FileStream file) : IDisposable
    {
        private int disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0)
            {
                file.Dispose();
                CallGate.Release();
            }
        }
    }

    /// <summary>The model by its alias (<c>Llm:Model</c>) with the variant <see cref="FoundryLocalMapping.ChooseVariant"/> picks.</summary>
    public static async Task<IModel> FindModelAsync(FoundryLocalManager manager, string alias, CancellationToken cancellationToken)
    {
        var catalog = await manager.GetCatalogAsync(cancellationToken).ConfigureAwait(false);
        var model = await catalog.GetModelAsync(alias, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Foundry Local has no model '{alias}' in its catalog.");

        var variants = new List<FoundryLocalMapping.Variant>();
        foreach (var variant in model.Variants)
        {
            variants.Add(new(
                variant.Id,
                variant.Info?.Runtime?.ExecutionProvider.ToString() ?? "",
                await variant.IsCachedAsync(cancellationToken).ConfigureAwait(false)));
        }

        if (FoundryLocalMapping.ChooseVariant(variants, OperatingSystem.IsWindows()) is { } id && id != model.Id)
        {
            model.SelectVariant(model.Variants.First(v => v.Id == id));
        }

        return model;
    }
}
