using Bahamut.Contracts;

namespace Bahamut.Agents.Core;

/// <summary>
/// An agent is a pure decision function: (state, event) -> (new state, outputs).
/// No I/O, no wall clock, no randomness inside <see cref="Decide"/>; that is what makes
/// recommendations reproducible. Text generation happens afterwards in the host.
/// </summary>
public interface IAgent<TState>
{
    /// <summary>Short name, also used for the kill-switch subject and event ids.</summary>
    string Name { get; }

    string Version { get; }

    /// <summary>Subject patterns this agent reacts to.</summary>
    IReadOnlyList<string> Subscriptions { get; }

    TState InitialState { get; }

    AgentStep<TState> Decide(TState state, BusEvent evt);
}

public sealed record AgentStep<TState>(TState State, IReadOnlyList<AgentOutput> Outputs)
{
    public static AgentStep<TState> Unchanged(TState state) => new(state, []);
}

/// <summary>
/// Something the agent wants to publish. If <see cref="Rationale"/> is set, the host asks the
/// rationale provider for an explanation and attaches it via <see cref="AttachRationale"/>.
/// </summary>
public sealed record AgentOutput(
    string Subject,
    object Payload,
    RationaleRequest? Rationale = null,
    Func<Rationale, object>? AttachRationale = null);

/// <summary>
/// Input for explanation text. <see cref="InputHash"/> and <see cref="PromptVersion"/> key the cache.
/// <see cref="Facts"/> lists the values the prompt was filled with, for evaluation and audit.
/// </summary>
public sealed record RationaleRequest(string InputHash, string Prompt, string FallbackText, string PromptVersion, string Facts = "")
{
    public RationaleRequest(string inputHash, RenderedPrompt prompt, string fallbackText)
        : this(inputHash, prompt.Text, fallbackText, prompt.PromptVersion, prompt.Facts)
    {
    }
}
