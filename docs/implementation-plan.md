# Bahamut implementation plan

As of: 2026-11-18 · Target: management cut of the demo (acts 2–5, English, about 10 minutes)

The plan splits the demo into small increments. Each increment builds, has its own tests and ends with something that can be shown. This file keeps only what open increments need; how finished increments work is in the decision records (`docs/decisions/`) and the README.

## Workflow per increment

1. Pick the next open increment in the status list and check its dependencies. If it touches packages, run `dotnet outdated` first and use the latest stable versions.
2. Load the installed .NET and Agent Framework skills that match the work.
3. Put logic in package-free projects first (`Contracts`, `Scenario`, `Agents.Core`, agent logic, `Presentation`). Only hosts, bus and UI depend on packages.
4. Write tests (xUnit v3 on Microsoft Testing Platform v2): unit tests for the logic, and extend the golden-log test from increment 1.
5. Verify:
    - With NuGet access: `dotnet build && dotnet test`.
    - Without NuGet (Claude cloud workspace): build the package-free projects and run the test files through the offline runner (see `CLAUDE.md`). CI on GitHub covers the rest.
6. Tick the increment in the status list, update `README.md` and its scenario table. Do this in the increment's own commits before opening the pull request, so the pull request needs no follow-up commit.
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
| 0006 | Web UI and agent feed | 10 |
| 0007 | Rationale timing: template now, model in the background, cache check | 10b |
| 0008 | Scripted vs. live decisions: actors, `--live-inbox` / `--live-panel`, gates, `sim.status` | 10c → 12, 13 |

Retrospectives: `docs/retros/` (latest: `increments-0-10.md`).

### Working notes

- **New component:** implement `IEventComponent` (safety layer, world) or `IAgent<T>` in `Bahamut.Agents` (wrapped by `AgentComponent<T>`), register it in `DemoComponents` in the right group (world → safety → agents), add a live host (`ComponentHost` / `AgentHosting.RunAsync`), and describe its subjects in `EventText.Describe` (`Bahamut.Presentation`; used by the kernel table and the web feed). A new agent also goes into `Feed.AgentNames`.
- **Golden log:** regenerate with `BAHAMUT_UPDATE_GOLDEN=1 dotnet test -- --filter-method "*golden_log"`, review the diff, and list the intended changes in the commit message. Adding a scripted event renumbers all later `sim-` ids and changes recommendation `inputHash`es (cached LLM rationales must be regenerated); check such diffs by remapping ids.
- **Prompts:** each agent's prompt is `src/Bahamut.Agents/Prompts/<agent>.prompt.txt` (embedded). Any text change needs a version bump and a new pinned hash in `RationaleQualityTests.PinnedPromptHashes`.
- **Rationale cache:** `dotnet run --project src/Bahamut.Demo.Kernel -- --check-cache` lists missing entries (exit code 2); it derives the keys from a kernel run, so new rationale-producing outputs need nothing extra (decision 0007).
- **Tests:** run one test with `dotnet test -- --filter-method "*Name"`; TRX via xUnit's `--report-xunit-trx` (`--report-trx` needs an extra package). The live LLM evaluation is opt-in (`BAHAMUT_LIVE_LLM=1`). Records compare list members by reference; assert fields, not whole records with lists. Verify key rules with a quick mutation check (break the rule, see the intended test fail, restore). Tests with background work must not assume a call is still pending when they look (a fast failure may already be done).
- **Live checks:** start `Bahamut.Safety.Host`, the agent hosts (`--no-llm`) and the simulator. Do not use `--fast` when agents must react before the next event (act 3). File-based probe apps (`dotnet run x.cs`) need `#:property PublishAot=false` because reflection-based JSON is off by default there.
- **Web UI:** run `dotnet run --project src/Bahamut.Web` (launch profile, Development, http://localhost:5080); with `--no-launch-profile` set `ASPNETCORE_ENVIRONMENT=Development`, or the CSS is missing. Start it before the scenario (no replay). Agent and safety hosts keep state across scenario runs: restart them before playing again. Visual checks work without a browser extension: headless Chrome with `--remote-debugging-port` driven by a small Node script over the DevTools protocol (Node 24 has `WebSocket`): open the page, wait for a selector's text, click, `Page.captureScreenshot` at 1920×1080.
- **This machine** converts text files to CRLF on checkout (`core.autocrlf`); keep a file's existing line endings when editing. The golden file is LF via `.gitattributes`.
- **gemma4:26b** needs reasoning off (`think: false`, set by the provider) and is not byte-reproducible across runs on Ollama's MLX runner; stage runs rely on the rationale cache.

## Overview

| No. | Increment | Result | Depends on | Act |
| --- | --- | --- | --- | --- |
| 0–10c | Finished | See "Finished increments" | – | – |
| 11 | Mine map | SVG plan with zone colours, vehicles, crews | 10, 10a, 3 | all |
| 12 | Safety officer inbox | Approve or reject recommendations; `--live-inbox` | 10, 7, 10c | 4 |
| 13 | Presenter panel | Start, continue, kill switch, cloud, reset; `--live-panel` | 10, 9, 12 | all |
| 13a | Retrospective | Review of increments 10a–13 before stage operation | 13 | – |
| 14 | Stage operation | One start command, rationale cache, fallback-video checklist | 13a | – |
| 15 | Methane scenario | Second script for follow-up questions | 4 | reserve |

## Open increments

### 11 · Mine map

- **Scope:** Static SVG of the route graph; zones in TARP colours, locked zones hatched, trucks (autonomous and manned distinguishable), crews with headcount; rejected route briefly shown in red. Bahamut logo in the header.
- **Acceptance:** Map state model (package-free) with tests driven by the golden log; manual visual check at 1920×1080.
- **Notes:**
    - Put the map state model in `Bahamut.Presentation` next to `Feed`, and the page in `Bahamut.Web/Components/Pages` (global interactive; inject the singleton `Feed` or a sibling singleton fed by `FeedListener`, decision 0006).
    - The road graph (`MineLayout.Roads`) has lengths but no coordinates; the map needs its own layout.
    - `FleetState.Node` is the last node passed, updated only when events arrive (decision 0002). Show truck positions honestly as the last node passed rather than animating along roads. `LoadingPoint` follows a re-plan (decision 0003).
    - Trucks can be `halted` or `manual-dispatch` (decision 0005). At the end of the main scenario `truck-a` is stopped between section-1 and section-2 but reported at section-1, where the crews are; show it as stopped, not as working among the crews.

### 12 · Safety officer inbox

- **Scope:**
    - Inbox page: open items with TARP level, evidence (linked into the feed), rationale; buttons Approve and Reject (with an optional comment), publishing `HumanDecision` on `human.decision` with source `inbox`, stamped with the simulator's current time (decision 0008). "Ask" opens the item's evidence chain in the feed; it publishes nothing and calls no model.
    - Simulator: step actors on `ScheduledItem`, switch `--live-inbox` (safety-officer steps become gates), and `bahamut.sim.status` (`SimStatus`) as defined in decision 0008. Script runs without the switch are unchanged.
    - Web host: an `IEventBus` in DI for publishing (today `FeedListener` owns its connection), and a singleton that tracks the latest `sim.status`.
- **Items and what approving them does** (retrospective 0–10, action 3):

| Item | Subject | Approve | Reject |
| --- | --- | --- | --- |
| Withdraw crew | `risk.recommendation` | Effect: `CrewSimulator` withdraws the zone's crews (decision 0004) | Logged; Safety Risk does not recommend again at that level |
| Manual dispatch | `fleet.recommendation` | Logged only (no person's dispatch command exists) | Logged only |
| Maintenance window | `maint.window.proposed` | Logged only | Logged only |
| Shift roster | `shift.roster.proposed` | Logged only; flagged violations are shown | Logged only |

- **Acceptance:**
    - Each decision appears exactly once on the bus; decided items leave the inbox; a maintenance window that another one `supersedes` leaves it unanswered.
    - The inbox shows for each item whether approving it has an effect, as in the table.
    - With `--live-inbox`, the simulator waits at T+15:00 until the inbox decides `rec-section-4-orange-sim-0007`; approving there gives the kernel's decisions and input hashes (test against the in-memory bus), and `--check-cache` stays complete. Enter skips the gate without a decision.
    - Without the switch, the golden log and the scripted run are unchanged.
- **Notes:** `EventText.NeedsDecision` and `FeedEntry.NeedsDecision` already find these items, and feed rows carry `Evidence` ids to link to. `CrewSimulator` runs live inside the simulator (`LiveWorld`) and reacts to any `HumanDecision`, whatever its source. Show `sim.status` in the feed as control, hidden with sensor noise.

### 13 · Presenter panel

- **Scope:**
    - Simulator controllable over the bus: `bahamut.sim.control` (start, continue, speed, reset) and switch `--live-panel` (presenter steps become gates; pauses wait for the panel's continue), as defined in decision 0008.
    - Panel page: scenario start, continue at pauses and gates, cloud disconnect and reconnect, kill switch and resume per agent, reset. Kill switches publish `ControlCommand("kill"|"resume")` on `Subjects.KillSwitch(agent)`, cloud actions on `bahamut.control`, source `presenter-panel`, stamped with the simulator's time.
    - Reset reaches agent and safety hosts too (they keep state across runs today), or the panel restarts them; record the choice in a decision record.
- **Acceptance:** A complete run of acts 2–5 with `--live-inbox --live-panel`, using only the browser, no terminal; when the people make the scripted choices at the gates, the run's decisions match the kernel and the rationale cache is hit.
- **Notes:** There are no clock ticks (decision 0002): lock release and truck movement happen only when events arrive, and the simulator exits after the last scripted event, so later commands are not executed. Simulator control is the place to add ticks and keep the fleet running; ticks must not appear in the kernel's golden log unless intended. The feed already clears itself when a run starts (`sim-0001`).

### 13a · Retrospective

- **Scope:** Retrospective of increments 10a–13 in `docs/retros/`, before stage operation. Turn its actions into increments in this plan; actions that live only in the retrospective are not picked up by later sessions.

### 14 · Stage operation

- **Scope:** One start command for NATS, agents, simulator (with `--live-inbox --live-panel`) and UI (script or .NET Aspire); a pre-run that fills the rationale cache with gemma4:26b; checklist for rehearsals and the fallback video.
- **Acceptance:** Cold start to demo-ready in under 2 minutes on the MacBook; the demo runs fully offline; the start command runs `--check-cache` and warns when the cache is incomplete.
- **Notes:**
    - Pre-run: one scripted run at normal pace with the model (not `--fast`, which outruns the agents), then `--check-cache` (decision 0007). Cache keys are model + prompt version + input hash; any scenario or prompt change invalidates them. Six texts for the main scenario.
    - Hosts: `Bahamut.Safety.Host`, `Bahamut.Agents.SafetyRisk`, `Bahamut.Agents.FleetDispatch`, `Bahamut.Agents.Maintenance`, `Bahamut.Agents.ShiftPlanning`, `Bahamut.Simulator`, `Bahamut.Web`. On Ctrl+C agent hosts wait for pending model calls (`Llm:ShutdownTimeoutSeconds`).
    - The web UI must be started with the Development environment or published, or its CSS is missing (decision 0006).

### 15 · Methane scenario

- **Scope:** `scenarios/methane-section-2.yaml`, gas payload and rules in Safety Risk and the exclusion zone controller, TARP levels as in the schema from the earlier design work.
- **Acceptance:** Its own golden log; the main scenario is unchanged.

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
- [ ] 11 Mine map
- [ ] 12 Safety officer inbox
- [ ] 13 Presenter panel
- [ ] 13a Retrospective
- [ ] 14 Stage operation
- [ ] 15 Methane scenario
