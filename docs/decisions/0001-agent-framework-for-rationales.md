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
- Since increment 10b the model is called in the background: on a cache miss an agent publishes the template text at once and the model only fills the cache for the next run (decision 0007). A run with an empty cache therefore shows template text; the show plays from the filled cache. The fallback and "never cache a failed, empty or truncated answer" rules are unchanged.
- Exact package and API names come from the installed .NET and Agent Framework skills at implementation time.

Amended by decision 0023 (Foundry Local): a provider without its own `IChatClient` brings an adapter, whose files next to the factory in `Bahamut.Llm` may use the provider's types too.

## Implementation notes (increment 0b)

- Packages: `Microsoft.Agents.AI` (`ChatClientAgent` over any `IChatClient`) and `OllamaSharp` (`OllamaApiClient`, used only in `ChatClientFactory`).
- Reasoning is switched off per call (`ReasoningEffort.None`, sent to Ollama as `think: false`). With thinking enabled, gemma4:26b at temperature 0 kept generating thinking tokens until the request timed out; without it, the answer arrives in under a second.
- Output is capped (`MaxOutputTokens`); a truncated, empty or failed answer falls back to the template and is never cached.

## Implementation notes (increment 1b)

- Prompts are versioned templates per agent; the prompt version is part of the cache key and of the `Rationale` payload.
- Rationale quality is checked by a deterministic rubric run through Agent Framework's `LocalEvaluator` (no model-based judge), on recorded reference texts in CI and against the live model on request.
- With temperature 0 and seed 42, gemma4:26b on Ollama's MLX runner still varied the wording of later sentences between identical requests (3 distinct texts in 4 runs for two of three cases; all passed the rubric). Byte-identical stage runs therefore rely on the rationale cache, not on the seed.

## Implementation notes (increment 27): Ask with the model

A second use of the model, read-only, under the same rules: in Q&A mode a person asks about one selected output, and the model answers from that output's evidence chain only (`docs/storyboard.md`, Q&A "Where is the AI?").

- **Prompt:** `ask/v1` (`src/Bahamut.Presentation/Prompts/ask.prompt.txt`, pinned in `RationaleQualityTests`), built by `Ask.Build` in `Bahamut.Presentation` (package-free) from the activity line (a proposal with its verdict), its own explanation (the agent's rationale, or for a lock, halt or release the safety layer's rule in words and its record), what a person's decision on it does (plain effect lines in `Ask.EffectOf`), and the chain (`FeedFocus.ChainOf`, which since 27 follows a person's decision to the item it decided) in the control room's plain words, oldest first. Same-time events are ordered by their text, not by arrival, because the bus gives no cross-process order. No ids go into the prompt; rationale texts may hold some, and the check rejects an answer that repeats them.
- **Key and cache:** `RationaleRequest` with input hash = hash of the normalised question (trimmed, single spaces, lower case) and the facts (everything above but the question), served by `CachedRationaleProvider` over a per-question `GroundedAnswerProvider` (`Bahamut.Llm`) over `AgentFrameworkRationaleProvider`. The fallback is the template answer: the output and its chain in plain words. Same agent, same stateless call (no tools, no session, temperature 0, seed, reasoning off).
- **Where it runs:** in the web host (`AskService`), which now references `Bahamut.Llm` and reads the same `Llm` settings; nothing goes on the bus (a test checks the service has no way to it). Not behind `BackgroundRationaleProvider`: the person waits, with `Ask:TimeoutSeconds` (default 8); a timeout or a model failure gives the template at once and caches nothing. `--no-llm` on the web host gives the template only; `scripts/demo.sh start --no-llm` passes it.
- **Grounding check:** `AnswerGrounding` (`Bahamut.Agents.Core`), run through `LocalEvaluator` (`AnswerEvaluation`) before an answer is shown or cached: length (four sentences, 110 words), grounded (numbers, times in either form, names: identifiers like `section-4`, `truck-a`, and the mine's nodes and agents' names, all checked against the facts, never the question), does-not-decide (the rubric's directive words plus imperatives and advice), plain-language (no rule ids, `-0001` ids, scores, TARP ids). A failed check shows the template, labelled "the model's answer did not match the evidence", and caches nothing.
- **Pre-generating:** the preset answers' keys depend on the rationale texts in the chain, so `RationaleCacheCheck` now runs the kernel with the cached rationale texts (`CacheReadingRationaleProvider`, reads and never writes) and lists every preset of every activity line at the end of the run next to the rationales (50 for the main scenario, 34 for the methane scenario). The kernel stays package-free, so the model writes them from the web host: `Bahamut.Web --fill-answers [--scenario=]`, run by `scripts/demo.sh prerun` after the rationales. Free questions are cached when asked.
- **In view on stage (fixed 2026-12-04):** the panel scrolls its answer into view smoothly (`AskPanel.razor.js`). A smooth scroll stops short when the activity column changes under it, for example a new activity line while the clock runs on after the show. Chrome's scroll anchoring covers a change after the scroll, not during it. The stage run's "the answer in view" step failed now and then on the first show after a stack start. `reveal` now waits for the scroll to settle (`scrollend`, or 1 s when nothing scrolled) and puts the panel fully in view without animation if it is not. A probe that grew the column during the scroll failed 15 of 24 rounds before the fix and 0 of 24 after.
- **Observed (gemma4:26b, 2026-11-20):** a first prompt let the model repeat the agent's rationale, ids included, and the output's own words; asking it to name the evidence lines with their details and not to repeat ids fixed both, and the plain-language check now enforces the second. With the final prompt all 84 preset answers of both scenarios passed the check; a warm model answers in about 0.4 s. In an earlier fill one answer failed ("three routes", where the evidence lists the routes without counting them) and was not cached. The model is not byte-reproducible (increment 1b), so a fill may report an answer as not grounded; filling again usually writes it. In the stage run (twice in a row) the rejected repair's preset answer came from the cache at once, so the live run asked exactly the prompt the kernel derived. The panel opens under the selected entry, often at the bottom of the activity column, so it scrolls itself and its answer into view (`AskPanel.razor.js`); the stage run checks that.

## Implementation notes (increment 27a): no ids in the facts

- A model repeats what the facts give it. Maintenance's facts for a brought-forward window named the window it replaces by id ("it replaces maint-fan-4b-sim-0006"), and every cached text repeated it in the control room, against the plain-language rule. The facts now say "it replaces the window planned for the next shift change"; the payload's `supersedes` keeps the id for the inbox and the log. Prompt `maintenance/v3` also asks why the window falls when it does, which v2's texts had dropped ("moves to now because section-4 is at orange and empty").
- Telling the model not to repeat "identifiers that contain numbers" made it avoid `fan-4b` and `section-4` too ("the fan", "the section"). Keep ids out of the facts instead of forbidding them in the prompt.
- The golden logs changed only in the four maintenance rationales (prompt version and hash; the brought-forward template text). Ask's preset answers whose chain holds a maintenance rationale got new keys; `prerun` refilled them.
