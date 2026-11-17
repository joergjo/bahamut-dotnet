using Bahamut.Agents.Core;
using Bahamut.Contracts;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace Bahamut.Llm;

/// <summary>
/// Writes rationale text with a Microsoft Agent Framework agent over any <see cref="IChatClient"/>.
/// It only explains a decision that is already made: no tools, no session or memory carried
/// between calls, temperature 0, a fixed seed and no reasoning. Use it behind <see cref="CachedRationaleProvider"/>
/// so failures fall back to the template text.
/// </summary>
public sealed class AgentFrameworkRationaleProvider : IRationaleProvider
{
    public const string AgentName = "rationale-writer";

    public const string Instructions =
        "You write short, factual explanations for a mine safety officer. " +
        "Use only the facts in the user message. Do not invent facts, numbers or actions, " +
        "and never make or change a decision. Answer in plain text without markdown.";

    /// <summary>Safety net against runaway generation; a three-sentence rationale needs far less.</summary>
    public const int MaxOutputTokens = 400;

    private readonly ChatClientAgent agent;
    private readonly string modelTag;
    private readonly long seed;

    public AgentFrameworkRationaleProvider(IChatClient chatClient, string modelTag, long seed)
    {
        ArgumentNullException.ThrowIfNull(chatClient);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelTag);

        agent = new ChatClientAgent(chatClient, instructions: Instructions, name: AgentName);
        this.modelTag = modelTag;
        this.seed = seed;
    }

    public async Task<Rationale> GetAsync(RationaleRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Fresh options per call; no session is passed, so every call starts from an empty history.
        // Reasoning is off: thinking models at temperature 0 can loop until the request times out,
        // and a rationale needs no hidden chain of thought.
        var options = new ChatClientAgentRunOptions(new ChatOptions
        {
            Temperature = 0f,
            Seed = seed,
            MaxOutputTokens = MaxOutputTokens,
            Reasoning = new ReasoningOptions { Effort = ReasoningEffort.None },
        });

        var response = await agent.RunAsync(request.Prompt, session: null, options: options, cancellationToken: cancellationToken);

        // Empty or truncated answers are failures: the cache provider falls back to the template
        // and never caches them.
        if (response.FinishReason == ChatFinishReason.Length)
        {
            throw new InvalidOperationException($"Model '{modelTag}' hit the output limit of {MaxOutputTokens} tokens.");
        }

        var text = response.Text.Trim();
        if (text.Length == 0)
        {
            throw new InvalidOperationException($"Model '{modelTag}' returned an empty rationale.");
        }

        return new Rationale(text, modelTag, Hashing.Sha256(request.Prompt), request.PromptVersion);
    }
}
