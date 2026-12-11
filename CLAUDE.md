# CLAUDE.md – Bahamut

Demo: agentic AI in a platinum mine (C#, .NET 10, NATS JetStream, Microsoft Agent Framework with a local LLM for rationale text only).

## Start every session here

1. Read `README.md`, `docs/implementation-plan.md` and `docs/decisions/`, then take the first unchecked increment whose dependencies are done.
2. Follow the plan's "Workflow per increment" and "Guardrails" exactly.
3. Tick the increment in the status list and update `README.md` and the topic files under `docs/` it links to (details live there; the README stays a brief overview and getting-started guide).
4. Finish by recording anything a future session needs from this increment in the plan, README or decision records, then commit.

## Language

- All output in English: code, identifiers, comments, log and UI text, commit messages, tests and documentation.
- `README.md` is the README to keep up to date, together with the topic files it links to under `docs/`.

## Skills

Agent skills for .NET and the Microsoft Agent Framework are installed. Load the matching skill before writing or changing code in that area, and prefer it over memory for API names, package names and usage patterns.

## Non-negotiables

- Decisions are deterministic: rules, fixed routes, simulated time (`SimTimeMs`). No `DateTime.Now`, no unseeded `Random`, no I/O inside `Decide`.
- The LLM only writes text: `Rationale` text, always behind `CachedRationaleProvider` with a template fallback, and Ask's read-only answers (increment 27, decision 0001).
- LLM access goes through the Microsoft Agent Framework on top of `IChatClient`. The provider (Ollama by default, or Foundry Local; possibly Microsoft Foundry later) is chosen by configuration in one factory; no provider-specific type appears outside that factory and the provider adapters next to it in `Bahamut.Llm`. See `docs/decisions/0001-agent-framework-for-rationales.md` and `0023-foundry-local-provider.md`.
- Agent Framework features never make decisions: no tool calls, no persisted threads or memory for rationale calls; each call is stateless with temperature 0 and a fixed seed.
- Safety layer (exclusion zone, envelope) is not an agent, never calls an LLM, and can only restrict.
- Evacuation and stop-work stay `DecisionType.HumanDecision`.
- Subjects live in `Subjects.cs`, payloads in `Payloads.cs`.

## Packages

- Central package management: versions only in `Directory.Packages.props`.
- Use the latest stable versions. Check with the globally installed `dotnet outdated` before adding a package and at the start of every increment that touches packages; upgrade in a separate commit and run all tests.
- Prerelease only when a package has no stable release; note it in the commit message.

## Tests

- Pass `TestContext.Current.CancellationToken` to async calls in tests (xUnit analyzers flag missing tokens, and warnings are errors).
- Golden-log tests (from increment 1) guard deterministic behaviour; update the golden file only on intended changes.

## Verifying without NuGet access (Claude cloud workspace only)

The cloud workspace cannot reach nuget.org; load the `cloud-verify` skill there before building or testing.

## Git workflow

- Start every increment from an up-to-date main: `git switch main && git pull --ff-only`, then delete local branches that are already merged (`git branch --merged main`, never `main` itself).
- Work on a branch named `increment-<number>-<short-slug>`.
- Finish by pushing the branch and opening a pull request against main. Never push to main directly.
- If the previous increment's pull request is not merged yet, stop and ask before starting the next one.