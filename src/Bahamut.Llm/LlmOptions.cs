using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace Bahamut.Llm;

/// <summary>
/// LLM settings from the <c>Llm</c> configuration section. Only <see cref="ChatClientFactory"/>
/// interprets <see cref="Provider"/> and <see cref="Endpoint"/>.
/// </summary>
public sealed record LlmOptions
{
    public const string SectionName = "Llm";

    /// <summary>Provider key: <c>ollama</c> (default) or <c>foundry-local</c>.</summary>
    public string Provider { get; init; } = "ollama";

    /// <summary>Model name; also the model tag in the rationale cache key.</summary>
    public string Model { get; init; } = "gemma4:26b";

    /// <summary>The Ollama server; Foundry Local runs in-process and ignores it.</summary>
    public Uri Endpoint { get; init; } = new("http://localhost:11434/");

    /// <summary>Foundry Local only: where models are downloaded; null keeps the SDK default (<c>~/.bahamut/cache/models</c>).</summary>
    public string? ModelCacheDir { get; init; }

    /// <summary>Fixed seed sent with every request so repeated calls produce the same text.</summary>
    public long Seed { get; init; } = 42;

    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>How long an agent host waits on shutdown for model calls still filling the rationale cache.</summary>
    public TimeSpan ShutdownTimeout { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Reads <c>Llm:Provider</c>, <c>Llm:Model</c>, <c>Llm:Endpoint</c>, <c>Llm:Seed</c>, <c>Llm:ModelCacheDir</c>, <c>Llm:TimeoutSeconds</c> and <c>Llm:ShutdownTimeoutSeconds</c>; missing keys keep their defaults.</summary>
    public static LlmOptions FromConfiguration(IConfiguration configuration)
    {
        var section = configuration.GetSection(SectionName);
        var defaults = new LlmOptions();
        return new LlmOptions
        {
            Provider = NonEmpty(section["Provider"]) ?? defaults.Provider,
            Model = NonEmpty(section["Model"]) ?? defaults.Model,
            Endpoint = NonEmpty(section["Endpoint"]) is { } endpoint ? new Uri(endpoint, UriKind.Absolute) : defaults.Endpoint,
            ModelCacheDir = NonEmpty(section["ModelCacheDir"]),
            Seed = NonEmpty(section["Seed"]) is { } seed ? long.Parse(seed, CultureInfo.InvariantCulture) : defaults.Seed,
            Timeout = NonEmpty(section["TimeoutSeconds"]) is { } seconds
                ? TimeSpan.FromSeconds(double.Parse(seconds, CultureInfo.InvariantCulture))
                : defaults.Timeout,
            ShutdownTimeout = NonEmpty(section["ShutdownTimeoutSeconds"]) is { } shutdown
                ? TimeSpan.FromSeconds(double.Parse(shutdown, CultureInfo.InvariantCulture))
                : defaults.ShutdownTimeout,
        };
    }

    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
