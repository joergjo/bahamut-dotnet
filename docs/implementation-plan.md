# Bahamut implementation plan

As of: 2026-11-18 · Target: management cut of the demo (acts 2–5, English, about 10 minutes)

The plan splits the demo into small increments. Each increment builds, has its own tests and ends with something that can be shown. This file keeps only what open increments need; how finished increments work is in the decision records (`docs/decisions/`) and the README.

## Workflow per increment

1. Pick the next open increment in the status list and check its dependencies. If it touches packages, run `dotnet outdated` first and use the latest stable versions.
2. Load the installed .NET and Agent Framework skills that match the work.
    - Before implementing an approach the plan suggests, check that it reaches the increment's goal. If it does not, ask the user before writing code (retrospective 10a–13, action 4).
3. Put logic in package-free projects first (`Contracts`, `Scenario`, `Agents.Core`, agent logic, `Presentation`). Only hosts, bus and UI depend on packages.
4. Write tests (xUnit v3 on Microsoft Testing Platform v2): unit tests for the logic, and extend the golden-log test from increment 1.
5. Verify:
    - With NuGet access: `dotnet build && dotnet test`.
    - Without NuGet (Claude cloud workspace): build the package-free projects and run the test files through the offline runner (see `CLAUDE.md`). CI on GitHub covers the rest.
6. Tick the increment in the status list, update `README.md` and its scenario table. Do this in the increment's own commits before opening the pull request, so the pull request needs no follow-up commit. The pull request description lists the README sections that changed, so the German translation can follow.
7. Do not change weights, thresholds or scenario timings without updating the golden log and noting it in the commit message.
8. When an increment is done, record how it works in a decision record (new, or "Implementation notes" in an existing one), not as a "Done" note here; remove its notes from this plan.

### Guardrails for every increment

- Decisions are deterministic only: rules, fixed routes, simulated time. The LLM only writes `Rationale` text, and never delays a decision (decision 0007).
- LLM access only via the Microsoft Agent Framework behind `IRationaleProvider`; the provider is selected by configuration in `ChatClientFactory` (decision 0001).
- Packages: latest stable versions, checked with `dotnet outdated`; versions only in `Directory.Packages.props`.
- The safety layer (exclusion zone controller, safety envelope) is not an agent, uses no LLM and can only restrict.
- Evacuation and stop-work remain `DecisionType.HumanDecision`; no code triggers them automatically, and nothing decides on a person's behalf in live mode (decision 0008).
- New subjects only in `Subjects.cs`, new payloads only in `Payloads.cs`.
- Everything in English: code, identifiers, output, UI text, tests, commit messages and documentation. `README.md` is the README to maintain; `README.de.md` is maintained by the user.

### Decision records

| No. | Topic | Increments |
| --- | --- | --- |
| 0001 | Agent Framework for rationales, prompts, rubric | 0b, 1b |
| 0002 | Deterministic kernel, event components, event-driven time | 1–3 |
| 0003 | Fleet commands, safety envelope, dispatch, loading point | 3–5, 10a |
| 0004 | Human decisions, crew withdrawal, shift planning | 7, 8 |
| 0005 | Kill switch, manual dispatch, cloud link | 9 |
| 0006 | Web UI, agent feed and mine map | 10, 11 |
| 0007 | Rationale timing: template now, model in the background, cache check | 10b |
| 0008 | Scripted vs. live decisions: actors, `--live-inbox` / `--live-panel`, gates, `sim.status`, inbox | 10c, 12 |
| 0009 | Simulator control (`--live-panel`, `sim.control`) and run reset in hosts | 13 |

Refer to future decision records by topic, not by number; the number is taken when the record is written.

Retrospectives: `docs/retros/` (latest: `increments-10a-13.md`).

### Working notes

- **New component:** implement `IEventComponent` (safety layer, world) or `IAgent<T>` in `Bahamut.Agents` (wrapped by `AgentComponent<T>`), register it in `DemoComponents` in the right group (world → safety → agents), add a live host (`ComponentHost` / `AgentHosting.RunAsync`), and describe its subjects in `EventText.Describe` (`Bahamut.Presentation`; used by the kernel table and the web feed). A new agent also goes into `Feed.AgentNames`; a new node or zone needs a position in `MapLayout`.
- **Golden log:** regenerate with `BAHAMUT_UPDATE_GOLDEN=1 dotnet test -- --filter-method "*golden_log"`, review the diff, and list the intended changes in the commit message. Adding a scripted event renumbers all later `sim-` ids and changes recommendation `inputHash`es (cached LLM rationales must be regenerated); check such diffs by remapping ids.
- **Prompts:** each agent's prompt is `src/Bahamut.Agents/Prompts/<agent>.prompt.txt` (embedded). Any text change needs a version bump and a new pinned hash in `RationaleQualityTests.PinnedPromptHashes`.
- **Rationale cache:** `dotnet run --project src/Bahamut.Demo.Kernel -- --check-cache` lists missing entries (exit code 2); it derives the keys from a kernel run, so new rationale-producing outputs need nothing extra (decision 0007).
- **Tests:** run one test with `dotnet test -- --filter-method "*Name"`; TRX via xUnit's `--report-xunit-trx` (`--report-trx` needs an extra package). The live LLM evaluation is opt-in (`BAHAMUT_LIVE_LLM=1`). Records compare list members by reference; assert fields, not whole records with lists. Verify key rules with a quick mutation check (break the rule, see the intended test fail, restore). Tests with background work must not assume a call is still pending when they look (a fast failure may already be done).
- **Live checks:** start `Bahamut.Safety.Host`, the agent hosts (`--no-llm`) and the simulator. Do not use `--fast` when agents must react before the next event (act 3). File-based probe apps (`dotnet run x.cs`) need `#:property PublishAot=false` because reflection-based JSON is off by default there.
- **Web UI:** run `dotnet run --project src/Bahamut.Web` (launch profile, Development, http://localhost:5080); with `--no-launch-profile` set `ASPNETCORE_ENVIRONMENT=Development`, or the CSS is missing. Start it before the scenario (no replay). Hosts start every run fresh (decision 0009); no restarts between runs. Visual checks work without a browser extension: headless Chrome with `--remote-debugging-port` driven by a small Node script over the DevTools protocol (Node 24 has `WebSocket`): open the page, wait for a selector's text, click, `Page.captureScreenshot` at 1920×1080. With `--no-pause`, T+12:00 (act 3) is about 35 s after the simulator starts.
- **Editing:** change files with unique anchors (the Edit tool, or one scripted replacement per anchor with a count check), never a blind replace-all; twice a second, unrelated place changed with it. When a test fails in concurrent code, check the test's own timing first (both failures in 10b and 13 were in the tests).
- **This machine** converts text files to CRLF on checkout (`core.autocrlf`); keep a file's existing line endings when editing. The golden file is LF via `.gitattributes`.
- **gemma4:26b** needs reasoning off (`think: false`, set by the provider) and is not byte-reproducible across runs on Ollama's MLX runner; stage runs rely on the rationale cache.

## Overview

| No. | Increment | Result | Depends on | Act |
| --- | --- | --- | --- | --- |
| 0–13a | Finished | See "Finished increments" | – | – |
| 13b | Stage polish | Stage pages read right from the back of the room; no stale value shown as current | 13a | all |
| 14 | Stage operation | One start command, rationale cache with the real model, rehearsal checklist, fallback video | 13b | – |
| 15 | Methane scenario | Second script for follow-up questions | 4 | reserve |
| 16 | Effects and clock ticks | Approvals with an effect, a person's dispatch command, lifting halts, clock ticks | 14 | reserve |

## Open increments

### 13b · Stage polish

- **Goal:** Nothing on the stage pages reads wrong from the back of a room (retrospective 10a–13, action 1).
- **Scope:**
    - Map: after crew-a's withdrawal, section-4 shows its last reported score (0.90) while Safety Risk's internal score is 0.70, because `risk.zone` is published on level change only. Do not show a stale score as current: e.g. show the level only, or mark the score with the time it was reported. Changing when Safety Risk publishes would change the golden log; prefer a presentation fix.
    - Review feed, map, inbox and panel at 1920×1080 in a full browser-driven run (decision 0009's flow) for anything else misleading or unreadable at projector distance; fix what is small, list the rest in this plan.
- **Acceptance:** Presentation-only changes with tests in `Bahamut.Presentation`; golden log unchanged; screenshots of every page at act 2, 4 and 5 reviewed.

### 14 · Stage operation

- **Scope:**
    - One start command for NATS, agents, simulator (with `--live-inbox --live-panel`) and UI (script or .NET Aspire); the UI starts before the simulator (no replay).
    - A pre-run with gemma4:26b that fills the rationale cache, followed by `--check-cache` (retrospective 10a–13, action 2). The local cache currently holds 5 of 6 texts (shift planning is missing).
    - Rehearsal checklist (action 3): start order; approve in the inbox at the gate (T+15:00), not during the act 2 pause, or the decision carries an earlier time and may miss the cache (decision 0008); what to do when a gate is skipped (nothing is decided; press Reset and start again); how to recover from a crashed host.
    - Fallback video.
- **Acceptance:** Cold start to demo-ready in under 2 minutes on the MacBook; the demo runs fully offline; the start command runs `--check-cache` and warns when the cache is incomplete; one full browser-driven run with the real model (not `--no-llm`) shows the model's texts from the cache in feed and inbox.
- **Notes:**
    - Pre-run: one scripted run at normal pace with the model (not `--fast`, which outruns the agents), then `--check-cache` (decision 0007). Cache keys are model + prompt version + input hash; any scenario or prompt change invalidates them. Six texts for the main scenario.
    - Hosts: `Bahamut.Safety.Host`, `Bahamut.Agents.SafetyRisk`, `Bahamut.Agents.FleetDispatch`, `Bahamut.Agents.Maintenance`, `Bahamut.Agents.ShiftPlanning`, `Bahamut.Simulator`, `Bahamut.Web`. On Ctrl+C agent hosts wait for pending model calls (`Llm:ShutdownTimeoutSeconds`). Hosts stay up across runs (decision 0009); the simulator in panel mode stays up too and ignores stdin when it is redirected, so a start script can launch it in the background.
    - The pre-run can be driven by the panel or by a scripted run without `--live-panel`; a scripted run exits when the scenario ends, panel mode does not.
    - The web UI must be started with the Development environment or published, or its CSS is missing (decision 0006).

### 15 · Methane scenario

- **Scope:** `scenarios/methane-section-2.yaml`, gas payload and rules in Safety Risk and the exclusion zone controller, TARP levels as in the schema from the earlier design work.
- **Acceptance:** Its own golden log; the main scenario is unchanged.

### 16 · Effects and clock ticks (reserve)

- **Goal:** Close the open debts of both retrospectives (10a–13, action 8) once the show is safe.
- **Scope (to be cut down when picked up):**
    - Approvals with an effect: fleet recommendation ("Manual dispatch") needs a person's dispatch command (subject and payload, an approved `FleetCommand` not proposed by `fleet-dispatch`, decision 0005); maintenance windows and shift rosters could change the simulated world or stay logged.
    - Lifting a `fleet.halt` (today permanent, decision 0003).
    - Clock ticks in the live simulator so trucks move and locks release without scripted events (decision 0002); keep them out of the kernel's golden log or change it on purpose.
- **Acceptance:** to be set with the scope; the inbox's effect table (decision 0008) updated for every item that gains an effect.

## Finished increments

| No. | Increment | Recorded in |
| --- | --- | --- |
| 0 | Baseline and CI | README (continuous integration) |
| 0b | Agent Framework for rationales | 0001 |
| 1b | Rationale quality | 0001, README (rationale prompts and quality) |
| 1 | Deterministic demo kernel | 0002 |
| 2 | Exclusion zone controller (X1–X3) | 0002, README |
| 3 | Fleet and routes in the simulator | 0002, 0003 |
| 4 | Safety envelope (E1–E5) | 0003, README |
| 5 | Fleet dispatch agent | 0003, README |
| 6 | Maintenance trigger agent | README (maintenance) |
| 7 | Human decision flow | 0004 |
| 8 | Shift planning agent | 0004 |
| 9 | Control and resilience (E6, manual dispatch, cloud link) | 0005 |
| 10 | Blazor scaffold and agent feed | 0006 |
| 10a | Re-plan loading point | 0003 |
| 10b | Rationale latency | 0007 |
| 10c | Plan cleanup and decision 0008 | 0008 |
| 11 | Mine map | 0006, README (mine map) |
| 12 | Safety officer inbox | 0008, README (safety officer inbox) |
| 13 | Presenter panel | 0009, README (presenter panel) |
| 13a | Retrospective of 10a–13 | `docs/retros/increments-10a-13.md`; actions in this plan |

## Status

- [x] 0 Baseline and CI
- [x] 0b Agent Framework for rationales
- [x] 1b Rationale quality
- [x] 1 Deterministic demo kernel
- [x] 2 Exclusion zone controller
- [x] 3 Fleet and routes in the simulator
- [x] 4 Safety envelope
- [x] 5 Fleet dispatch agent
- [x] 6 Maintenance trigger agent
- [x] 7 Human decision flow
- [x] 8 Shift planning agent
- [x] 9 Control and resilience
- [x] 10 Blazor scaffold and agent feed
- [x] 10a Re-plan loading point
- [x] 10b Rationale latency
- [x] 10c Plan cleanup and decision 0008
- [x] 11 Mine map
- [x] 12 Safety officer inbox
- [x] 13 Presenter panel
- [x] 13a Retrospective
- [ ] 13b Stage polish
- [ ] 14 Stage operation
- [ ] 15 Methane scenario
- [ ] 16 Effects and clock ticks
