# Bahamut implementation plan

As of: 2026-11-17 · Target: management cut of the demo (acts 2–5, English, about 10 minutes)

The plan splits the demo into small increments. Each increment builds, has its own tests and ends with something that can be shown. The order makes act 3 (agents coordinate, the envelope rejects a proposal) work early and leaves the UI for last.

## Workflow per increment

1. Pick the next open increment in the status list and check its dependencies. If it touches packages, run `dotnet outdated` first and use the latest stable versions.
2. Load the installed .NET and Agent Framework skills that match the work.
3. Put logic in package-free projects first (`Contracts`, `Scenario`, `Agents.Core`, agent logic). Only hosts, bus and UI depend on packages.
4. Write tests (xUnit v3 on Microsoft Testing Platform v2): unit tests for the logic, and extend the golden-log test from increment 1.
5. Verify:
    - With NuGet access: `dotnet build && dotnet test`.
    - Without NuGet (Claude cloud workspace): build the package-free projects and run the test files through the offline runner (see `CLAUDE.md`). CI on GitHub covers the rest.
6. Tick the increment in the status list, update `README.md` and its scenario table. Do this in the increment's own commits before opening the pull request, so the pull request needs no follow-up commit.
7. Do not change weights, thresholds or scenario timings without updating the golden log and noting it in the commit message.

### Guardrails for every increment

- Decisions are deterministic only: rules, fixed routes, simulated time. The LLM only writes `Rationale` text.
- LLM access only via the Microsoft Agent Framework behind `IRationaleProvider`; the provider is selected by configuration in `ChatClientFactory` (decision 0001).
- Packages: latest stable versions, checked with `dotnet outdated`; versions only in `Directory.Packages.props`.
- The safety layer (exclusion zone controller, safety envelope) is not an agent, uses no LLM and can only restrict.
- Evacuation and stop-work remain `DecisionType.HumanDecision`; no code triggers them automatically.
- New subjects only in `Subjects.cs`, new payloads only in `Payloads.cs`.
- Everything in English: code, identifiers, output, UI text, tests, commit messages and documentation. `README.md` is the README to maintain; `README.de.md` is maintained by the user.

### Working notes (from increments 0–10)

Architecture decisions: `docs/decisions/0002-deterministic-kernel-and-event-time.md`, `0003-fleet-commands-envelope-and-dispatch.md`, `0004-human-decisions-and-withdrawal.md`, `0005-kill-switch-and-cloud-link.md`, `0006-web-ui-and-agent-feed.md` and `0007-rationale-timing.md`. Retrospectives: `docs/retros/` (latest: `increments-0-10.md`, with actions for increments 11–13).

- **New component:** implement `IEventComponent` (safety layer, world) or `IAgent<T>` in `Bahamut.Agents` (wrapped by `AgentComponent<T>`), register it in `DemoComponents` in the right group (world → safety → agents), add a live host (`ComponentHost` / `AgentHosting.RunAsync`), and describe its subjects in `EventText.Describe` (`Bahamut.Presentation`; used by the kernel table and the web feed). A new agent also goes into `Feed.AgentNames`.
- **Golden log:** regenerate with `BAHAMUT_UPDATE_GOLDEN=1 dotnet test -- --filter-method "*golden_log"`, review the diff, and list the intended changes in the commit message. Adding a scripted event renumbers all later `sim-` ids and changes recommendation `inputHash`es (cached LLM rationales must be regenerated); check such diffs by remapping ids.
- **Prompts:** each agent's prompt is `src/Bahamut.Agents/Prompts/<agent>.prompt.txt` (embedded). Any text change needs a version bump and a new pinned hash in `RationaleQualityTests.PinnedPromptHashes`.
- **Tests:** run one test with `dotnet test -- --filter-method "*Name"`; TRX via xUnit's `--report-xunit-trx` (`--report-trx` needs an extra package). The live LLM evaluation is opt-in (`BAHAMUT_LIVE_LLM=1`). Records compare list members by reference; assert fields, not whole records with lists. Verify key rules with a quick mutation check (break the rule, see the intended test fail, restore).
- **Live checks:** start `Bahamut.Safety.Host`, the agent hosts (`--no-llm`) and the simulator. Use `--no-pause` or the pauses, not `--fast`, when agents must react before the next event (act 3). File-based probe apps (`dotnet run x.cs`) need `#:property PublishAot=false` because reflection-based JSON is off by default there.
- **Rationale timing (decision 0007):** agents never wait for the model. On a cache miss they publish the template text and the model fills the cache in the background; the next run shows the model's text. `dotnet run --project src/Bahamut.Demo.Kernel -- --check-cache` lists missing cache entries (exit code 2). A new rationale-producing output needs nothing extra: the check derives its keys from the kernel run.
- **Crew data:** the scenario's `members:` (id, qualification, hours worked at the scenario start) ride on the initial `crew.position` (`CrewPosition.Members`), so adding them did not shift any event id; `CrewSimulator` keeps them when it moves a crew.
- **Web UI:** run `dotnet run --project src/Bahamut.Web` (launch profile, Development, http://localhost:5080); with `--no-launch-profile` set `ASPNETCORE_ENVIRONMENT=Development`, or the CSS is missing. Start it before the scenario (no replay). Agent and safety hosts keep state across scenario runs: restart them before playing again. Visual checks work without a browser extension: headless Chrome with `--remote-debugging-port` driven by a small Node script over the DevTools protocol (Node 24 has `WebSocket`): open the page, wait for a selector's text, click, `Page.captureScreenshot` at 1920×1080.
- **This machine** converts text files to CRLF on checkout (`core.autocrlf`); keep a file's existing line endings when editing. The golden file is LF via `.gitattributes`.
- **gemma4:26b** needs reasoning off (`think: false`, set by the provider) and is not byte-reproducible across runs on Ollama's MLX runner; stage runs rely on the rationale cache.

## Overview

| No. | Increment | Result | Depends on | Act |
| --- | --- | --- | --- | --- |
| 0 | Baseline and CI | Build and tests pass on the Mac and in GitHub Actions | – | – |
| 0b | Agent Framework for rationales | Rationales via Agent Framework + Ollama, provider swappable by configuration | 0 | 2–4 |
| 1b | Rationale quality | Versioned prompts, rationales explain the combination, rubric and evaluation set | 0b | 2–4 |
| 1 | Deterministic demo kernel | All components in one process, golden-log test | 0 | all |
| 2 | Exclusion zone controller | Blast locks section-3, vehicles halt | 1 | 1, 2 |
| 3 | Fleet and routes in the simulator | Trucks on fixed routes, `fleet.state` events | 1 | 3 |
| 4 | Safety envelope | Checks proposals, rejects or approves | 2, 3 | 3 |
| 5 | Fleet dispatch agent | Re-plans; first route rejected, second approved | 4 | 3 |
| 6 | Maintenance trigger agent | Brings forward maintenance on fan-4b | 1 | 3 |
| 7 | Human decision flow | Approving the recommendation moves crew-a (replaces the script line) | 1 | 4 |
| 8 | Shift planning agent | Reassigns crew-a, flags a fatigue violation | 7 | 3, 4 |
| 9 | Control and resilience | Cloud disconnect, dispatch kill switch, fallback to manual | 5 | 5 |
| 10 | Blazor scaffold and agent feed | Live feed of all bus events in the browser | 1 | all |
| 10a | Re-plan loading point | `FleetState.LoadingPoint` follows a re-plan | 5 | 3 |
| 10b | Rationale latency | Live runs match the kernel without presenter waits | 7 | 3, 4 |
| 10c | Plan cleanup and decision 0008 | Lean plan; scripted vs. live decisions decided | 10 | – |
| 11 | Mine map | SVG plan with zone colours, vehicles, crews | 10, 10a, 3 | all |
| 12 | Safety officer inbox | Approve or reject recommendations | 10, 7 | 4 |
| 13 | Presenter panel | Start scenario, pauses, kill switch, cloud disconnect | 10, 9 | all |
| 13a | Retrospective | Review of increments 10a–13 before stage operation | 13 | – |
| 14 | Stage operation | One start command, rationale cache, fallback-video checklist | 13a | – |
| 15 | Methane scenario | Second script for follow-up questions | 4 | reserve |

## Increments in detail

### 0 · Baseline and CI

- **Goal:** The existing scaffold builds everywhere; Claude can verify results without NuGet access.
- **Scope:**
    - Git repository on GitHub, workflow `.github/workflows/ci.yml` (`dotnet build`, `dotnet test` on .NET 10 with Microsoft Testing Platform v2).
    - Bring all packages to the latest stable versions (`dotnet outdated`).
    - Fix any remaining errors from the first build on the Mac (the xUnit v3 cancellation-token findings are already fixed).
- **Acceptance:** CI green; `dotnet outdated` reports nothing to update; `dotnet run` of the simulator and Safety Risk against local NATS produces the recommendation for section-4.
- **Note:** With the repo on GitHub, Claude can attach it in later sessions and read CI results.

### 0b · Agent Framework for rationales

- **Goal:** LLM access through the Microsoft Agent Framework with Ollama, swappable to another provider (e.g. Microsoft Foundry) by configuration only. See `docs/decisions/0001-agent-framework-for-rationales.md`.
- **Scope:**
    - New project `Bahamut.Llm` with `ChatClientFactory` (`Llm:Provider`, model, endpoint, seed from configuration) returning `IChatClient`; only the `ollama` branch for now.
    - `AgentFrameworkRationaleProvider : IRationaleProvider`: Agent Framework agent with fixed instructions, stateless per call, no tools, temperature 0, fixed seed.
    - Wire it into the Safety Risk host behind `CachedRationaleProvider` with the template fallback; remove `OllamaRationaleProvider`.
- **Acceptance:**
    - Tests with a fake `IChatClient`: the provider sends temperature 0 and the seed, passes the prompt, returns the text and model tag; failures fall back to the template via the cache provider.
    - A test proves the factory is the only place that references provider-specific types (for example via a reflection or project-reference check).
    - With Ollama running, the scenario produces a cached gemma4:26b rationale; without Ollama it still runs with template text.

### 1b · Rationale quality

- **Goal:** Rationales explain *why* the signals add up to the TARP level, not just list them.
- **Depends on:** 0b.
- **Scope:**
    - Move rationale prompts out of agent code into versioned templates (one per agent), with a prompt version.
    - Include the prompt version in the rationale cache key, so a changed prompt never serves stale cached text.
    - Rework the Safety Risk prompt: explain how the signals interact, at most three sentences, no new facts, numbers or actions.
    - A small evaluation set (the main scenario's recommendation plus two variants) with a rubric: explains the combination, adds no facts, stays within length. Use the Agent Framework evaluation guidance from the installed skill where it fits.
- **Acceptance:** Changing the prompt version invalidates cached rationales (test); gemma4:26b output for the main scenario meets the rubric; the template fallback still works without a model.

### 1 · Deterministic demo kernel

- **Goal:** One process that runs the scenario and all components synchronously through a FIFO queue. It is the basis for all later tests, independent of NATS.
- **Depends on:** 0 only; can run in parallel with 0b.
- **Scope:** `Bahamut.Demo.Kernel` (package-free): registers components (`IAgent<T>` and the safety layer), processes events strictly in order, writes the log. Rationales via `TemplateRationaleProvider`.
- **Acceptance:** Golden-log test: the full event log of the main scenario is compared against a JSON Lines file under `tests/golden/`; two runs are byte-identical.
- **Demo evidence:** `dotnet run --project src/Bahamut.Demo.Kernel` prints the complete run as a table.

### 2 · Exclusion zone controller

- **Goal:** The deterministic safety layer from acts 1 and 2, explicitly not an agent.
- **Scope:** Component `Bahamut.Safety.ExclusionZone`. Rules:
    - X1: `blast.fired` → `zone.lock` for the zone (reason "blast re-entry"), released only after a time window (demo: 30 minutes simulated time).
    - X2: Seismic magnitude 1.5 or higher → `fleet.halt` for autonomous vehicles in the zone, immediately.
    - X3: No dependency on agent events; works only on sensor and blast data.
- **Acceptance:** Tests for X1–X3; in the golden log, lock and halt appear before any agent output at the same simulated time.

### 3 · Fleet and routes in the simulator

- **Goal:** Vehicles that dispatch can re-plan.
- **Scope:**
    - Extend `MineLayout` with a fixed route graph (nodes: zones, `decline`, `crusher`; fixed edges).
    - Scenario section `trucks:` with id, type (`autonomous` or `manned`), start zone, loading point.
    - The simulator publishes `fleet.state` per truck at start and on every state change; it only executes `fleet.cmd.approved` and `fleet.halt`.
- **Acceptance:** Compiler tests for `trucks:`; simulator logic ignores unapproved commands (test).

### 4 · Safety envelope

- **Goal:** The central component of act 3: agents propose, the envelope decides.
- **Scope:** Component `Bahamut.Safety.Envelope`; reads `zone.lock`, `risk.zone`, `crew.position`, `fleet.state` and checks `fleet.cmd.proposed`. Rules:
    - E1: No route through locked zones.
    - E2: No autonomous vehicle into a zone at orange or above.
    - E3: No autonomous route through zones adjacent to a zone at orange or above (demo rule, hits `section-5-ramp`).
    - E4: Fail-safe: reject when current zone data is missing.
    - E5: The envelope never issues its own driving commands; it only publishes `envelope.verdict` (with the violated rule) and, on approval, `fleet.cmd.approved`.
- **Acceptance:** One test per rule; a property test over all routes of the graph: no approval violates E1–E3.

### 5 · Fleet dispatch agent (L3)

- **Goal:** Visible coordination: dispatch reacts to the risk assessment and re-plans within the envelope.
- **Scope:** Agent `fleet-dispatch`. On `risk.zone` at orange or above, or on `zone.lock`, affected autonomous trucks are re-planned. Route choice: shortest fixed route first; on an `envelope.verdict` rejection, the next route. Rationale text for re-plans.
- **Acceptance:** The golden log shows in act 3: proposal via `section-5-ramp` → rejection (E3) → second proposal → approval. At most three attempts, then the truck halts and dispatch recommends "manual dispatch".

### 6 · Maintenance trigger agent (L3)

- **Goal:** A second agent that uses the same situation differently.
- **Scope:** Agent `maintenance`. Rule: rising vibration on a fan → propose a maintenance window; if the zone is at orange or above and empty, bring the window forward to now. Output `maint.window.proposed` with rationale.
- **Acceptance:** Tests for the normal and the brought-forward window; the golden log contains the proposal after crew-a has withdrawn.
- **Notes from earlier increments:** fan-4b vibration arrives at T+11:30, crew-a leaves section-4 at T+15:00. Section-4 stays orange after that (score 0.70) and Safety Risk publishes `risk.zone` only on level changes, so the agent must track zone level and crew positions itself.

### 7 · Human decision flow

- **Goal:** Act 4 becomes real: the safety officer's approval triggers the withdrawal.
- **Scope:** Payload `HumanDecision` (recommendation id, `approved` or `rejected`, role, comment). The simulator responds to approved withdrawal recommendations with `crew.position`. In the scenario, a `decision:` step replaces the current script line so kernel runs stay deterministic; live, the decision comes from the inbox (increment 12).
- **Acceptance:** Test: no withdrawal without approval; a rejected recommendation is logged and Safety Risk does not recommend again at the same level.
- **Notes from earlier increments:** recommendations come on two subjects, `risk.recommendation` (`RiskRecommendation`, id e.g. `rec-section-4-orange-sim-0007`) and `fleet.recommendation` (`FleetRecommendation`, "Manual dispatch"); both are `HumanDecision`. `bahamut.human.decision` exists in `Subjects.cs`, its payload does not yet. Safety Risk already avoids repeat recommendations via `ZoneFacts.RecommendedAt` (reset below orange). The withdrawal executor fits as a world component next to `FleetSimulator` (live wiring like `LiveFleet`). Replacing the scripted `crew.position` at T+15:00 changes ids (see working notes).

### 8 · Shift planning agent (L2)

- **Goal:** The conflict from act 3: re-planning runs into a fatigue rule.
- **Scope:** Scenario section with people per crew (id, qualification, hours worked so far). Agent `shift-planning` proposes a reassignment after the withdrawal and flags violations (demo rule: at most 10 hours per shift). Recommendation only.
- **Acceptance:** Tests for the reassignment and exactly one flagged violation in the main scenario.
- **Notes from earlier increments:** `MaintenanceAgent` assumes shifts of 8 simulated hours starting at T+00:00 (`MaintenanceAgent.ShiftLength`); keep shift boundaries consistent or move the constant to a shared place.
- **Done:** the shift pattern moved to `ShiftCalendar` (Contracts), used by maintenance and shift planning. Withdrawal = a crew leaving a zone at orange or above; target = nearest open mining section without autonomous trucks in it or heading to it; fatigue = hours at scenario start + time since the crew was first seen, until the next shift change, above 10 h. Main scenario: crew-a stays in section-1 until T+08:00, one violation (the fitter, 10.6 h).

### 9 · Control and resilience

- **Goal:** Act 5: failures do not change safety.
- **Scope:**
    - `cloud.disconnect` and `cloud.reconnect`: a "cloud sync" stub that only reports its status; no agent depends on it.
    - Kill switch for `fleet-dispatch`: the envelope discards this agent's open proposals; trucks stay halted, status "manual dispatch".
    - Kill switch as a scenario step (`action: kill`, `target: fleet-dispatch`) so the kernel replays it deterministically.
- **Acceptance:** Test: after the kill switch, no more approvals for dispatch proposals; exclusion zone and envelope work unchanged.
- **Notes from earlier increments:** `AgentComponent` already honours `bahamut.control.killswitch.<agent>` (kill/resume) by suppressing output. The envelope judges each proposal immediately and keeps no open proposals; it currently ignores control and kill-switch events (a test asserts this for its own kill switch), so "discard this agent's proposals" means reading other agents' kill switches. The compiler maps `action:` steps to `bahamut.control`, not to the kill-switch subject. Dispatch never halts trucks itself; its give-up path is a stop command plus a "Manual dispatch" recommendation (decision 0003).
- **Done:** decision 0005. `kill`/`resume` steps (with `target`) go on the agent's kill-switch subject; unknown actions fail to compile. Envelope rule E6 rejects every proposal of a switched-off agent (in-flight proposals). In the world, `FleetSimulator` puts autonomous trucks into `TruckStatus.ManualDispatch` when `fleet-dispatch` is killed; they then ignore dispatch's commands, even after resume. `CloudLinkSimulator` (`cloud-link`) publishes `cloud.status` on change; nothing reads it. Main scenario: kill step at T+20:30 after the act 5 pause (appended, no id shift); `truck-a` ends in manual dispatch at section-1.

### 10 · Blazor scaffold and agent feed

- **Goal:** First visible interface.
- **Scope:** Project `Bahamut.Web` (Blazor Server); a background service subscribes to `bahamut.>` and fans events out to the pages. Feed: time, source, subject, short text, expandable rationale; filter for sensor noise; active agent highlighted.
- **Acceptance:** The feed shows the complete scenario run live; presentation logic (short texts, filters) as package-free classes with tests.
- **Notes from earlier increments:** kill-switch subjects are dynamic (`Subjects.IsKillSwitch`); `EventLog.Describe` handles them and `cloud.status`. `EventLog.Describe` and the rationale rows in `EventLog.ToTable` (kernel) already produce short texts per subject; move them to a shared package-free place rather than duplicating.
- **Done:** decision 0006. `Bahamut.Presentation` (package-free): `EventText` (moved from `EventLog`) and the feed model (`Feed`, `FeedFilter`, categories, tones, agent activity, run reset at `sim-0001`). `Bahamut.Web`: global Interactive Server, `FeedListener` fills a singleton `Feed`, page `/` shows it newest first with a sensor-noise filter, source filter, agent chips and expandable rationale/evidence. Tests drive the feed with the kernel's main run; the listener is tested against the in-memory bus.

### 10a · Re-plan loading point

- **Goal:** After a re-plan, the fleet state names the loading point the truck is actually heading to (retrospective 0–10, action 1).
- **Scope:** Update `FleetState.LoadingPoint` when an approved command changes a truck's destination (decision 0003). Kept separate from the map so the golden-log diff stays reviewable.
- **Acceptance:** Test for a re-planned truck; golden log regenerated, intended changes listed in the commit message; decision 0003 and the README's known limitations updated.
- **Done:** see decision 0003 (consequences). Golden log: only `truck-a`'s `loadingPoint` in fleet-sim-0003/0005/0006 changed; no ids or input hashes moved, so the rationale cache stays valid.

### 10b · Rationale latency

- **Goal:** A live run with a model matches the kernel without the presenter waiting at T+12:00 (retrospective 0–10, action 4).
- **Scope:** Choose and record the approach in a decision record. (The originally suggested fixes, publishing rationale-free outputs first and holding approvals in `CrewSimulator`, did not cover fleet dispatch's own proposals.)
- **Acceptance:** Kernel golden log unchanged (or intended changes listed); a test with a slow fake rationale provider shows that downstream components see the decision-relevant outputs in kernel order; README pre-generation instructions and known limitations updated.
- **Done:** decision 0007. `BackgroundRationaleProvider`: template now, model fills the cache in the background, hosts drain pending calls on shutdown (`Llm:ShutdownTimeoutSeconds`). `RationaleCacheCheck` / `--check-cache` derives the expected keys from a kernel run. Golden log unchanged. The two narrow fixes were not implemented.

### 10c · Plan cleanup and decision 0008

- **Goal:** Each session reads less, and increments 12 and 13 start from a settled design (retrospective 0–10, actions 2 and 5).
- **Scope:**
    - Move the "Done" notes of finished increments into the matching decision records; keep in the plan only what open increments need.
    - Decision record 0008 "Scripted vs. live decisions" (0007 went to rationale timing in 10b): how the scripted `decision:` step and the kill step at T+20:30 coexist with the inbox (12) and the presenter panel (13), e.g. a simulator switch that skips scripted human and presenter steps.
    - Adjust the scope and acceptance of 12 and 13 to decision 0008.
- **Acceptance:** Docs only, no code changes; plan and decision records consistent.

### 11 · Mine map

- **Scope:** Static SVG of the route graph; zones in TARP colours, locked zones hatched, trucks (autonomous and manned distinguishable), crews with headcount; rejected route briefly shown in red. Bahamut logo in the header.
- **Acceptance:** Map state model (package-free) with tests driven by the golden log; manual visual check at 1920×1080.
- **Notes from earlier increments:** put the map state model in `Bahamut.Presentation` next to `Feed`, and the page in `Bahamut.Web/Components/Pages` (global interactive; inject the singleton `Feed` or a sibling singleton fed by `FeedListener`). The road graph has lengths but no coordinates; the map needs its own layout. `FleetState.Node` is the last node passed (no position along a road), updated only when events arrive. `FleetState.LoadingPoint` follows a re-plan since 10a (route ending in a loading zone; decision 0003). Show truck positions honestly as the last node passed rather than animating along roads. Trucks have a new status `manual-dispatch` (decision 0005); at the end of the main scenario `truck-a` is stopped between section-1 and section-2 but reported at section-1, where the crews are.

### 12 · Safety officer inbox

- **Scope:** Open recommendations with TARP level, evidence (linked into the feed), rationale; buttons Approve, Reject, Ask; publishes `human.decision`.
- **Acceptance:** A decision appears exactly once on the bus; handled recommendations leave the inbox.
- **Notes from earlier increments:** `EventText.NeedsDecision` and `FeedEntry.NeedsDecision` already find these items, and feed rows carry `Evidence` ids to link to. The web host only reads the bus so far; publishing a decision needs an `IEventBus` in DI (today `FeedListener` owns its connection). Three kinds of items need a person: `risk.recommendation`, `fleet.recommendation` ("Manual dispatch") and `maint.window.proposed` (`MaintenanceWindow`, `HumanDecision`; a brought-forward window `supersedes` the earlier one, which should leave the inbox). Nothing approves maintenance windows yet. Since increment 9 trucks can be in `manual-dispatch`; only an approved command from someone other than `fleet-dispatch` moves them again, and no subject or payload for a person's dispatch command exists yet. Since increment 8 there is a fourth kind: `shift.roster.proposed` (`ShiftRosterProposal`, with flagged `Violations`); approving it does nothing yet either. Since increment 7 the inbox only has to publish `HumanDecision` (decision 0004): approved risk recommendations already move crews via `CrewSimulator`, live inside the simulator (`LiveWorld`); approvals of fleet recommendations and maintenance windows still do nothing. The scenario's scripted `decision:` step will compete with a live inbox decision; consider a simulator switch to skip scripted decisions.
- **From the retrospective 0–10 (action 3):** for every kind of item, state in the acceptance whether approving it has an effect or is only logged.

### 13 · Presenter panel

- **Scope:** Simulator controllable over the bus (`bahamut.sim.control`: start, continue, speed); panel with scenario start, continue at pauses, cloud disconnect, kill switch per agent, reset.
- **Acceptance:** A complete run of acts 2–5 using only the panel, no terminal.
- **Notes from earlier increments:** agent and safety hosts keep their state across scenario runs, so "reset" must reach them too (or restart them); the feed already clears itself when a run starts (`sim-0001`). There are no clock ticks (decision 0002): lock release and truck movement happen only when events arrive, and the simulator exits after the last scripted event, so later commands are not executed. Simulator control is the place to add ticks and keep the fleet running. `bahamut.sim.control` is not in `Subjects.cs` yet. The panel's kill switch must publish `ControlCommand("kill"|"resume", agent)` on `Subjects.KillSwitch(agent)` and cloud actions on `bahamut.control` (as the compiler does); the scripted kill step at T+20:30 will compete with it, like the scripted decision with the inbox.

### 13a · Retrospective

- **Scope:** Retrospective of increments 10a–13 in `docs/retros/`, before stage operation. Turn its actions into increments in this plan; actions that live only in the retrospective are not picked up by later sessions.

### 14 · Stage operation

- **Scope:** One start command for NATS, agents, simulator and UI (script or .NET Aspire); a pre-run that fills the rationale cache with gemma4:26b; checklist for rehearsals and the fallback video.
- **Acceptance:** Cold start to demo-ready in under 2 minutes on the MacBook; the demo runs fully offline.
- **Notes from earlier increments:** the pre-run must use the same pacing as the show (not `--fast`): with `--fast`, dispatch sees trucks further along, so its proposals (and their input hashes) differ from the show run and the cache misses them. Cache keys are model + prompt version + input hash; any scenario or prompt change invalidates them. Hosts: `Bahamut.Safety.Host`, `Bahamut.Agents.SafetyRisk`, `Bahamut.Agents.FleetDispatch`, `Bahamut.Agents.Maintenance`, `Bahamut.Agents.ShiftPlanning`, `Bahamut.Simulator`. The web UI must be started with the Development environment or published, or its CSS is missing (decision 0006). The cache for the main scenario has six texts (see README). Since 10b the pre-run is one normal run with the model (no waiting at T+12:00), then `--check-cache` (decision 0007); the start command should run that check and refuse or warn when the cache is incomplete.

### 15 · Methane scenario

- **Scope:** `scenarios/methane-section-2.yaml`, gas payload and rules in Safety Risk and the exclusion zone controller, TARP levels as in the schema from the earlier design work.
- **Acceptance:** Its own golden log; the main scenario is unchanged.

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
- [ ] 10c Plan cleanup and decision 0007
- [ ] 11 Mine map
- [ ] 12 Safety officer inbox
- [ ] 13 Presenter panel
- [ ] 13a Retrospective
- [ ] 14 Stage operation
- [ ] 15 Methane scenario

Done before this plan: contracts, scenario compiler, agent core with rationale cache, NATS bus, simulator, Safety Risk agent, 23 tests.
