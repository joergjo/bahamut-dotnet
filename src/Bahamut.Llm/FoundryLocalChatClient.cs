using System.Runtime.CompilerServices;
using Microsoft.AI.Foundry.Local;
using Microsoft.Extensions.AI;
using AiChatMessage = Microsoft.Extensions.AI.ChatMessage;

namespace Bahamut.Llm;

/// <summary>
/// <see cref="IChatClient"/> over Foundry Local's in-process <see cref="ChatSession"/> (decision 0023). The SDK has no
/// <c>Microsoft.Extensions.AI</c> client of its own. Every call opens a fresh session, so nothing is carried between
/// calls. The model must already be downloaded (<see cref="FoundryLocalModel.PrepareAsync"/>, run by
/// <c>scripts/demo.sh prerun</c>); this client never downloads, so a missing model fails the call and the caller
/// falls back to the template text.
/// </summary>
internal sealed class FoundryLocalChatClient : IChatClient
{
    private readonly LlmOptions options;
    private readonly SemaphoreSlim gate = new(1, 1);
    private IModel? model;
    private bool acquired;
    private bool disposed;

    public FoundryLocalChatClient(LlmOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        this.options = options;
        Metadata = new ChatClientMetadata(ChatClientFactory.FoundryLocal, defaultModelId: options.Model);
    }

    public ChatClientMetadata Metadata { get; }

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<AiChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var items = FoundryLocalMapping.ToMessages(messages, options);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(this.options.Timeout);
        var loaded = await LoadedModelAsync(timeout.Token).ConfigureAwait(false);

        using var session = new ChatSession(loaded);
        session.SetOptions(new RequestOptions
        {
            Search = FoundryLocalMapping.ToSearchOptions(options),
            AdditionalOptions = FoundryLocalMapping.ToAdditionalOptions(options) ?? [],
        });

        using var request = new Request();
        foreach (var (role, text) in items)
        {
            request.AddItem(new MessageItem(role, text, null!), takeOwnership: true);
        }

        // One call at a time across the demo's processes; the wait counts against the call's timeout.
        using var exclusive = await FoundryLocalRuntime.ExclusiveCallAsync(timeout.Token).ConfigureAwait(false);
        using var response = await session.ProcessRequestAsync(request, timeout.Token).ConfigureAwait(false);
        if (response.FinishReason == FinishReason.Error)
        {
            throw new InvalidOperationException($"Foundry Local model '{this.options.Model}' reported an error.");
        }

        var usage = response.GetUsage();
        return new ChatResponse(new AiChatMessage(ChatRole.Assistant, AnswerText(response)))
        {
            FinishReason = FoundryLocalMapping.ToFinishReason(response.FinishReason),
            ModelId = loaded.Id,
            Usage = usage is null ? null : new UsageDetails
            {
                InputTokenCount = usage.PromptTokens,
                OutputTokenCount = usage.CompletionTokens,
                TotalTokenCount = usage.TotalTokens,
            },
        };
    }

    /// <summary>Nobody streams rationale or Ask calls; the whole answer comes as updates of one response.</summary>
    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<AiChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        foreach (var update in response.ToChatResponseUpdates())
        {
            yield return update;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return serviceKey is not null ? null
            : serviceType == typeof(ChatClientMetadata) ? Metadata
            : serviceType.IsInstanceOfType(this) ? this
            : null;
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        if (acquired)
        {
            // Releases this process's client of the shared host; the loaded model stays for the other processes.
            FoundryLocalRuntime.Release();
        }

        gate.Dispose();
    }

    // The answer only: text parts of assistant messages and plain text items, never reasoning.
    private static string AnswerText(Response response)
    {
        var parts = new List<string>();
        foreach (var item in response)
        {
            switch (item)
            {
                case TextItem { Type: TextItemType.Default } text:
                    parts.Add(text.Text);
                    break;
                case MessageItem message:
                    parts.AddRange(message.Parts.OfType<TextItem>().Where(t => t.Type == TextItemType.Default).Select(t => t.Text));
                    break;
            }
        }

        return string.Concat(parts);
    }

    private async Task<IModel> LoadedModelAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (model is not null)
        {
            return model;
        }

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (model is not null)
            {
                return model;
            }

            var manager = await FoundryLocalRuntime.AcquireAsync(options, cancellationToken).ConfigureAwait(false);
            acquired = true;
            var found = await FoundryLocalRuntime.FindModelAsync(manager, options.Model, cancellationToken).ConfigureAwait(false);
            if (!await found.IsCachedAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException(
                    $"Foundry Local model '{options.Model}' is not downloaded. Run scripts/demo.sh prerun --provider=foundry-local (or Bahamut.Web --prepare-model).");
            }

            await found.LoadAsync(cancellationToken).ConfigureAwait(false);
            model = found;
            return model;
        }
        finally
        {
            gate.Release();
        }
    }
}
