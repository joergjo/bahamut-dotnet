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
| 0001 | Agent Framework for rationales, prompts, rubric; Ask with the model (read-only answers from an evidence chain, grounding check, preset answers) | 0b, 1b, 27 |
| 0002 | Deterministic kernel, event components, event-driven time | 1–3 |
| 0003 | Fleet commands, safety envelope, dispatch, loading point, survey report, parked trucks, people geofence (E7, X6) | 3–5, 10a, 18g, 19 |
| 0004 | Human decisions, crew withdrawal, shift planning, the second gate | 7, 8, 18e |
| 0005 | Kill switch, manual dispatch; cloud link (removed in 18a) | 9, 18a |
| 0006 | Web UI, agent feed, mine map, control room, provenance and callouts, living map and act captions, storyline (reveal, quiet window, end card), plain language, pacing (chapters) and agent chips, cards after the reveal, badge layout, people on the map and person chips | 10, 11, 18b–18g, 19, 22a–22c |
| 0007 | Rationale timing: template now, model in the background, cache check | 10b |
| 0008 | Scripted vs. live decisions: actors, `--live-inbox` / `--live-panel`, gates, `sim.status`, inbox | 10c, 12 |
| 0009 | Simulator control (`--live-panel`, `sim.control`) and run reset in hosts | 13 |
| 0010 | Stage operation: `scripts/demo.sh`, browser-driven stage run, fallback video | 14 |
| 0011 | Methane scenario: gas payload, methane TARP, rule X4, `--scenario`, its stage run | 15, 17 |
| 0012 | Dispatch by hand (controller commands, inbox dispatch items) and lifting halts (rule X5) | 16 |
| 0013 | Simulated clock: compiled ticks, kernel and live alike, an hour after the script | 18 |
| 0014 | Fail-safe on stale or missing safety inputs: heartbeats, untrusted risk levels (E4), fail-safe stop in the fleet | 20 |
| 0015 | People's commands: stop-work (X7), evacuate, autonomy off/on, all agents off/on; only people's sources, locks and lifts only from the safety layer | 21 |
| 0016 | KPI strip and radio baseline: success measures from the event stream, exposure against the safety layer's closed zones, people on the radio with fixed delays | 22 |

Refer to future decision records by topic, not by number; the number is taken when the record is written.

Retrospectives: `docs/retros/` (latest: `increments-10a-13.md`).

### Working notes

- **New component:** implement `IEventComponent` (safety layer, world) or `IAgent<T>` in `Bahamut.Agents` (wrapped by `AgentComponent<T>`), register it in `DemoComponents` in the right group (world → safety → agents), add a live host (`ComponentHost` / `AgentHosting.RunAsync`), and describe its subjects in `EventText.Describe` (`Bahamut.Presentation`; used by the kernel table and the web feed). A new agent also goes into `Feed.AgentNames` and `Origins` (display name); a new node or zone needs a position in `MapLayout`. A new safety-layer event needs its rule in `Origins.SafetyRuleOf` (pinned in `ProvenanceTests`; reasons that name a person, rule X7, are recognised by `Origins.ByPerson`); an agent output with a place on the map gets a callout in `Callouts.CalloutOf`, a world event agents cite as evidence a mark in `Callouts.MarkOf` (decision 0006, 18c); a world event that should animate on the map a case in `MineMap.Animate`, a CSS animation and a test in `LivingMapTests` (18d).
- **Storyline (18e, 18g):** the main scenario follows `docs/storyboard.md`; change the storyboard first. Every caption is an act's key sentence; acts 2 and 3 share one pause at T+12:00, act 3 being a chapter (`caption:` with `holds:` right after the pause) that the control room's first Continue reveals while the simulator stays paused; a stage-run step after it must check the simulator is still paused, and the second Continue resumes. A moment with more than three agent or safety outputs is revealed step by step in the web UI (`RevealQueue`, `RevealPump`); a stage-run step that waits for an agent output must wait for its reveal, not just its arrival. Live gates carry the scripted outcome and comment (`SimStatus`); `stage-run.mjs` decides with `decideAtGate(label, 'approve'|'reject')` on the pulsing button. Scripted events after T+16:00 renumber the kill switch (`sim-0011` since the survey report at T+20:00, 18g). A truck added to a scenario without moving `sim-` ids: `parked: true` (own id sequence, `parked-0001`).
- **Success measures (22, decision 0016):** `KpiMeter` folds them from the event stream; `KpiTests` pins them against both golden logs and the radio baseline (`RadioBaseline`, `RadioPeople`), so a change to a scenario or a golden log changes those numbers too: check them and update the README's table. A new world event that takes equipment out of service, or a new way trucks stop, belongs in `KpiMeter`. The baseline has no agents and no envelope; a new safety-layer component joins `RadioBaseline.Components`, a new agent does not.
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
| 0–27a | Finished | See "Finished increments" | – | – |
| 23 | Maintenance acts at L3 | Maintenance books the routine fan window itself, checked by the safety layer; a person can cancel it in Q&A; fan downtime compares planned with unplanned | 27a (done) | 2, 4, Q&A |

## Open increments

### 23 · Maintenance acts at L3

Goal: improvement item 23 (picked with the user, 2026-11-20). The Maintenance agent acts on its own for routine work: it books a fan's window at the next shift change itself, within guard rails the safety layer checks. Repair in an orange zone stays a person's decision (act 4 unchanged). A person can cancel a booking. Fan downtime becomes a real comparison: planned (booked) against unplanned (a fan nobody serviced fails). Storyboard first: `docs/storyboard.md` act 2 item 1 and mechanics, act 4 gate 2, end card, Q&A row "Does the agent decide maintenance on its own?" (written with this plan).

Found in planning: as item 23 was written ("book when the zone is green or yellow and empty"), neither script would book anything in the show. Both failing fans are in a zone where a crew works, and by the time that zone is empty it is orange. Fan downtime would stay 0 / 0, because the routine window at T+08:00 lies after the measured period (T+01:20). Decisions (user, 2026-11-20):

- **Where:** act 2's routine window becomes the booking. At T+11:30 Maintenance books "service fan-4b at the shift change" instead of proposing it; the quiet "later" line under "Needs a person" goes, because nothing waits for a person. No new scripted event, so no `sim-` ids move.
- **Downtime:** planned against unplanned over the fan's own horizon, not the show period (see "Fan downtime").
- **Override:** a person cancels a booking in Q&A mode only; the show needs no extra click.

Scope:

- **Booking flow:** on rising vibration, Maintenance proposes the shift-change window as an autonomous booking (`maint.window.proposed` with an autonomous decision type, or a new subject; decide at implementation). The safety envelope judges it like a route proposal and publishes the booking (for example `maint.window.booked`) next to its verdict. New subjects go in `Subjects.cs`, payloads in `Payloads.cs`. The brought-forward repair in an orange, empty zone stays a `HumanDecision` proposal (act 4). It names the booking it would replace: approved, it supersedes the booking; rejected, the booking stands.
- **Maintenance rules in the envelope (safety layer, deterministic, can only restrict):** no booking into a locked zone; none into a zone at orange or above; none while people are present in the zone or rostered there during the window. A crew present now whose shift ends when the window starts does not block it (crew-a at T+11:30). The existing rules about agents still apply: a switched-off Maintenance is rejected (E6), and so are untrusted risk levels (E4). New rule ids and their plain texts go in `RuleText` and `Origins.SafetyRuleOf`, with plain-language tests. Check before coding that the verdict payload can carry a booking as well as a fleet command, or add a sibling verdict.
- **Rosters:** the demo knows only the current shift (crew positions plus `ShiftCalendar`), not the next one. A known limitation: the next shift's roster does not block a booking.
- **Fan downtime (KPI, decision 0016):** one rule for both runs. A fan with rising vibration fails a fixed time after its first rising reading and is then out for a fixed repair time (demo values, proposed: fails after 10 h, out 4 h), unless a booked or approved window for it starts before the failure. A booked or approved window counts its whole length as planned downtime. The tile shows "booked or expected" minutes over that horizon and says so in its tooltip; the other tiles keep the show period. The radio baseline has no Maintenance, so its fan is expected to fail. Main scenario, expected: 120 / 240. Methane: settle at implementation (fan-2a books at T+04:00 for T+08:00, but section-2 is orange from T+06:00 and locked at T+10:00, see open points). A cancelled booking falls back to the expected failure.
- **Cancel booking (Q&A mode):** on the selected booking's details (`ActivityDetails`, like Ask; a new `ModeControls` flag, absent in show mode, `showModeOnly` in `stage-run.mjs`). It sends a person's `human.command` (a new kind, with the window id; only from a people's source, `HumanCommand.FromPerson`, decision 0015). Maintenance drops the booking and does not book that fan again in this run; the fan tile and the callout follow ("booking cancelled by the safety officer"). Decision 0015 says every person's command restricts or lifts only what a person imposed; cancelling an agent's booking is a new kind of command, so note it there.
- **Control room:** an activity line ("Maintenance · Booked: service fan-4b at the shift change") with the envelope's verdict as one line, like a route; the callout at the fan says "booked T+08:00"; no card and no "later" line for a booking (`NeedsAPerson.Later` keeps only windows a person decides). Ask: presets for a booking ("Why did the agent book this?", "What is this based on?", "What happens if a person cancels it?") and a plain effect line in `Ask.EffectOf`.
- **Prompt:** the booking's rationale says that the agent booked the window and that the safety layer checked it. That means `maintenance/v4` (pin the new hash), a prerun, and refilled preset answers.

Open points to settle at implementation (ask the user if they change the story):

- Methane scenario: what a booking means when its zone turns orange or is locked before the window starts (it stands as booked, is suspended, or Maintenance cancels it), and the methane fan tile that follows.
- Whether a booking's verdict shows as a separate safety-layer line in the activity column or only as the completed booking line.

Ripple: a new decision record (Maintenance at L3: autonomous bookings within the envelope, planned against unplanned downtime), with implementation notes in 0003 (envelope rules) and 0016 (fan downtime, new KPI values) and a note in 0015 (cancel booking). Also README (maintenance, safety envelope, control room, success measures and its table, safety officer inbox, presenter controls, expected flow, known limitations, next steps), `docs/rehearsal-checklist.md` (act 2: a booking line instead of the "later" line; Q&A: cancel a booking), `stage-run.mjs` (act 2 waits for the booking line, not `.later-item`; show mode has no Cancel booking). Golden logs change in both scenarios (the booking, its verdict and the booked event, new maintenance `inputHash`es) and so do the KPI numbers; list both in the commit message. Rationale cache and Ask preset answers need a prerun.

Tests: the envelope books a routine window in a yellow zone whose crew's shift ends when the window starts, and rejects one into a locked zone, into an orange zone, and with people there during the window; it rejects Maintenance switched off (E6). The act 2 booking appears in the golden log with its verdict, and no inbox item or "later" line comes from it. The act 4 repair is still a person's decision; a rejected repair leaves the booking, an approved one supersedes it. Cancel booking counts only from a person's source; afterwards Maintenance does not re-book, and the fan tile changes to the expected failure. The fan rule gives 120 / 240 in the main scenario, pinned in `KpiTests`. Cancel booking is absent in show mode. Plain language holds for the new texts.

Deferred (user, 2026-11-20): an act 6 "back to production" after section-3 is unlocked. Note for when it is picked up: at T+30:00 no route into section-3 would be allowed, because Safety Risk only re-scores on new events and section-4 stays orange (E2, E3 next to it, E7 in section-1); it needs Safety Risk to re-score when evidence ages out (windows: seismic 30 min, fan 15 min, blast 60 min), a time jump in the script, and a decision on whether a person hands the trucks back to Fleet Dispatch.

Sources for the next ones: `docs/storyboard.md` (storyline review, 2026-11-19; the reference for every change to the main scenario's flow), `docs/ux-plan.md` (usability review, 2026-11-19; all done) and `docs/improvement-plan.md` (review of increments 0–18 against `docs/capstone.md`; increments 19–22 done). Items 24–31 of the improvement plan (27 done, 23 open) are the backlog; move one here when it is picked, with the user.

Notes that hold for the next increments:

- People (22c, decision 0006): a person an agent's output is about is a `PersonChip` on the card and, if `People.HasFigure`, a figure on the map; a new output that needs a person gets a `PersonLine`. Never show a person id. A new pair of outputs where one builds on the other's finding in the same moment may need an order in `RevealQueue` like roster before window.
- UI goes into the control room (`ControlRoom.razor`, decision 0006), not into the old pages. Decide for every new control whether an act uses it (show mode) or it is for questions (Q&A mode, `ModeControls`; `docs/storyboard.md` "Q&A · after Show summary"), and extend `showModeOnly` in `stage-run.mjs` if it is a Q&A control. The header is full at 1920×1080 (presenter's controls, site-wide switches; increment 22 had to put the KPI strip over the map instead); check every addition there with a screenshot. Use the provenance look of 18c for anything new. A new "Needs a person" item shows only after the reveal has shown its event (`NeedsAPerson`, 19). Route badges are placed by `MapLayout.BadgePoints` (19).
- Heartbeats (20, decision 0014): every agent that is switched on and the safety host (`safety-layer`) publish one per clock tick; the kernel does not log them. A test that runs only part of `DemoComponents` (like `PanelTests`) must host the rest as they are, heartbeat included, or run the world with `FleetSimulator(watchSafetyLayer: false)`; otherwise autonomous trucks stop `fail-safe` on the third tick.
- People's commands (21, decision 0015): `human.command` counts only from a people's source (`HumanCommand.FromPerson`); a new component that reacts to one must use it. The envelope takes `zone.lock` and the fleet `fleet.halt.lifted` only from the exclusion zone controller.
- A person's dispatch goes through the inbox's route pre-check (`RouteCheck`, 22a, decision 0012): a change to the envelope's rules or inputs changes the dispatch cards too; `ShowModeTests` pins that both agree.
- Fan downtime (22, decision 0016) counts approved maintenance windows; improvement item 23 (booked windows) is what makes it non-zero.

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
- [ ] 23 Maintenance acts at L3
