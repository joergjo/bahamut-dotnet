# Bahamut implementation plan

As of: 2026-11-19 · Target: management cut of the demo (acts 2–5, English, about 10 minutes)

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
| 0010 | Stage operation: `scripts/demo.sh`, browser-driven stage run, fallback video | 14 |
| 0011 | Methane scenario: gas payload, methane TARP, rule X4, `--scenario`, its stage run | 15, 17 |
| 0012 | Dispatch by hand (controller commands, inbox dispatch items) and lifting halts (rule X5) | 16 |
| 0013 | Simulated clock: compiled ticks, kernel and live alike, an hour after the script | 18 |

Refer to future decision records by topic, not by number; the number is taken when the record is written.

Retrospectives: `docs/retros/` (latest: `increments-10a-13.md`).

### Working notes

- **New component:** implement `IEventComponent` (safety layer, world) or `IAgent<T>` in `Bahamut.Agents` (wrapped by `AgentComponent<T>`), register it in `DemoComponents` in the right group (world → safety → agents), add a live host (`ComponentHost` / `AgentHosting.RunAsync`), and describe its subjects in `EventText.Describe` (`Bahamut.Presentation`; used by the kernel table and the web feed). A new agent also goes into `Feed.AgentNames`; a new node or zone needs a position in `MapLayout`.
- **Golden log:** built from `ScenarioCompiler.Schedule` (compile plus clock ticks, decision 0013): it includes the hour after the script, but not the ticks themselves. One per built-in scenario (`tests/golden/<scenario>.jsonl`; a new scenario also needs a `BuiltInScenarios` entry and an `InlineData` line in the golden-log and YAML tests, decision 0011). Regenerate with `BAHAMUT_UPDATE_GOLDEN=1 dotnet test -- --filter-method "*golden_log"`, review the diff, and list the intended changes in the commit message. Adding a scripted event renumbers all later `sim-` ids and changes recommendation `inputHash`es (cached LLM rationales must be regenerated); check such diffs by remapping ids.
- **Prompts:** each agent's prompt is `src/Bahamut.Agents/Prompts/<agent>.prompt.txt` (embedded). Any text change needs a version bump and a new pinned hash in `RationaleQualityTests.PinnedPromptHashes`.
- **Rationale cache:** `dotnet run --project src/Bahamut.Demo.Kernel -- --check-cache` lists missing entries (exit code 2); it derives the keys from a kernel run, so new rationale-producing outputs need nothing extra (decision 0007).
- **Tests:** run one test with `dotnet test -- --filter-method "*Name"`; TRX via xUnit's `--report-xunit-trx` (`--report-trx` needs an extra package). The live LLM evaluation is opt-in (`BAHAMUT_LIVE_LLM=1`). Records compare list members by reference; assert fields, not whole records with lists. Verify key rules with a quick mutation check (break the rule, see the intended test fail, restore). Tests with background work must not assume a call is still pending when they look (a fast failure may already be done).
- **Live checks:** first make sure nobody else's stack is running: no `Bahamut.*` processes (`ps`) and port 5080 free (`lsof -iTCP:5080 -sTCP:LISTEN`). The user runs the demo on the same machine and NATS; joining their bus doubles every event and sends your clicks to their simulator (happened in 13b). If something runs, ask, or use an isolated stack (NATS in a container on another port via `NATS_URL`, web on another port via `ASPNETCORE_URLS`). Stop only your own processes, by PID. Then start `Bahamut.Safety.Host`, the agent hosts (`--no-llm`) and the simulator, or the whole stack with `scripts/demo.sh start --no-llm` (it refuses when another stack runs and stops only what it started). `node scripts/stage-run.mjs [--scenario=name] [--shots=dir] [--allow-template]` plays a whole show in headless Chrome and checks the rationales (decision 0010); after a change to the UI or the scenario, play it twice in a row (a second run once differed, increment 14). Do not use `--fast` when agents must react before the next event (act 3). File-based probe apps (`dotnet run x.cs`) need `#:property PublishAot=false` because reflection-based JSON is off by default there.
- **Web UI:** run `dotnet run --project src/Bahamut.Web` (launch profile, Development, http://localhost:5080); with `--no-launch-profile` set `ASPNETCORE_ENVIRONMENT=Development`, or the CSS is missing. Start it before the scenario (no replay). Hosts start every run fresh (decision 0009); no restarts between runs. Visual checks work without a browser extension: headless Chrome with `--remote-debugging-port` driven by a small Node script over the DevTools protocol (Node 24 has `WebSocket`): open the page, wait for a selector's text, click, `Page.captureScreenshot` at 1920×1080. With `--no-pause`, T+12:00 (act 3) is about 35 s after the simulator starts.
- **Editing:** change files with unique anchors (the Edit tool, or one scripted replacement per anchor with a count check), never a blind replace-all; twice a second, unrelated place changed with it. When a test fails in concurrent code, check the test's own timing first (both failures in 10b and 13 were in the tests).
- **This machine** converts text files to CRLF on checkout (`core.autocrlf`); keep a file's existing line endings when editing. The golden file is LF via `.gitattributes`.
- **gemma4:26b** needs reasoning off (`think: false`, set by the provider) and is not byte-reproducible across runs on Ollama's MLX runner; stage runs rely on the rationale cache.

## Overview

| No. | Increment | Result | Depends on | Act |
| --- | --- | --- | --- | --- |
| 0–18 | Finished | See "Finished increments" | – | – |
| 18a | Remove the cloud link | Act 5 is the kill switch only; no cloud stub, subject or panel card | 18 | 5 |
| 18b | Control room view | One page for the show: header controls, agent strip with kill switches, large map, inbox and agent activity in one column | 18a | 2–5 |
| 18c | Agent provenance and map callouts | Agent, model text, safety layer and people look different everywhere; agent callouts and envelope verdicts on the map | 18b | 2–5 |
| 18d | Living map | Trucks move along roads, events animate, act caption on the map | 18b | 2–5 |
| 19 | People geofence (E7, X6) | No autonomous truck enters or stays in a zone with people; act 3 ends in manual dispatch | 18c | 3, 5 |
| 20 | Fail-safe on stale or missing safety inputs | Killed or silent Safety Risk and a missing safety heartbeat make autonomous traffic fail safe | 19 | 5 |
| 21 | People start stop-work, evacuation and kill switches at every level | Inbox and panel actions a person initiates; site-wide and fleet-wide switches | 20 | 4, 5 |
| 22 | KPI strip with radio baseline | Success measures on screen, before/after against a baseline run | 21 | 2–5 |

## Open increments

Sources: `docs/ux-plan.md` (usability review, 2026-11-19: increments 18a–18d) and `docs/improvement-plan.md` (review of increments 0–18 against `docs/capstone.md`: increments 19–22). Items 23–31 of the improvement plan are the backlog after 22; move one here when it is picked.

UI for 19–22 goes into the control room (18b), not into the old pages: manual dispatch in act 3 (19) as a "Needs a person" item, people's commands (21) as actions on a zone on the map and in the header, the KPI strip (22) in the header.

### 18a · Remove the cloud link

Goal: the system works only on site, by design (user, 2026-11-19). The cloud link stub is read by nothing and costs a gate in act 5.

- Remove `CloudLinkSimulator`, `Subjects.CloudStatus`, the `CloudStatus` payload, `ControlCommand.CloudDisconnect` and `CloudReconnect`, their handling in `ScenarioCompiler`, `DemoComponents`, `BuiltInScenarios` and the simulator's world, texts and tones in `EventText` and `Feed`, the cloud state in `LiveControl` and the card in `/panel`.
- Scenario: drop the `cloud.disconnect` step at T+20:00 from `seismic-after-blast.yaml`; act 5 keeps the pause and the kill at T+20:30.
- `scripts/stage-run.mjs`: no cloud gate; act 5 is the kill gate only.
- Golden log of the main scenario: later `sim-` ids are renumbered; check by remapping ids that nothing else changes. Rationale cache: `--check-cache`, `prerun` if entries are missing (note it for the user, who runs the model locally).
- Tests: remove the cloud tests (`ControlResilienceTests`, `PanelTests`, `FeedTests`, `DemoKernelTests` and others that mention it); keep the kill switch tests.
- Documents: decision 0005 (implementation notes: cloud link removed and why), README (projects, control and resilience, presenter panel, expected flow, stage operation), `docs/rehearsal-checklist.md`, `docs/improvement-plan.md` (item 28 dropped; the capstone's cloud stays in the talk track).

### 18b · Control room view

Goal: one view for the whole show (`docs/ux-plan.md`, "Target: one control room view").

- `/` becomes the control room: header (sim time, run, state, act caption, presenter controls, bus dot), agent strip with each agent's kill switch, the map at about 70 % width and full height, a right column with "Needs a person" (inbox items, decided in place, highlighted at a gate) and "Agent activity" (agent outputs, verdicts, people's decisions; no sensor readings or telemetry).
- The full feed moves to `/log`; `/map`, `/inbox` and `/panel` remain as fallbacks and are not used in the show. Navigation: control room and log only.
- Keyboard shortcuts for the presenter (Space: Continue; R: Reset with a confirmation).
- Presenter controls only in the header, no separate presenter window (user, 2026-11-19): one browser window, mirrored to the projector.
- Models stay in `Bahamut.Presentation` (new `ActivityStream` filter or view over `Feed`, reusing `Inbox`, `MineMap`, `LiveControl`); the Blazor page composes existing components (split `Map.razor` into a map component without side lists, an inbox item component used by both the control room and `/inbox`).
- No scrolling at 1920×1080; check with headless Chrome screenshots.
- Ripple: `scripts/stage-run.mjs` drives the control room only (start, continue, approve, kill); `--shots` captures the control room per act; re-record the fallback videos; `docs/rehearsal-checklist.md` with one browser tab; README (web UI sections); decision 0006 (implementation notes or a new record for the control room).
- Tests: presentation models for the activity column (what is in, what is out, order); `stage-run.mjs` twice in a row.

### 18c · Agent provenance and map callouts

Goal: the audience sees what the agents produced and how the safety layer and people took over (`docs/ux-plan.md`, "Agent provenance").

- One provenance per event (`Agent`, `SafetyLayer`, `Person`, `World`) derived in `Bahamut.Presentation` from the existing `FeedCategory`; the rationale gets its own "model text" style, with model name and prompt version, and template text is labelled as template.
- The same look on the map, in the activity column and on inbox items.
- Map callouts, anchored to the object: Safety Risk's level and fused evidence at the zone (dashed lines from the evidence to the zone); fleet dispatch's proposal in the agent colour with the envelope's verdict on top (rule ids at the route); shift planning and maintenance at the crew or fan they concern. Callouts fade after a while and stay available on hover.
- Evidence chain in place: selecting an activity or inbox item highlights its evidence and the agent outputs it builds on, on the map and in the column (`FeedFocus.ChainOf` already computes the chain).
- Tests: provenance mapping for every subject in both golden logs; callout model (which callouts exist at which sim time) pinned against the golden logs.

### 18d · Living map

Goal: the simulation is visible as movement (`docs/ux-plan.md`, "The map").

- Truck positions interpolated along the road between nodes from route, speed and the latest sim time, package-free in `MapLayout` / `MineMap`; ticks drive updates, CSS transitions smooth them. Remove the known limitation "drawn at the last node passed" from the README.
- One-shot animations keyed by event id: blast ring, seismic ripple, fan vibration, methane gauge, lock hatching in, halt stop sign, crew moving to its muster zone, level fades.
- Act caption at the bottom of the map from the scenario's `note` fields; a new optional `caption` step in the scenario model for moments without a pause (act 3). Captions must not change the golden log (they are not bus events, or they are excluded like ticks; decide in the increment).
- Tests: interpolation (start, middle, end of a road, halted, manual dispatch) pinned against the golden logs; caption schedule.

### 19 · People geofence (E7, X6)

Goal: the capstone's Exclusion Zone Agent "geofences autonomous equipment around people and blasting". Today no rule reads crew positions, and in act 3 the envelope approves `truck-a` through section-1, where crew-b works.

- **E7 (envelope):** reject an autonomous route that enters a zone with people (`crew.position`, latest per crew; headcount above zero). Manned trucks are not affected. Stop commands still pass (they enter no zone).
- **X6 (exclusion zone controller, runtime):** when people and an autonomous truck are in the same zone, halt autonomous vehicles there; lift the halt when the zone has no people any more (as X5). `crew.position` is already one of its world subjects.
- **Dispatch:** treat a zone with people like a closed zone when re-planning (it already avoids them as a destination), and re-plan when a crew enters a zone on a truck's remaining route.
- **Act 3, decided (user, 2026-11-18): all three routes are rejected.** decline → ramp → section-2 (E3), decline → section-1 → section-2 (E7, crew-b), decline → ramp → section-4 → section-3 → section-2 (E1, E2, E3). After the third rejection dispatch stops `truck-a` at the decline and publishes "Manual dispatch" at T+12:00. Act 5's kill then finds `truck-a` already stopped; check what manual dispatch looks like there and in the inbox (a dispatch item, decision 0012), and adjust the act 5 narrative.
- **Open point, check before coding (workflow step 2a):** scenario start routes bypass the envelope. In `methane-section-2` `truck-a` starts heading for section-2, where crew-c works. X6 would halt it on arrival; decide with the user whether start routes are judged by the same rules, or the scenario changes.
- **Ripple:** both golden logs, the rationale cache (new fleet recommendation, renumbered ids), `scripts/stage-run.mjs` (act 3 now has a "Needs a person" item in the control room; act 5 gates may change), the README's envelope, fleet dispatch and expected-flow tables, `docs/rehearsal-checklist.md`, decision 0003 (new record or implementation notes).
- **Tests:** E7 and X6 unit tests with mutation checks; a property test over every route in `MineLayout` and every crew placement; a golden-log check that no autonomous truck shares a zone with people at any tick.

### 20 · Fail-safe on stale or missing safety inputs

Goal: a switched-off L2 agent or a dead safety host must not weaken the safety layer.

- Envelope: once `safety-risk` is killed, or silent for longer than a set number of simulated minutes, its levels are untrusted; E4 rejects autonomous proposals (stop commands pass). `resume` and fresh `risk.zone` restore normal judging. Safety Risk publishes on level change only, so it needs a liveness signal (e.g. a per-tick summary); decide this in the increment.
- `Bahamut.Safety.Host` publishes a heartbeat on every tick (new subject and payload). The fleet simulator halts autonomous trucks after two missed heartbeats and reports why; it moves again when heartbeats return and a person or dispatch sends it.
- Optional act 5 beat: kill `safety-risk` from the panel and show the envelope failing safe.
- Tests: kernel tests for both failures; golden logs unchanged when nothing fails (apart from heartbeat events, if they are logged).

### 21 · People start stop-work, evacuation and kill switches at every level

Goal: "humans control all evacuation and stop-work decisions" includes starting them, and "kill switches at every level".

- New `human.command` (payload with person, role, kind, zone): **stop-work** (zone lock and halt by a person, lifted only by a person), **evacuate** (crews withdrawn as after an approved withdrawal), **autonomy off / on** (all autonomous trucks to manual dispatch), **all agents off / on** (E6 for every agent).
- The safety layer and the simulated world execute them deterministically; a person's order only restricts. Nothing an agent publishes can lift a person's lock.
- Control room actions (18b): stop-work and evacuate on a zone on the map, autonomy off and all agents off in the header, each with a confirmation step; stamped with the simulator's time as other inbox decisions are.
- Tests: each command replayed in the kernel at a gate, pinned logs; mutation check that an agent cannot lift a person's lock.

### 22 · KPI strip with radio baseline

Goal: the capstone's success measures on screen, as demo values.

- Deterministic metrics from the event stream, package-free in `Bahamut.Presentation`: tonnes per truck-hour (fixed load per trip), autonomous utilization, minutes halted or in manual dispatch, people's exposure minutes in a zone at orange or above, fan downtime.
- Shown in the control room header (18b) and in the kernel table.
- A "radio baseline" run of the same scenario (no agents, fixed delays for people's dispatch and withdrawal) gives the before/after comparison; label everything as demo values.
- Tests: metrics pinned against both golden logs.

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
| 13b | Stage polish | 0006 (implementation notes), README (mine map) |
| 14 | Stage operation | 0010, README (stage operation), `docs/rehearsal-checklist.md` |
| 15 | Methane scenario | 0011, README (methane scenario, stage operation) |
| 16 | Dispatch by hand and lifting halts | 0012, README (safety officer inbox, control and resilience, known limitations) |
| 18 | Clock ticks | 0013, README (guiding principles, expected flow, agent feed, presenter panel, known limitations) |
| 17 | Stage run and fallback video for the methane scenario | 0011 (implementation notes), README (stage operation, methane scenario), `docs/rehearsal-checklist.md` |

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
- [x] 13b Stage polish
- [x] 14 Stage operation
- [x] 15 Methane scenario
- [x] 16 Dispatch by hand and lifting halts
- [x] 17 Methane stage run
- [x] 18 Clock ticks
- [ ] 18a Remove the cloud link
- [ ] 18b Control room view
- [ ] 18c Agent provenance and map callouts
- [ ] 18d Living map
- [ ] 19 People geofence
- [ ] 20 Fail-safe on stale or missing safety inputs
- [ ] 21 People start stop-work, evacuation and kill switches
- [ ] 22 KPI strip with radio baseline
