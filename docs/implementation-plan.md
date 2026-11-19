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
| 0003 | Fleet commands, safety envelope, dispatch, loading point, survey report, parked trucks, people geofence (E7, X6) | 3–5, 10a, 18g, 19 |
| 0004 | Human decisions, crew withdrawal, shift planning, the second gate | 7, 8, 18e |
| 0005 | Kill switch, manual dispatch; cloud link (removed in 18a) | 9, 18a |
| 0006 | Web UI, agent feed, mine map, control room, provenance and callouts, living map and act captions, storyline (reveal, quiet window, end card), plain language, pacing (chapters) and agent chips, cards after the reveal, badge layout | 10, 11, 18b–18g, 19 |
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

- **New component:** implement `IEventComponent` (safety layer, world) or `IAgent<T>` in `Bahamut.Agents` (wrapped by `AgentComponent<T>`), register it in `DemoComponents` in the right group (world → safety → agents), add a live host (`ComponentHost` / `AgentHosting.RunAsync`), and describe its subjects in `EventText.Describe` (`Bahamut.Presentation`; used by the kernel table and the web feed). A new agent also goes into `Feed.AgentNames` and `Origins` (display name); a new node or zone needs a position in `MapLayout`. A new safety-layer event needs its rule in `Origins.SafetyRuleOf` (pinned in `ProvenanceTests`); an agent output with a place on the map gets a callout in `Callouts.CalloutOf`, a world event agents cite as evidence a mark in `Callouts.MarkOf` (decision 0006, 18c); a world event that should animate on the map a case in `MineMap.Animate`, a CSS animation and a test in `LivingMapTests` (18d).
- **Storyline (18e, 18g):** the main scenario follows `docs/storyboard.md`; change the storyboard first. Every caption is an act's key sentence; acts 2 and 3 share one pause at T+12:00, act 3 being a chapter (`caption:` with `holds:` right after the pause) that the control room's first Continue reveals while the simulator stays paused; a stage-run step after it must check the simulator is still paused, and the second Continue resumes. A moment with more than three agent or safety outputs is revealed step by step in the web UI (`RevealQueue`, `RevealPump`); a stage-run step that waits for an agent output must wait for its reveal, not just its arrival. Live gates carry the scripted outcome and comment (`SimStatus`); `stage-run.mjs` decides with `decideAtGate(label, 'approve'|'reject')` on the pulsing button. Scripted events after T+16:00 renumber the kill switch (`sim-0011` since the survey report at T+20:00, 18g). A truck added to a scenario without moving `sim-` ids: `parked: true` (own id sequence, `parked-0001`).
- **Plain language (18f):** new control room text goes through `PlainText.Short` / `RuleText` (no ids, rule ids or scores; the regex test in `PlainLanguageTests` checks both golden logs); a new rule needs its catalogue text. Technical detail goes to `EventText.Describe` (log) and tooltips.
- **Control room renders:** a click lambda in `ControlRoom.razor` that captured a pattern variable made every render re-create the header's components, and the circuit died in `PresenterControls` (18e, decision 0006). Put such markup in its own component; if the stage run hangs, look for "Unhandled exception in circuit" in `.demo/logs/Bahamut.Web.log`.
- **Scenario captions:** a pause's `note` and a `caption:` step become `sim.caption` events, published only by the live simulator (`Schedule(..., captions: true)`); the kernel, golden logs and hosted components never see them (decision 0006, 18d). Keep captions at 70 characters or less (`MapLayout.CaptionMaxLength`, tested); a new act moment without a pause gets a `caption:` step in the YAML only (`BuiltInScenarios` carries none).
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
| 0–19 | Finished | See "Finished increments" | – | – |
| 20 | Fail-safe on stale or missing safety inputs | Killed or silent Safety Risk and a missing safety heartbeat make autonomous traffic fail safe | 19 (done) | 5 |
| 21 | People start stop-work, evacuation and kill switches at every level | Inbox and panel actions a person initiates; site-wide and fleet-wide switches | 20 | 4, 5 |
| 22 | KPI strip with radio baseline | Success measures on screen, before/after against a baseline run | 21 | 2–5 |

## Open increments

Sources: `docs/storyboard.md` (storyline review, 2026-11-19: increment 18e, done; the reference for every change to the main scenario's flow), `docs/ux-plan.md` (usability review, 2026-11-19: increments 18a–18d, all done) and `docs/improvement-plan.md` (review of increments 0–18 against `docs/capstone.md`: increments 19–22). Items 23–31 of the improvement plan are the backlog after 22; move one here when it is picked.

UI for 20–22 goes into the control room (`ControlRoom.razor`, decision 0006), not into the old pages: people's commands (21) as actions on a zone on the map and in the header, the KPI strip (22) in the header. Use the provenance look of 18c for anything new: the heartbeat failures (20) need their rules in `Origins.SafetyRuleOf` and `RuleText`, people's commands (21) are `Provenance.Person` with their role. A new "Needs a person" item shows only after the reveal has shown its event (`NeedsAPerson`, 19). Route badges are placed by `MapLayout.BadgePoints` (19), and a fail-safe halt (20) stops a truck at its last node passed, like any stop.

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
- Act 5 stays as 18g made it (an agent goes wrong, a person switches it off; decided with the user 2026-11-19). The site-wide switches are a follow-up for questions, not a scripted beat; the storyboard's act 5 says so.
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
| 18a | Remove the cloud link | 0005 (implementation notes), README (control and resilience, presenter panel, expected flow), `docs/rehearsal-checklist.md` |
| 18b | Control room view | 0006 (implementation notes), README (control room, log, map, inbox, presenter controls, stage operation), `docs/rehearsal-checklist.md` |
| 18c | Agent provenance and map callouts | 0006 (implementation notes), README (control room, mine map, safety officer inbox, projects, next steps), `docs/rehearsal-checklist.md` |
| 18d | Living map | 0006 (implementation notes), README (control room, mine map, scenario captions, known limitations, projects, next steps), `docs/rehearsal-checklist.md` |
| 18e | Storyline | 0006 and 0004 (implementation notes), `docs/storyboard.md`, README (projects, pre-generating rationales, control room, mine map, scenario captions, safety officer inbox, presenter controls, human decisions, maintenance, expected flow, next steps), `docs/rehearsal-checklist.md` |
| 18f | Plain language | 0006 (implementation notes), `docs/storyboard.md` (examples), README (control room, mine map, scenario captions, expected flow, projects, next steps), `docs/rehearsal-checklist.md` |
| 18g | Pacing, agent chips, act 5 fault | 0003 and 0006 (implementation notes), `docs/storyboard.md` (acts 3 and 5), README (stage operation, pre-generating rationales, control room, mine map, scenario captions, presenter controls, mine layout and fleet, fleet dispatch, expected flow, next steps), `docs/rehearsal-checklist.md` |
| 19 | People geofence (E7, X6) | 0003 and 0006 (implementation notes), `docs/storyboard.md` (act 3, act 5 optional step, rules), README (projects, pre-generating rationales, control room, mine map, safety officer inbox, safety envelope, fleet dispatch, expected flow, known limitations, next steps), `docs/rehearsal-checklist.md` |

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
- [x] 18a Remove the cloud link
- [x] 18b Control room view
- [x] 18c Agent provenance and map callouts
- [x] 18d Living map
- [x] 18e Storyline
- [x] 18f Plain language
- [x] 18g Pacing, agent chips, act 5 fault
- [x] 19 People geofence
- [ ] 20 Fail-safe on stale or missing safety inputs
- [ ] 21 People start stop-work, evacuation and kill switches
- [ ] 22 KPI strip with radio baseline
