# Bahamut implementation plan

As of: 2026-12-04 · Target: management cut of the demo (acts 2–6, English, about 11 minutes)

The plan splits the demo into small increments. Each increment builds, has its own tests and ends with something that can be shown. This file keeps only what open increments need; how finished increments work is in the decision records (`docs/decisions/`) and the README with the topic files it links to under `docs/`.

## Workflow per increment

1. Pick the next open increment in the status list and check its dependencies. If it touches packages, run `dotnet outdated` first and use the latest stable versions.
2. Load the installed .NET and Agent Framework skills that match the work.
    - Before implementing an approach the plan suggests, check that it reaches the increment's goal. If it does not, ask the user before writing code (retrospective 10a–13, action 4).
    - If the item is marked as a design fork, or its decision is listed as open, ask the user which option to take before writing code, also when the user named the item. Never pick an option yourself and only explain it in the pull request.
3. Put logic in package-free projects first (`Contracts`, `Scenario`, `Agents.Core`, agent logic, `Presentation`). Only hosts, bus and UI depend on packages.
4. Write tests (xUnit v3 on Microsoft Testing Platform v2): unit tests for the logic, and extend the golden-log test from increment 1.
5. Verify:
    - With NuGet access: `dotnet build && dotnet test`.
    - Without NuGet (Claude cloud workspace): build the package-free projects and run the test files through the offline runner (see `CLAUDE.md`). CI on GitHub covers the rest.
6. Tick the increment in the status list and update the documentation: `README.md` (overview, getting started) and the topic file under `docs/` that covers the change (`principles.md`, `projects.md`, `development.md`, `rationales.md`, `stage-operation.md`, `control-room.md`, `agents-and-safety.md`, `scenarios.md`, `success-measures.md`, `known-limitations.md`, `roadmap.md`). Do this in the increment's own commits before opening the pull request, so the pull request needs no follow-up commit. The pull request description lists the README and `docs/` sections that changed.
7. Do not change weights, thresholds or scenario timings without updating the golden log and noting it in the commit message.
8. When an increment is done, record how it works in a decision record (new, or "Implementation notes" in an existing one), not as a "Done" note here; remove its notes from this plan.

### Guardrails for every increment

- Decisions are deterministic only: rules, fixed routes, simulated time. The LLM only writes `Rationale` text, and never delays a decision (decision 0007).
- LLM access only via the Microsoft Agent Framework behind `IRationaleProvider`; the provider is selected by configuration in `ChatClientFactory` (decision 0001).
- Packages: latest stable versions, checked with `dotnet outdated`; versions only in `Directory.Packages.props`.
- The safety layer (exclusion zone controller, safety envelope) is not an agent, uses no LLM and can only restrict.
- Evacuation and stop-work remain `DecisionType.HumanDecision`; no code triggers them automatically, and nothing decides on a person's behalf in live mode (decision 0008).
- New subjects only in `Subjects.cs`, new payloads only in `Payloads.cs`.
- Everything in English: code, identifiers, output, UI text, tests, commit messages and documentation. `README.md` and the topic files it links to under `docs/` are the documentation to maintain.

### Decision records

| No. | Topic | Increments |
| --- | --- | --- |
| 0001 | Agent Framework for rationales, prompts, rubric; Ask with the model (read-only answers from an evidence chain, grounding check, preset answers) | 0b, 1b, 27 |
| 0002 | Deterministic kernel, event components, event-driven time | 1–3 |
| 0003 | Fleet commands, safety envelope, dispatch, loading point, survey report, parked trucks, people geofence (E7, X6, X6 ahead), proximity signal (X6 on an alert, dispatch after a lifted halt), halted zones (E11) | 3–5, 10a, 18g, 19, 33, 25, 37, 38 |
| 0004 | Human decisions, crew withdrawal, shift planning (skills rules since 24), the second gate | 7, 8, 18e, 24 |
| 0005 | Kill switch, manual dispatch; cloud link (removed in 18a) | 9, 18a |
| 0006 | Web UI, agent feed, mine map, control room, provenance and callouts, living map and act captions, storyline (reveal, quiet window, end card), plain language, pacing (chapters) and agent chips, cards after the reveal, badge layout, people on the map and person chips, the proximity signal on screen | 10, 11, 18b–18g, 19, 22a–22c, 25 |
| 0007 | Rationale timing: template now, model in the background, cache check | 10b |
| 0008 | Scripted vs. live decisions: actors, `--live-inbox` / `--live-panel`, gates, `sim.status`, inbox | 10c, 12 |
| 0009 | Simulator control (`--live-panel`, `sim.control`) and run reset in hosts | 13 |
| 0010 | Stage operation: `scripts/demo.sh`, browser-driven stage run, fallback video | 14 |
| 0011 | Methane scenario: gas payload, methane TARP, rule X4, `--scenario`, its stage run, proximity alerts, prerun with the hour after | 15, 17, 25 |
| 0012 | Dispatch by hand (controller commands, inbox dispatch items) and lifting halts (rule X5) | 16 |
| 0013 | Simulated clock: compiled ticks, kernel and live alike, an hour after the script | 18 |
| 0014 | Fail-safe on stale or missing safety inputs: heartbeats, untrusted risk levels (E4), fail-safe stop in the fleet | 20 |
| 0015 | People's commands: stop-work (X7), evacuate, autonomy off/on, all agents off/on; only people's sources, locks and lifts only from the safety layer | 21 |
| 0016 | KPI strip and radio baseline: success measures from the event stream, exposure against the safety layer's closed zones, people on the radio with fixed delays (re-dispatch since 36), autonomy as driving to work | 22, 23, 32, 33, 25, 36, 37 |
| 0017 | Maintenance at L3: autonomous bookings within the envelope (E8–E10), a person's cancel-booking, fan downtime planned against unplanned; bookings withdrawn on a lock and re-checked at the window's start | 23, 34 |
| 0018 | Haul cycle (load, haul, dump, return; one truck at a time; autonomous legs judged by the envelope), load assignment by earliest finish, advice to manned drivers, extra trucks | 26a, 26b |
| 0019 | Back to production (act 6): Safety Risk lets evidence age out, E11 (no autonomous route into a halted zone), switching Fleet Dispatch back on hands back its trucks, the end card after act 6 | 37 |
| 0020 | Accountability and access: named people, one role each, demo sign-in, one permission table for NATS and the kernel | 29 |
| 0021 | Worker data: two streams with their retention, only the safety officer sees a worker's hours | 31 |
| 0022 | Incident report: the record names what a person's action caused, reading the latest run back from JetStream, the printable report; the kernel's replay of a recorded run | 30a, 30b |

Refer to future decision records by topic, not by number; the number is taken when the record is written.

Retrospectives: `docs/retros/` (latest: `increments-10a-13.md`).

### Working notes

- **New component:** implement `IEventComponent` (safety layer, world) or `IAgent<T>` in `Bahamut.Agents` (wrapped by `AgentComponent<T>`), register it in `DemoComponents` in the right group (world → safety → agents), add a live host (`ComponentHost` / `AgentHosting.RunAsync`), and describe its subjects in `EventText.Describe` (`Bahamut.Presentation`; used by the kernel table and the web feed). A new agent also goes into `Feed.AgentNames` and `Origins` (display name); a new node or zone needs a position in `MapLayout`. A new safety-layer event needs its rule in `Origins.SafetyRuleOf` (pinned in `ProvenanceTests`; reasons that name a person, rule X7, are recognised by `Origins.ByPerson`); an agent output with a place on the map gets a callout in `Callouts.CalloutOf`, a world event agents cite as evidence a mark in `Callouts.MarkOf` (decision 0006, 18c); a world event that should animate on the map a case in `MineMap.Animate`, a CSS animation and a test in `LivingMapTests` (18d).
- **Storyline (18e, 18g):** the main scenario follows `docs/storyboard.md`; change the storyboard first. Every caption is an act's key sentence; acts 2 and 3 share one pause at T+12:00, act 3 being a chapter (`caption:` with `holds:` right after the pause) that the control room's first Continue reveals while the simulator stays paused; a stage-run step after it must check the simulator is still paused, and the second Continue resumes. A moment with more than three agent or safety outputs is revealed step by step in the web UI (`RevealQueue`, `RevealPump`); a stage-run step that waits for an agent output must wait for its reveal, not just its arrival. Live gates carry the scripted outcome and comment (`SimStatus`); `stage-run.mjs` decides with `decideAtGate(label, 'approve'|'reject')` on the pulsing button. Scripted events after T+16:00 renumber the kill switch (`sim-0011` since the survey report at T+20:00, 18g). A truck added to a scenario without moving `sim-` ids: `parked: true` (own id sequence, `parked-0001`).
- **Success measures (22, 32, 36, decision 0016):** `KpiMeter` folds them from the event stream; autonomy counts only an autonomous truck driving to work (en route, no closed zone ahead), so a new truck status or a new way of closing a zone belongs in `KpiMeter.IsProductive`; `KpiTests` pins them against both golden logs and the radio baseline (`RadioBaseline`, `RadioPeople`), so a change to a scenario or a golden log changes those numbers too: check them and update the table in `docs/success-measures.md`. A new world event that takes equipment out of service, or a new way trucks stop, belongs in `KpiMeter`. The baseline has no agents and no envelope; a new safety-layer component joins `RadioBaseline.Components`, a new agent does not. Its controller stops trucks heading into a closed zone and sends empty manned trucks of a closed loading point to the nearest open one (36): a new road or loading zone changes the baseline's loads too.
- **Plain language (18f):** new control room text goes through `PlainText.Short` / `RuleText` (no ids, rule ids or scores; the regex test in `PlainLanguageTests` checks both golden logs); a new rule needs its catalogue text. Technical detail goes to `EventText.Describe` (log) and tooltips.
- **Control room renders:** a click lambda in `ControlRoom.razor` that captured a pattern variable made every render re-create the header's components, and the circuit died in `PresenterControls` (18e, decision 0006). Put such markup in its own component; if the stage run hangs, look for "Unhandled exception in circuit" in `.demo/logs/Bahamut.Web.log`.
- **Scenario captions:** a pause's `note` and a `caption:` step become `sim.caption` events, published only by the live simulator (`Schedule(..., captions: true)`); the kernel, golden logs and hosted components never see them (decision 0006, 18d). Keep captions at 70 characters or less (`MapLayout.CaptionMaxLength`, tested); a new act moment without a pause gets a `caption:` step in the YAML only (`BuiltInScenarios` carries none).
- **Golden log:** built from `ScenarioCompiler.Schedule` (compile plus clock ticks, decision 0013): it includes the hour after the script, but not the ticks themselves. One per built-in scenario (`tests/golden/<scenario>.jsonl`; a new scenario also needs a `BuiltInScenarios` entry and an `InlineData` line in the golden-log and YAML tests, decision 0011). Regenerate with `BAHAMUT_UPDATE_GOLDEN=1 dotnet test -- --filter-method "*golden_log"`, review the diff, and list the intended changes in the commit message. Adding a scripted event renumbers all later `sim-` ids and changes recommendation `inputHash`es (cached LLM rationales must be regenerated); check such diffs by remapping ids.
- **Prompts:** each agent's prompt is `src/Bahamut.Agents/Prompts/<agent>.prompt.txt` (embedded). Any text change needs a version bump and a new pinned hash in `RationaleQualityTests.PinnedPromptHashes`.
- **Rationale cache:** `dotnet run --project src/Bahamut.Demo.Kernel -- --check-cache` lists missing entries (exit code 2); it derives the keys from a kernel run, so new rationale-producing outputs need nothing extra (decision 0007). It also lists Ask's preset answers (increment 27, decision 0001): any change to a plain text, a rationale, an evidence list or a preset question changes their keys, so refill them (`scripts/demo.sh prerun`, or `Bahamut.Web --fill-answers` after the rationales). A new kind of output gets its presets in `Ask.PresetsFor` and, if a person decides on it, a plain effect line in `Ask.EffectOf`.
- **Tests:** run one test with `dotnet test -- --filter-method "*Name"`; TRX via xUnit's `--report-xunit-trx` (`--report-trx` needs an extra package). The live LLM evaluation is opt-in (`BAHAMUT_LIVE_LLM=1`). Records compare list members by reference; assert fields, not whole records with lists. Verify key rules with a quick mutation check (break the rule, see the intended test fail, restore). Tests with background work must not assume a call is still pending when they look (a fast failure may already be done).
- **Live checks:** first make sure nobody else's stack is running: no `Bahamut.*` processes (`ps`) and port 5080 free (`lsof -iTCP:5080 -sTCP:LISTEN`). The user runs the demo on the same machine and NATS; joining their bus doubles every event and sends your clicks to their simulator (happened in 13b). If something runs, ask, or use an isolated stack (NATS in a container on another port via `NATS_URL`, web on another port via `ASPNETCORE_URLS`). Stop only your own processes, by PID. Then start `Bahamut.Safety.Host`, the agent hosts (`--no-llm`) and the simulator, or the whole stack with `scripts/demo.sh start --no-llm` (it refuses when another stack runs and stops only what it started). `node scripts/stage-run.mjs [--scenario=name] [--shots=dir] [--allow-template]` plays a whole show in headless Chrome and checks the rationales (decision 0010); after a change to the UI or the scenario, play it twice in a row (a second run once differed, increment 14). Do not use `--fast` when agents must react before the next event (act 3). File-based probe apps (`dotnet run x.cs`) need `#:property PublishAot=false` because reflection-based JSON is off by default there.
- **Web UI:** run `dotnet run --project src/Bahamut.Web` (launch profile, Development, http://localhost:5080); with `--no-launch-profile` set `ASPNETCORE_ENVIRONMENT=Development`, or the CSS is missing. Start it before the scenario (no replay). Hosts start every run fresh (decision 0009); no restarts between runs. Visual checks work without a browser extension: headless Chrome with `--remote-debugging-port` driven by a small Node script over the DevTools protocol (Node 24 has `WebSocket`): open the page, wait for a selector's text, click, `Page.captureScreenshot` at 1920×1080. With `--no-pause`, T+12:00 (act 3) is about 35 s after the simulator starts.
- **Editing:** change files with unique anchors (the Edit tool, or one scripted replacement per anchor with a count check), never a blind replace-all; twice a second, unrelated place changed with it. When a test fails in concurrent code, check the test's own timing first (both failures in 10b and 13 were in the tests).
- **This machine** converts text files to CRLF on checkout (`core.autocrlf`); keep a file's existing line endings when editing. The golden file is LF via `.gitattributes`.
- **gemma4:26b** needs reasoning off (`think: false`, set by the provider) and is not byte-reproducible across runs on Ollama's MLX runner; stage runs rely on the rationale cache.

## Overview

| No. | Increment | Result | Depends on | Act |
| --- | --- | --- | --- | --- |
| 0–27a, 23, 24, 32, 33, 25, 26a, 26b, 36, 37, 38, 34, 29, 31, 30a, 30b | Finished | See "Finished increments" | – | – |

## Open increments

No increment is open, and the improvement plan has no open item left (30b, the replay, was its last; decision 0022). Pick the next one with the user.

The act 6 deferred on 2026-11-20 is done (increment 37, decision 0019).

Sources for the next ones: `docs/storyboard.md` (storyline review, 2026-11-19; the reference for every change to the main scenario's flow), `docs/ux-plan.md` (usability review, 2026-11-19; all done) and `docs/improvement-plan.md` (review against `docs/capstone.md`, updated 2026-11-21 after increment 26b). New items come from a review with the user; move one here when it is picked.

Notes that hold for the next increments:

- People (22c, decision 0006): a person an agent's output is about is a `PersonChip` on the card and, if `People.HasFigure`, a figure on the map; a new output that needs a person gets a `PersonLine`. Never show a person id. A new pair of outputs where one builds on the other's finding in the same moment may need an order in `RevealQueue` like roster before window.
- UI goes into the control room (`ControlRoom.razor`, decision 0006), not into the old pages. Decide for every new control whether an act uses it (show mode) or it is for questions (Q&A mode, `ModeControls`; `docs/storyboard.md` "Q&A · after Show summary"), and extend `showModeOnly` in `stage-run.mjs` if it is a Q&A control. The header is full at 1920×1080 (presenter's controls, site-wide switches; increment 22 had to put the KPI strip over the map instead); check every addition there with a screenshot. Use the provenance look of 18c for anything new. A new "Needs a person" item shows only after the reveal has shown its event (`NeedsAPerson`, 19). Route badges are placed by `MapLayout.BadgePoints` (19).
- Heartbeats (20, decision 0014): every agent that is switched on and the safety host (`safety-layer`) publish one per clock tick; the kernel does not log them. A test that runs only part of `DemoComponents` (like `PanelTests`) must host the rest as they are, heartbeat included, or run the world with `FleetSimulator(watchSafetyLayer: false)`; otherwise autonomous trucks stop `fail-safe` on the third tick.
- People's commands (21, decision 0015): `human.command` counts only from a people's source (`HumanCommand.FromPerson`); a new component that reacts to one must use it. The envelope takes `zone.lock` and the fleet `fleet.halt.lifted` only from the exclusion zone controller; the envelope also runs the controller's rules itself (`EnvelopeState.Zones`, 37 and 38), so a new way the controller locks or halts a zone reaches E1, E8 and E11 on its own.
- A person's dispatch goes through the inbox's route pre-check (`RouteCheck`, 22a, decision 0012): a change to the envelope's rules or inputs changes the dispatch cards too; `ShowModeTests` pins that both agree.
- Fan downtime (decisions 0016, 0017) counts planned windows (booked by the envelope or approved by a person) against an expected failure (10 h after the first rising reading, out 4 h), over the fan's horizon. A new scenario with a failing fan changes both runs' tile; check the table in `docs/success-measures.md`.
- Halts (25, decision 0003): Fleet Dispatch sends a truck on when its halt is lifted (halted → idle), so a new kind of halt or lift moves trucks again on its own; the fleet holds a truck while its zone's halt or a halt naming it holds. A new world event that people should see as a step goes into `RevealQueue.IsStep`.
- Haul cycle (26a, decision 0018): a new truck status belongs in `KpiMeter.IsProductive`, `PlainText.Short`, `Map.razor`'s `TruckLine` and the fleet's `Stop`/`HandOver`. An autonomous leg is always a proposal; a stop command ends a truck's cycle. The fleet publishes more `fleet-sim-` events, so ids pinned in tests (inbox item ids, the kill switch's fleet events) move when a scenario's trucks change.
- Load assignment (26b, decision 0018): a new output of Fleet Dispatch shifts every later `fleet-dispatch-` event id, and a new truck every later `fleet-sim-` id; map pinned ids with the two golden logs (old against new by subject, time and payload) rather than shifting them by hand. A truck added to a scenario: `extra: true`.
- Rationale cache (25): `demo.sh prerun` plays the hour after the script (`--run-on`), as the cache check does; a scripted run without it stops with the script.
- Act 6 (37, decision 0019): the main script ends at T+30:30 and its run at T+1:30:00; scripted `sim-` ids run to `sim-0012` (the switch-on). A scripted step at a whole minute takes that minute's clock tick, and with it anything the tick would trigger (locks released, halts lifted, evidence ageing): place a gate half a minute after what the audience should see first. Tests that pin acts 1 to 5 use `TestScenarios.MainUpToAct6()` (without the clock, where nothing ages) or `MainScheduleWithoutAct6()` (with it, nobody switches dispatch back on). An agent's output that cites a person's live event (a switch, a decision) differs between kernel and live and misses the rationale cache: cite a world event of the same moment instead (`PanelTests` checks it). Safety Risk re-scores on every tick, so a new evidence kind needs its window; a new way a zone closes to trucks belongs in E11's inputs or its own rule.
- Bookings (34, decision 0017): the envelope keeps the bookings it approved (`EnvelopeState.Bookings`) until their window starts and withdraws one on `maint.window.withdrawn`; a new way to close a zone to work belongs in its lock check, a new way a booking ends (like cancel or an approved repair) must drop it there, or the envelope withdraws a booking that no longer stands.
- Bus permissions and people (29, decision 0020): a new subject needs its publisher in `BusPermissions` (the kernel stops a run otherwise), then `dotnet run --project src/Bahamut.Demo.Kernel -- --nats-config > deploy/nats/nats.conf`; a new component needs its process there too. A new control that changes the mine takes the signed-in person (`[CascadingParameter] StaffMember? Person`), is disabled outside its role and records the person on its event.
- Worker data (31, decision 0021): a new subject's first token must go into one of `AuditStreams`' two streams (`WorkerDataTests` fails otherwise); data about workers goes to `BAHAMUT_PEOPLE`. New text on screen that shows a worker's hours goes through `WorkerData` with the signed-in person. A change to `nats.conf` needs the NATS container restarted (`demo.sh` refuses an older one).
- Replay (30b, decision 0022): `RunReplay` feeds the kernel every recorded event no kernel component published, minus `sim.status`, `sim.caption`, `sim.control` and heartbeats. A new live-only subject (one the kernel never sees) belongs in its `LiveOnly` set; a new component in `DemoComponents` is recognised by its name. A new field in a rationale that the model writes (not the prompt) belongs in `RunReplay.Comparable`'s exceptions. A new reader of the streams is a `ReadsRecord` principal; regenerate `nats.conf`.
- Causes (30a, decision 0022): a new kind of person's action belongs in `Causes.IsPersonsAction`; a new place that hands a component's outputs on must stamp them (`Causes.Stamp`). A component that catches up on time with whatever event arrives must say which outputs follow only from time (`IEventComponent.Follows`, as `FleetSimulator`), or a person's action in the same minute is named as their cause; `CauseTests` pins what each action causes. A test that compares a live run with a person's decision against the kernel maps the decision's id in the causes too (`InboxTests`, `PanelTests`). A new reader of the streams needs `BusPermissions.StreamRead` (only the web has it).
- Agents acting on their own (decision 0017): a new autonomous action goes through the envelope as a proposal with `DecisionType.Autonomous`, gets a sibling verdict and a plain line merged with it in the activity column (`ActivityStream` matches proposal and verdict by `Feed.CommandOf`), and a person's way to take it back as a Q&A control. Two more envelope events renumber every later `safety-envelope-` id: shift the ids in the tests that pin them.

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
| 20 | Fail-safe on stale or missing safety inputs | 0014, README (guiding principles, getting started, safety envelope, control and resilience, known limitations, next steps), `docs/storyboard.md` (act 5 optional step, rules), `docs/rehearsal-checklist.md` |
| 21 | People start stop-work, evacuation and kill switches | 0015, README (guiding principles, projects, control room, mine map, presenter controls, safety envelope, control and resilience, known limitations, next steps), `docs/storyboard.md` (act 5, rules), `docs/rehearsal-checklist.md` |
| 22 | KPI strip with radio baseline | 0016, README (guiding principles, projects, getting started, success measures and the radio baseline, control room, known limitations, next steps), `docs/storyboard.md` (end card), `docs/rehearsal-checklist.md` |
| 22a | Show mode and Q&A mode | 0006, 0012 and 0015 (implementation notes), `docs/storyboard.md` (Q&A, on-screen language; written before the increment), README (control room, safety officer inbox, presenter controls, stage operation), `docs/rehearsal-checklist.md` (Q&A section) |
| 22b | Hours and minutes in fatigue flags | 0006 (implementation notes) |
| 22c | Same fitter, visible | 0006 (implementation notes), `docs/storyboard.md` (act 4, on-screen language; written before the increment), README (control room, mine map, safety officer inbox, next steps), `docs/rehearsal-checklist.md` (act 4) |
| 27 | Ask with the model | 0001 (implementation notes), `docs/storyboard.md` (Q&A row), README (guiding principles, projects, pre-generating rationales, rationale prompts and quality, control room, stage operation, next steps), `docs/rehearsal-checklist.md` (cache counts, Q&A) |
| 27a | Maintenance rationale without ids | 0001 (implementation notes), README (pre-generating rationales, maintenance) |
| 23 | Maintenance acts at L3 | 0017; 0003, 0015 and 0016 (implementation notes); `docs/storyboard.md` (acts 2 and 4, end card, Q&A; written before the increment), README (guiding principles, projects, success measures, pre-generating rationales, control room, mine map, safety officer inbox, safety envelope, maintenance, expected flow, methane scenario, known limitations, next steps), `docs/rehearsal-checklist.md` (acts 2 and 4, Q&A) |
| 24 | Skills rules in shift planning | 0004 (implementation notes), README (projects, shift planning, methane scenario, next steps), `docs/rehearsal-checklist.md` (methane follow-up) |
| 32 | Fair success measures (with item 35, documentation drift) | 0016 (implementation notes), README (success measures and the radio baseline, expected flow), `docs/rehearsal-checklist.md` (business case), `CLAUDE.md` (LLM line) |
| 33 | Geofence ahead of the truck (X6 ahead) | 0003 and 0016 (implementation notes), `docs/storyboard.md` (rules), README (safety envelope, success measures and the radio baseline, known limitations, next steps) |
| 26a | Haul cycle | 0018 (new), `docs/storyboard.md` (cast: truck-b), README (mine layout and fleet, success measures and the radio baseline, methane scenario, known limitations, next steps), `docs/rehearsal-checklist.md` (cache counts) |
| 26b | Load assignment and advice to manned drivers | 0018 (implementation notes), `docs/storyboard.md` (cast: truck-d), README (success measures and the radio baseline, mine layout and fleet, fleet dispatch, expected flow, methane scenario, known limitations, next steps), `docs/rehearsal-checklist.md` (cache counts) |
| 25 | Proximity signal (X6 on an alert, near miss in Safety Risk) | 0003, 0006, 0011 and 0016 (implementation notes), `docs/storyboard.md` (rules), README (pre-generating rationales, success measures and the radio baseline, safety envelope, fleet dispatch, methane scenario, known limitations, next steps), `docs/rehearsal-checklist.md` (cache counts, methane follow-up) |
| 36 | Radio controller who re-dispatches (the baseline's tonnes) | 0016 (implementation notes), README (success measures and the radio baseline, known limitations, next steps), `docs/rehearsal-checklist.md` (business case) |
| 37 | Back to production (act 6) | 0019 (new); 0003, 0005 and 0016 (implementation notes); `docs/storyboard.md` (act 6, end card, Q&A, rules; written first), README (projects, success measures and the radio baseline, stage operation, control room, safety officer inbox, presenter controls, safety envelope, fleet dispatch, control and resilience, expected flow, known limitations, next steps), `docs/rehearsal-checklist.md` (cache counts, act 6, end card, Q&A, business case) |
| 38 | The envelope tracks locks itself (E1, E8) | 0003 (implementation notes), README (safety envelope, next steps) |
| 34 | Bookings stay within the envelope | 0017 (implementation notes), README (projects, success measures and the radio baseline, control room, human decisions, safety envelope, maintenance, methane scenario, known limitations, next steps), `docs/rehearsal-checklist.md` (cache counts, methane follow-up) |
| 29 | Accountability and access (named people, sign-in, bus permissions) | 0020 (new), README (guiding principles, projects, getting started, stage operation, control room, human decisions, known limitations, next steps), `docs/rehearsal-checklist.md`, `docs/improvement-plan.md` (talk track) |
| 30a | Incident report (recorded causes, the report read from JetStream) | 0022 (new), README (guiding principles, projects, stage operation, control room, known limitations, next steps), `docs/storyboard.md` (Q&A), `docs/rehearsal-checklist.md` (Q&A), `docs/improvement-plan.md` |
| 30b | Replay of a recorded run against the kernel | 0022 (implementation notes), README (in short, getting started, topics), `docs/development.md` (replaying a recorded run), `docs/projects.md`, `docs/principles.md`, `docs/known-limitations.md`, `docs/roadmap.md`, `docs/rehearsal-checklist.md` (Q&A), `docs/improvement-plan.md` |
| 31 | POPIA and union notes (worker data's stream and retention, hours only for the safety officer) | 0021 (new), `docs/governance.md` (new), README (guiding principles, projects, stage operation, control room, known limitations, next steps), `docs/rehearsal-checklist.md` (Q&A), `docs/improvement-plan.md` |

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
- [x] 20 Fail-safe on stale or missing safety inputs
- [x] 21 People start stop-work, evacuation and kill switches
- [x] 22 KPI strip with radio baseline
- [x] 22a Show mode and Q&A mode
- [x] 22b Hours and minutes in fatigue flags
- [x] 22c Same fitter, visible
- [x] 27 Ask with the model
- [x] 27a Maintenance rationale without ids
- [x] 23 Maintenance acts at L3
- [x] 24 Skills rules in shift planning
- [x] 32 Fair success measures
- [x] 33 Geofence ahead of the truck
- [x] 25 Proximity signal
- [x] 26a Haul cycle
- [x] 26b Dispatch assigns loads and advises manned trucks
- [x] 36 Radio controller who re-dispatches
- [x] 37 Back to production (act 6)
- [x] 38 The envelope tracks locks itself
- [x] 34 Bookings stay within the envelope
- [x] 29 Accountability and access
- [x] 31 POPIA and union notes
- [x] 30a Incident report
- [x] 30b Replay of a recorded run
