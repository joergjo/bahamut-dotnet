using System.Net.Http.Json;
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
    public Task<Rationale> GetAsync(RationaleRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(new Rationale(request.FallbackText, "template", Hashing.Sha256(request.Prompt)));
}

/// <summary>
/// Local LLM via the Ollama HTTP API (/api/generate), temperature 0 and a fixed seed.
/// Only writes explanation text; it never sees or changes a decision.
/// </summary>
public sealed class OllamaRationaleProvider(HttpClient http, string model, int seed = 42) : IRationaleProvider
{
    public async Task<Rationale> GetAsync(RationaleRequest request, CancellationToken cancellationToken)
    {
        var body = new
        {
            model,
            prompt = request.Prompt,
            stream = false,
            options = new { temperature = 0, seed },
        };

        using var response = await http.PostAsJsonAsync("api/generate", body, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        var text = json.RootElement.GetProperty("response").GetString()?.Trim();

        return new Rationale(
            string.IsNullOrWhiteSpace(text) ? request.FallbackText : text,
            model,
            Hashing.Sha256(request.Prompt));
    }
}

/// <summary>
/// Caches rationale text on disk under the input hash. On stage the demo plays from this cache:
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
    public async Task<Rationale> GetAsync(RationaleRequest request, CancellationToken cancellationToken)
    {
        var file = Path.Combine(cacheDirectory, $"{Safe(modelTag)}-{Safe(request.InputHash)}.json");
        if (File.Exists(file))
        {
            await using var stream = File.OpenRead(file);
            var cached = await JsonSerializer.DeserializeAsync<Rationale>(stream, BahamutJson.Options, cancellationToken);
            if (cached is not null)
            {
                return cached;
            }
        }

        Rationale result;
        try
        {
            result = await inner.GetAsync(request, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException)
        {
            log?.WriteLine($"[rationale] {modelTag} unavailable ({ex.GetType().Name}); using template text");
            return await fallback.GetAsync(request, cancellationToken);
        }

        Directory.CreateDirectory(cacheDirectory);
        await File.WriteAllTextAsync(file, JsonSerializer.Serialize(result, BahamutJson.Options), cancellationToken);
        return result;
    }

    private static string Safe(string value) =>
        string.Concat(value.Select(c => char.IsLetterOrDigit(c) || c is '-' or '.' ? c : '_'));
}
