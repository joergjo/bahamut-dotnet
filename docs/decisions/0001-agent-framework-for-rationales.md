# 0001 · Microsoft Agent Framework for rationale generation

Status: accepted · Date: 2026-11-17

## Context

The demo needs LLM-written explanations for agent recommendations. Today `OllamaRationaleProvider` calls the Ollama HTTP API directly. The LLM provider must be replaceable with little effort; Microsoft Foundry is a likely later target. At the same time, every decision in the demo must stay deterministic and outside the LLM.

## Decision

- Use the Microsoft Agent Framework for all LLM access, built on `IChatClient` from Microsoft.Extensions.AI.
- A new project `Bahamut.Llm` holds:
    - a `ChatClientFactory` that creates the `IChatClient` from configuration (`Llm:Provider` = `ollama` now; `foundry` later), plus model, endpoint and seed;
    - an `AgentFrameworkRationaleProvider : IRationaleProvider` that runs an Agent Framework agent with fixed instructions over that chat client.
- Provider-specific types (Ollama client, Foundry client, credentials) appear only inside `ChatClientFactory`. Swapping the provider means one new factory branch and configuration, nothing else.
- Each rationale call is stateless: no tools, no persisted thread or memory, temperature 0, fixed seed.
- `CachedRationaleProvider` and `TemplateRationaleProvider` stay in front of it unchanged, so stage runs replay from the cache and work without any model.
- Deterministic decision logic (`IAgent<TState>.Decide`) does not use the Agent Framework.

## Consequences

- `OllamaRationaleProvider` (raw HTTP) is removed once the Agent Framework provider is in place.
- Agent hosts take `IRationaleProvider` from the composition root; nothing else changes in the agents.
- Moving to Foundry later changes the cache key's model tag, so rationale texts are regenerated once and then cached again.
- Exact package and API names come from the installed .NET and Agent Framework skills at implementation time.

## Implementation notes (increment 0b)

- Packages: `Microsoft.Agents.AI` (`ChatClientAgent` over any `IChatClient`) and `OllamaSharp` (`OllamaApiClient`, used only in `ChatClientFactory`).
- Reasoning is switched off per call (`ReasoningEffort.None`, sent to Ollama as `think: false`). With thinking enabled, gemma4:26b at temperature 0 kept generating thinking tokens until the request timed out; without it, the answer arrives in under a second.
- Output is capped (`MaxOutputTokens`); a truncated, empty or failed answer falls back to the template and is never cached.
