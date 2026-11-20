using System.Text.Json;
using Bahamut.Contracts;

namespace Bahamut.Agents.Core;

public interface IRationaleProvider
{
    Task<Rationale> GetAsync(RationaleRequest request, CancellationToken cancellationToken);
}

/// <summary>Deterministic fallback: uses the agent's own template text. Works without any model.</summary>
public sealed class TemplateRationaleProvider : IRationaleProvider
{
    /// <summary>The <see cref="Rationale.Model"/> of a template text: no model wrote it.</summary>
    public const string ModelName = "template";

    public Task<Rationale> GetAsync(RationaleRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(new Rationale(request.FallbackText, ModelName, Hashing.Sha256(request.Prompt), request.PromptVersion));
}

/// <summary>
/// Caches rationale text on disk under model tag, prompt version and input hash, so a new
/// prompt version never serves text written for an older prompt. On stage the demo plays from this cache:
/// no latency, and a replay shows byte-identical text. If the inner provider fails, the
/// fallback is used and nothing is cached.
/// </summary>
public sealed class CachedRationaleProvider(
    string cacheDirectory,
    string modelTag,
    IRationaleProvider inner,
    IRationaleProvider fallback,
    TextWriter? log = null) : IRationaleProvider
{
    /// <summary>Model tag in the cache key.</summary>
    public string ModelTag => modelTag;

    public async Task<Rationale> GetAsync(RationaleRequest request, CancellationToken cancellationToken)
    {
        if (await TryReadAsync(request, cancellationToken) is { } cached)
        {
            return cached;
        }

        var file = CacheFile(request);
        Rationale result;
        try
        {
            result = await inner.GetAsync(request, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Any model failure (unreachable, timeout, unknown model, empty answer) falls back to
            // the template; only a cancellation requested by the caller propagates.
            log?.WriteLine($"[rationale] {modelTag} unavailable ({ex.GetType().Name}); template text, nothing cached");
            return await fallback.GetAsync(request, cancellationToken);
        }

        Directory.CreateDirectory(cacheDirectory);
        await File.WriteAllTextAsync(file, JsonSerializer.Serialize(result, BahamutJson.Options), cancellationToken);
        return result;
    }

    /// <summary>The cached rationale for <paramref name="request"/>, or null if there is none (or it is unreadable or empty).</summary>
    public async Task<Rationale?> TryReadAsync(RationaleRequest request, CancellationToken cancellationToken)
    {
        var file = CacheFile(request);
        if (!File.Exists(file))
        {
            return null;
        }

        try
        {
            await using var stream = File.OpenRead(file);
            var cached = await JsonSerializer.DeserializeAsync<Rationale>(stream, BahamutJson.Options, cancellationToken);
            return string.IsNullOrWhiteSpace(cached?.Text) ? null : cached;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Cache file for <paramref name="request"/>: <c>{model}-{promptVersion}-{inputHash}.json</c>.</summary>
    public string CacheFile(RationaleRequest request) =>
        Path.Combine(cacheDirectory, $"{Safe(modelTag)}-{Safe(request.PromptVersion)}-{Safe(request.InputHash)}.json");

    private static string Safe(string value) =>
        string.Concat(value.Select(c => char.IsLetterOrDigit(c) || c is '-' or '.' ? c : '_'));
}

/// <summary>
/// Reads the rationale cache and never writes it: a cached text, else the fallback (increment 27). The cache check uses it
/// so a kernel run carries the texts a live run would show, from which the preset answers' keys follow.
/// </summary>
public sealed class CacheReadingRationaleProvider(CachedRationaleProvider cache, IRationaleProvider fallback) : IRationaleProvider
{
    public async Task<Rationale> GetAsync(RationaleRequest request, CancellationToken cancellationToken) =>
        await cache.TryReadAsync(request, cancellationToken) ?? await fallback.GetAsync(request, cancellationToken);
}
