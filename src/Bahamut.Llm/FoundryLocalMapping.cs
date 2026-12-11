using Microsoft.AI.Foundry.Local;
using Microsoft.Extensions.AI;

namespace Bahamut.Llm;

/// <summary>
/// The pure part of the Foundry Local adapter (decision 0023): how <see cref="ChatMessage"/> and <see cref="ChatOptions"/>
/// map to a Foundry Local request, how its finish reason maps back, and which hardware variant of a model to use.
/// Nothing here loads the native runtime, so it is unit-testable.
/// </summary>
public static class FoundryLocalMapping
{
    /// <summary>A model variant as the catalog describes it: id, execution provider name and whether it is downloaded.</summary>
    public sealed record Variant(string Id, string ExecutionProvider, bool Cached);

    /// <summary>
    /// The request's messages: <see cref="ChatOptions.Instructions"/> first as a system message, then system, user and
    /// assistant text. Anything else (tool calls, tool results, images) is not supported: rationale calls never use it.
    /// </summary>
    public static IReadOnlyList<(MessageRole Role, string Text)> ToMessages(IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var result = new List<(MessageRole, string)>();
        if (!string.IsNullOrWhiteSpace(options?.Instructions))
        {
            result.Add((MessageRole.System, options.Instructions));
        }

        foreach (var message in messages)
        {
            if (message.Contents.Any(c => c is not TextContent))
            {
                throw new NotSupportedException($"Foundry Local adapter: only text content is supported, not {string.Join(", ", message.Contents.Where(c => c is not TextContent).Select(c => c.GetType().Name).Distinct())}.");
            }

            var role = message.Role == ChatRole.System ? MessageRole.System
                : message.Role == ChatRole.User ? MessageRole.User
                : message.Role == ChatRole.Assistant ? MessageRole.Assistant
                : throw new NotSupportedException($"Foundry Local adapter: role '{message.Role}' is not supported.");
            result.Add((role, message.Text));
        }

        return result;
    }

    /// <summary>
    /// Sampling settings: temperature, seed and output limit as given. At temperature 0 sampling is off (greedy), which
    /// is what temperature 0 means for the other providers.
    /// </summary>
    public static SearchOptions ToSearchOptions(ChatOptions? options) => new()
    {
        Temperature = options?.Temperature,
        Seed = options?.Seed is { } seed ? unchecked((int)seed) : null,
        MaxOutputTokens = options?.MaxOutputTokens,
        TopP = options?.TopP,
        TopK = options?.TopK,
        DoSample = options?.Temperature == 0f ? false : null,
    };

    /// <summary>
    /// Untyped request options. Reasoning models cannot always switch reasoning off; for
    /// <see cref="ReasoningEffort.None"/> they get the lowest effort they accept, so the hidden reasoning leaves room
    /// for the answer within the output limit.
    /// </summary>
    public static Dictionary<string, string>? ToAdditionalOptions(ChatOptions? options) =>
        options?.Reasoning?.Effort is { } effort
            ? new Dictionary<string, string> { ["reasoning_effort"] = effort == ReasoningEffort.None ? "low" : effort.ToString().ToLowerInvariant() }
            : null;

    public static ChatFinishReason? ToFinishReason(FinishReason reason) => reason switch
    {
        FinishReason.Stop => ChatFinishReason.Stop,
        FinishReason.Length => ChatFinishReason.Length,
        FinishReason.ToolCalls => ChatFinishReason.ToolCalls,
        _ => null,
    };

    /// <summary>
    /// The variant to use. A downloaded one first (GPU before CPU), so the show runs on what <c>prerun</c> fetched.
    /// Otherwise, on Windows the SDK's own choice (it knows the device's execution providers); elsewhere the WebGPU
    /// variant (Metal on a Mac) before the CPU one, because the catalog's default may be a CUDA, NPU or TensorRT variant
    /// that cannot run there. Null keeps the SDK's choice.
    /// </summary>
    public static string? ChooseVariant(IEnumerable<Variant> variants, bool isWindows)
    {
        ArgumentNullException.ThrowIfNull(variants);
        var list = variants.ToList();
        var cached = list.Where(v => v.Cached).OrderBy(v => Rank(v.ExecutionProvider)).FirstOrDefault();
        if (cached is not null)
        {
            return cached.Id;
        }

        if (isWindows)
        {
            return null;
        }

        return list.Where(v => Rank(v.ExecutionProvider) < int.MaxValue).OrderBy(v => Rank(v.ExecutionProvider)).FirstOrDefault()?.Id;
    }

    // Portable execution providers in order of preference; anything else is device-specific.
    private static int Rank(string executionProvider) => executionProvider switch
    {
        "WebGPUExecutionProvider" => 0,
        "CPUExecutionProvider" => 1,
        _ => int.MaxValue,
    };
}
