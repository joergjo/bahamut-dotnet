using Microsoft.Extensions.AI;
using OllamaSharp;

namespace Bahamut.Llm;

/// <summary>
/// The only place that knows concrete LLM providers (decision 0001). Everything else sees
/// <see cref="IChatClient"/>. Adding a provider (e.g. Microsoft Foundry) means one new branch here
/// plus configuration.
/// </summary>
public static class ChatClientFactory
{
    public const string Ollama = "ollama";

    public static IChatClient Create(LlmOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return options.Provider.ToLowerInvariant() switch
        {
            Ollama => new OllamaApiClient(
                new HttpClient { BaseAddress = options.Endpoint, Timeout = options.Timeout },
                options.Model),
            _ => throw new NotSupportedException(
                $"LLM provider '{options.Provider}' is not supported. Supported: {Ollama}."),
        };
    }
}
