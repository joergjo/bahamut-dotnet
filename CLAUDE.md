# CLAUDE.md – Bahamut

Demo: agentic AI in a platinum mine (C#, .NET 10, NATS JetStream, Microsoft Agent Framework with a local LLM for rationale text only).

## Start every session here

1. Read `README.md`, `docs/implementation-plan.md` and `docs/decisions/`, then take the first unchecked increment whose dependencies are done.
2. Follow the plan's "Workflow per increment" and "Guardrails" exactly.
3. Tick the increment in the status list and update `README.md`.
4. Finish by recording anything a future session needs from this increment in the plan, README or decision records, then commit.

## Language

- All output in English: code, identifiers, comments, log and UI text, commit messages, tests and documentation.
- `README.md` is the English README and the one to keep up to date.
- `README.de.md` is a German translation maintained by the user. Do not edit it unless asked.

## Skills

Agent skills for .NET and the Microsoft Agent Framework are installed. Load the matching skill before writing or changing code in that area, and prefer it over memory for API names, package names and usage patterns.

## Non-negotiables

- Decisions are deterministic: rules, fixed routes, simulated time (`SimTimeMs`). No `DateTime.Now`, no unseeded `Random`, no I/O inside `Decide`.
- The LLM only writes text: `Rationale` text, always behind `CachedRationaleProvider` with a template fallback, and Ask's read-only answers (increment 27, decision 0001).
- LLM access goes through the Microsoft Agent Framework on top of `IChatClient`. The provider (Ollama now, possibly Microsoft Foundry later) is chosen by configuration in one factory; no provider-specific type appears outside that factory. See `docs/decisions/0001-agent-framework-for-rationales.md`.
- Agent Framework features never make decisions: no tool calls, no persisted threads or memory for rationale calls; each call is stateless with temperature 0 and a fixed seed.
- Safety layer (exclusion zone, envelope) is not an agent, never calls an LLM, and can only restrict.
- Evacuation and stop-work stay `DecisionType.HumanDecision`.
- Subjects live in `Subjects.cs`, payloads in `Payloads.cs`.

## Packages

- Central package management: versions only in `Directory.Packages.props`.
- Use the latest stable versions. Check with the globally installed `dotnet outdated` before adding a package and at the start of every increment that touches packages; upgrade in a separate commit and run all tests.
- Prerelease only when a package has no stable release; note it in the commit message.

## Tests

- xUnit v3 on Microsoft Testing Platform v2 (`xunit.v3.mtp-v2`); the test project is already set up for it. Run with `dotnet test`.
- Pass `TestContext.Current.CancellationToken` to async calls in tests (xUnit analyzers flag missing tokens, and warnings are errors).
- Golden-log tests (from increment 1) guard deterministic behaviour; update the golden file only on intended changes.

## Verifying without NuGet access (Claude cloud workspace only)

The Claude cloud workspace cannot reach nuget.org. Locally with Claude Code, just use `dotnet build && dotnet test`. In the cloud workspace:

- Build the package-free projects (`Contracts`, `Scenario`, `Agents.Core`, kernel, safety components) directly.
- Compile agent logic files plus the test files into a scratch console project together with a minimal xUnit shim (`Fact`, `Theory`, `InlineData`, `TestContext.Current.CancellationToken`, the `Assert` methods in use; mark `NotNull` with `[NotNull]`) and run all `[Fact]` methods via reflection.
- Exclude files that need packages or ASP.NET Core (NATS, YamlDotNet, Agent Framework, Blazor, `Bahamut.Web` and its tests in `FeedTests`). Those are verified by CI.

## Layout

- `src/Bahamut.Contracts` events, subjects, layout, bus abstraction, in-memory bus
- `src/Bahamut.Scenario` scenario model and compiler, fleet and crew simulators
- `src/Bahamut.Agents.Core` agent contract, host, replay, rationale providers
- `src/Bahamut.Agents` (from increment 1) decision logic and prompt templates of all agents, package-free
- `src/Bahamut.Demo.Kernel` (from increment 1) deterministic kernel and golden-log run, package-free
- `src/Bahamut.Safety.*` (from increment 2) deterministic safety layer components, package-free; `Bahamut.Safety.Host` runs them on NATS
- `src/Bahamut.Presentation` (from increment 10) event texts and UI state models (feed; later map, inbox), package-free
- `src/Bahamut.Web` (from increment 10) Blazor Server UI (global Interactive Server)
- `src/Bahamut.Llm` (from increment 0b) chat client factory, Agent Framework rationale provider, shared agent hosting
- `src/Bahamut.Bus.Nats`, `src/Bahamut.Simulator`, `src/Bahamut.Agents.*` hosts
- `scenarios/*.yaml` demo scripts; `tests/Bahamut.Tests` xUnit tests

## Git workflow

- Start every increment from an up-to-date main: `git switch main && git pull --ff-only`, then delete local branches that are already merged (`git branch --merged main`, never `main` itself).
- Work on a branch named `increment-<number>-<short-slug>`.
- Finish by pushing the branch and opening a pull request against main. Never push to main directly.
- If the previous increment's pull request is not merged yet, stop and ask before starting the next one.