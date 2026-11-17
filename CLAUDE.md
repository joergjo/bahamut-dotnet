# CLAUDE.md – Bahamut

Demo: agentic AI in a platinum mine (C#, .NET 10, NATS JetStream, local LLM for rationale text only).

## Start every session here

1. Read `README.md` and `docs/implementation-plan.md`, then take the first unchecked increment whose dependencies are done.
2. Follow the plan's "Workflow per increment" and "Guardrails" exactly.
3. Finish by ticking the increment in the status list and updating `README.md`.

## Language

- All output in English: code, identifiers, comments, log and UI text, commit messages, tests and documentation.
- `README.md` is the English README and the one to keep up to date.
- `README.de.md` is a German translation maintained by the user. Do not edit it unless asked.

## Non-negotiables

- Decisions are deterministic: rules, fixed routes, simulated time (`SimTimeMs`). No `DateTime.Now`, no unseeded `Random`, no I/O inside `Decide`.
- The LLM only writes `Rationale` text, always behind `CachedRationaleProvider` with a template fallback.
- Safety layer (exclusion zone, envelope) is not an agent, never calls an LLM, and can only restrict.
- Evacuation and stop-work stay `DecisionType.HumanDecision`.
- Subjects live in `Subjects.cs`, payloads in `Payloads.cs`.

## Verifying without NuGet access

The Claude cloud workspace cannot reach nuget.org. Keep logic in package-free projects and verify with an offline runner:

- Build the package-free projects (`Contracts`, `Scenario`, `Agents.Core`, kernel, safety components) directly.
- Compile agent logic files plus the test files into a scratch console project together with a minimal xUnit shim (`Fact`, `Theory`, `InlineData`, the `Assert` methods in use; mark `NotNull` with `[NotNull]`) and run all `[Fact]` methods via reflection.
- Exclude files that need packages (NATS, YamlDotNet, Blazor). Those are verified by CI (`dotnet build && dotnet test`).

## Layout

- `src/Bahamut.Contracts` events, subjects, layout, bus abstraction, in-memory bus
- `src/Bahamut.Scenario` scenario model and compiler
- `src/Bahamut.Agents.Core` agent contract, host, replay, rationale providers
- `src/Bahamut.Bus.Nats`, `src/Bahamut.Simulator`, `src/Bahamut.Agents.*` hosts
- `scenarios/*.yaml` demo scripts; `tests/Bahamut.Tests` xUnit tests
