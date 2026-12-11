using Microsoft.Extensions.AI;
using OllamaSharp;

namespace Bahamut.Llm;

/// <summary>
/// The only place that knows concrete LLM providers (decision 0001). Everything else sees
/// <see cref="IChatClient"/>. Adding a provider means one new branch here plus configuration; a provider without
/// its own <see cref="IChatClient"/> brings an adapter in this project (Foundry Local, decision 0023).
/// </summary>
public static class ChatClientFactory
{
    public const string Ollama = "ollama";

    /// <summary>Microsoft Foundry Local, in-process with a shared native host (decision 0023).</summary>
    public const string FoundryLocal = "foundry-local";

    public static IChatClient Create(LlmOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return options.Provider.ToLowerInvariant() switch
        {
            Ollama => new OllamaApiClient(
                new HttpClient { BaseAddress = options.Endpoint, Timeout = options.Timeout },
                options.Model),
            FoundryLocal => new FoundryLocalChatClient(options),
            _ => throw new NotSupportedException(
                $"LLM provider '{options.Provider}' is not supported. Supported: {Ollama}, {FoundryLocal}."),
        };
    }
}
