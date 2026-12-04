# Bahamut – Agentic Mine Safety Demo

[![CI](https://github.com/joergjo/bahamut-dotnet/actions/workflows/ci.yml/badge.svg)](https://github.com/joergjo/bahamut-dotnet/actions/workflows/ci.yml)

Scaffold for the demo "Agentic AI in a platinum mine" (management cut, acts 2–6).
.NET 10, NATS JetStream as the bus, a local LLM (gemma4:26b via Ollama) used only for rationale text.

## Guiding principles in the code

- **Agents are pure functions:** `IAgent<TState>.Decide(state, event) → (state, outputs)`. No system time, no randomness, no I/O.
- **Simulated clock:** All times are `SimTimeMs` relative to T+0. Real time only sets the simulator's pace. A tick every simulated minute (`bahamut.sim.tick`, compiled into the scenario) lets trucks arrive and locks release on time; the kernel plays the same ticks (decision 0013).
- **The LLM explains, it never decides:** After the decision, the host takes the rationale from a cache keyed by model, prompt version and `InputHash`. On a cache miss the agent publishes at once with a deterministic template text, and a Microsoft Agent Framework agent (stateless, no tools, temperature 0, fixed seed, reasoning off) writes the model's text into the cache in the background for the next run (decision 0007). Without a model, the template text is used.
- **Agents act within guard rails:** an agent may act on its own only where the safety envelope checks it first: Fleet Dispatch's routes, and since increment 23 Maintenance's routine bookings. Anything about people, or re-entry into an orange zone, stays a person's decision.
- **Ask the model, read-only:** in Q&A mode a person can ask about a selected output; the local model answers from that output's evidence chain only, behind the same cache and fallback, checked against the evidence before it is shown, labelled as model text, and nothing it writes changes a decision or goes on the bus (increment 27).
- **Swappable LLM provider:** `ChatClientFactory` in `Bahamut.Llm` is the only code that knows the provider (Ollama today); everything else sees `IChatClient`. See `docs/decisions/0001-agent-framework-for-rationales.md`.
- **One bus, one audit trail:** Everything runs under `bahamut.>` into JetStream. Since increment 31 (decision 0021) two streams keep it: `BAHAMUT`, the audit trail, for three years, and `BAHAMUT_PEOPLE`, worker data (crew positions, shift rosters), for 30 days (demo values, `AuditStreams`). Nobody deletes or purges either.
- **Worker data (increment 31, POPIA):** only the safety officer sees how long a person would work ("⚠ 10 h 35 min"); everyone else sees "⚠ over 10 h". What is monitored and why, retention and union consultation are in [docs/governance.md](docs/governance.md).
- **The record says who caused what (increment 30a, decision 0022):** an event that follows from a person's decision, command or dispatch by hand names that action as its `cause`. The kernel and the live hosts stamp it as they hand events on, never an agent, and the fleet's haul-cycle progress in the same minute does not inherit it. The incident report reads the chain back and the effect forward from JetStream.
- **Who may do what (increment 29, decision 0020):** every process signs in to NATS as its own user and may publish only its own subjects (`BusPermissions`, rendered into `deploy/nats/nats.conf`): only the safety host publishes approvals and halts, only the control room and the simulator's scripted people publish people's decisions and commands, and nobody deletes the audit stream. The kernel enforces the same table. People sign in to the control room by name, one role each, and every decision and command records the person.
- **Kill switch per agent:** `bahamut.control.killswitch.<agent>` with `{"action":"kill"}` or `"resume"`. The agent goes silent, the envelope rejects its proposals (E6), and killing fleet dispatch puts autonomous trucks into manual dispatch (see "Control and resilience").
- **Kill switches at every level, started by people:** besides each agent's switch, a person can switch autonomy off (every autonomous truck waits for a person) or all agents off (a site-wide kill switch), stop work in a zone (only a person resumes it) or evacuate it: `bahamut.human.command`, executed by the safety layer and the simulated world (decision 0015).
- **Success measures, as demo values:** tonnes per truck-hour, autonomous utilization, stopped minutes, people's exposure and fan downtime come from the event stream, live in the control room and in the kernel, next to a radio baseline without agents (decision 0016).
- **Silence fails safe:** the safety host and every agent that is switched on publish a heartbeat on every clock tick (`bahamut.heartbeat.<component>`). Without Safety Risk's, the envelope stops trusting its risk levels (E4); without the safety host's, the simulated fleet stops its autonomous trucks (decision 0014).

## Projects

| Project | Contents |
| --- | --- |
| `Bahamut.Contracts` | Events, subjects, mine layout, bus abstraction, in-memory bus, who may publish what (`BusPermissions`), which stream keeps what for how long (`AuditStreams`, increment 31), what a person's action caused (`Causes`) and reading the record back (`IEventRecord`, `RunRecord`, increment 30a) and the control room's people (`Staff`) (no packages) |
| `Bahamut.Scenario` | Scenario model and compiler: script → deterministic event sequence; fleet and crew simulators; the radio baseline's people (`RadioPeople`) (no packages) |
| `Bahamut.Agents.Core` | Agent contract, host loop, replay, rationale providers (cache, template, model in the background), versioned prompt templates, rationale rubric, the grounding check for answers (`AnswerGrounding`) (no packages) |
| `Bahamut.Llm` | `ChatClientFactory` (provider from configuration), `AgentFrameworkRationaleProvider` (Microsoft Agent Framework, OllamaSharp), `RationaleEvaluation` (rubric as Agent Framework local evaluation), `GroundedAnswerProvider` and `AnswerEvaluation` (Ask's model call with a timeout and its grounding check, increment 27) |
| `Bahamut.Bus.Nats` | NATS JetStream bus (NATS.Net); each host connects as its own NATS user (increment 29) |
| `Bahamut.Simulator` | Plays `scenarios/*.yaml` onto the bus, with presenter pauses and gates for people's steps (`--live-inbox`, `--live-panel`), reports `sim.status`, runs the simulated world live, and in panel mode stays up and takes start, continue, speed and reset from the panel (YamlDotNet) |
| `Bahamut.Agents` | Agent decision logic and prompt templates (no packages): `SafetyRiskAgent` (L2) fuses seismic, ventilation, blast, methane and crew data → TARP level + recommendation, and lowers a level on the clock once its evidence ages out (increment 37); `FleetDispatchAgent` (L3) re-plans autonomous trucks within the safety envelope; `MaintenanceAgent` (L3) proposes and brings forward fan maintenance windows; `ShiftPlanningAgent` (L2) reassigns withdrawn crews and flags fatigue violations |
| `Bahamut.Agents.SafetyRisk`, `Bahamut.Agents.FleetDispatch`, `Bahamut.Agents.Maintenance`, `Bahamut.Agents.ShiftPlanning` | Hosts for the agents: NATS, configuration, LLM rationales (shared setup in `Bahamut.Llm.AgentHosting`) |
| `Bahamut.Demo.Kernel` | Deterministic kernel: scenario and all components in one process via a FIFO queue, no bus, no LLM; success measures with agents and in the radio baseline (`--baseline`); rationale and preset-answer cache check (no packages) |
| `Bahamut.Safety.ExclusionZone` | Exclusion zone controller (safety layer, not an agent): blast → zone lock, seismic ≥ M1.5 → fleet halt, methane ≥ 1.0 % → zone lock and fleet halt, people and an autonomous truck in one zone → fleet halt, halt lifted once its causes have cleared (no packages) |
| `Bahamut.Safety.Envelope` | Safety envelope (safety layer, not an agent): checks proposed fleet commands against rules E1–E7 and E11 and an agent's maintenance bookings against E8–E10, approves or rejects, and withdraws a booking that leaves the guard rails before its window (increment 34; no packages) |
| `Bahamut.Safety.Host` | Runs the safety layer (exclusion zone, envelope) on NATS |
| `Bahamut.Presentation` | What the UI and the kernel table show, without Blazor: short event texts (`EventText`), the agent feed model (`Feed`, filters, categories, tones, agent activity), the mine map model and layout (`MineMap`, `MapLayout`, trucks between nodes in `TruckMotion`), the safety officer inbox (`Inbox`), the presenter panel (`LiveControl`), the control room's activity column and "Needs a person" order (`ActivityStream`, `NeedsAPerson`), the success measures and the radio baseline (`KpiMeter`, `RadioBaseline`, `KpiStrip`, `KpiTiles`), Ask's preset questions, prompt over an evidence chain and template answer (`Ask`, `Prompts/ask.prompt.txt`), the incident report on a person's action (`IncidentReport`, increment 30a) (no packages) |
| `Bahamut.Web` | Blazor Server UI (global Interactive Server): the control room (map, "Needs a person", agent activity, presenter controls and kill switches on one page), the full log, and the older map, inbox and panel pages as fallbacks; publishes people's decisions and commands and the presenter's commands; answers Ask in its own process (`AskService`, nothing on the bus) and fills the preset answers (`--fill-answers`); prints the incident report from the record (`/incident`, increment 30a) |
| `Bahamut.Tests` | xUnit: wildcards, simulated time, compiler, agent logic, determinism, kill switch and manual-dispatch fallback, agent feed model and bus listener, mine map model and layout (driven by the golden log), provenance, model-text labels, map callouts and verdicts, trucks between nodes, one-shot effects and act captions (pinned against both golden logs), the storyline (step-by-step reveal, quiet maintenance window, maintenance and fatigue in the inbox, end card), plain language (rule catalogue, texts without codes, proposal and verdict as one line, short cards, end card on confirmation), inbox model, control room activity column and "Needs a person" order, step actors, gates and kernel equivalence of an inbox decision, presenter panel, run reset in hosts, methane TARP, rule X4 and the methane scenario, people's commands (stop-work and rule X7, evacuate, autonomy and all agents off/on, each at a gate with a pinned log; nothing an agent publishes lifts a person's lock), the people geofence ahead of the truck (a property test over every route and crew placement), success measures (pinned against both golden logs) and the radio baseline (pinned logs and values, the kernel's rules, scenario recognition, the live strip), simulator director and a fully live run against the golden log, cache, background rationale calls and cache check, skills rules in shift planning (a failing fan needs a fitter on shift, a section needs a supervisor), maintenance bookings (envelope rules E8–E10, a rejected booking goes to a person, cancel-booking only from a person, booking and cancel callouts, fan downtime planned against unplanned), Ask (presets, prompt holds only the chain, stable preset keys, grounding check, template answer on failure or timeout, nothing published), rationale provider with a fake `IChatClient`, prompt versions, rubric and rationale evaluation set (live run opt-in), demo kernel and golden log |

## Getting started

For the stage, one command starts everything (NATS, safety layer, agents, web UI, simulator in panel mode) and checks the rationale cache; see [Stage operation](#stage-operation):

```bash
scripts/demo.sh start --open   # then run the show from the control room, http://localhost:5080; scripts/demo.sh stop ends it
```

Step by step, for development:

```bash
dotnet build
dotnet test

# Whole scenario in one process, no NATS, no model: prints every event as a table
dotnet run --project src/Bahamut.Demo.Kernel                  # or: -- --jsonl
dotnet run --project src/Bahamut.Demo.Kernel -- methane-section-2   # the reserve scenario
dotnet run --project src/Bahamut.Demo.Kernel -- --baseline    # the radio baseline: no agents, people on the radio
dotnet run --project src/Bahamut.Demo.Kernel -- --check-cache # is every rationale cached for the show?
dotnet run --project src/Bahamut.Demo.Kernel -- --nats-config > deploy/nats/nats.conf  # after a change to BusPermissions

docker compose up -d          # NATS with JetStream on :4222, monitoring on :8222, one user per process (deploy/nats/nats.conf)
ollama pull gemma4:26b        # optional; without a model: --no-llm

# Terminal 1: deterministic safety layer
dotnet run --project src/Bahamut.Safety.Host

# Terminals 2 and 3: agents
dotnet run --project src/Bahamut.Agents.SafetyRisk            # or: -- --no-llm
dotnet run --project src/Bahamut.Agents.FleetDispatch         # or: -- --no-llm
dotnet run --project src/Bahamut.Agents.Maintenance           # or: -- --no-llm
dotnet run --project src/Bahamut.Agents.ShiftPlanning         # or: -- --no-llm

# Terminal 4: web UI, then open http://localhost:5080 (control room) or /log (full event log); sign in as a person first
dotnet run --project src/Bahamut.Web

# Terminal 5: scenario (press Enter at the pauses; avoid --fast, it outruns the agents and turns the heartbeat fail-safe off)
dotnet run --project src/Bahamut.Simulator -- scenarios/seismic-after-blast.yaml
# or let the safety officer decide in the inbox (the simulator waits at T+15:00 and T+16:00; Enter skips):
dotnet run --project src/Bahamut.Simulator -- scenarios/seismic-after-blast.yaml --live-inbox
# or run the whole show from the browser: start, pauses, decisions and act 5 in the control room, http://localhost:5080
dotnet run --project src/Bahamut.Simulator -- scenarios/seismic-after-blast.yaml --live-panel --live-inbox
```

To watch the bus without the UI (with the `nats` CLI): `nats sub "bahamut.>"`. Agent and safety hosts start every scenario run from scratch (decision 0009), so the scenario can be played again without restarting them.

### Demo kernel and golden log

`Bahamut.Demo.Kernel` runs a built-in scenario (`BuiltInScenarios`, kept identical to `scenarios/*.yaml` by a test) with all components in one process. Each scenario event goes to every component in registration order (safety layer first, from increment 2, then agents); their outputs join a FIFO queue that is drained before the next scenario event. Agents run through the same `AgentComponent` as the live `AgentHost`, with template rationales.

The full event log of each built-in scenario is pinned in `tests/golden/<scenario>.jsonl` (JSON Lines, LF): `seismic-after-blast.jsonl` for the main scenario, `methane-section-2.jsonl` for the reserve scenario. The golden-log test fails on any change to decisions, ids, order or payloads. After an intended change (weights, thresholds, timings, new components), regenerate it, review the diff and mention it in the commit message:

```bash
BAHAMUT_UPDATE_GOLDEN=1 dotnet test -- --filter-method "*golden_log"
```

### Success measures and the radio baseline

After the table, the kernel prints the capstone's success measures for the run with agents and for the **radio baseline**, over the same time (the whole run, the script plus an hour; decision 0016). All of them are demo values from a simulated mine:

| Measure | How it is counted |
| --- | --- |
| Tonnes per truck-hour | 60 t per load dumped at the crusher (increment 26a) over the hours every truck was on the board |
| Autonomy | Share of the autonomous trucks' time at work: en route with no zone ahead that the safety layer has closed (increment 32), loading in an open zone or dumping at the crusher (increment 26a; waiting its turn included) |
| Stopped | Autonomous truck-minutes not at work: idle with no task, halted, waiting for a person, stopped fail-safe or heading for a closed zone |
| Exposure | Person-minutes in a zone the safety layer has closed (locked or halted); it stands in for lost-time injuries |
| Fan downtime | Minutes a failing fan is out of service, booked or expected (increment 23): a window planned before the fan fails (booked by Maintenance or approved by a person) counts its two hours; a fan nobody planned for fails 10 h after its first rising reading and is out for 4 h. Over the fan's own horizon, hours past the run |

The radio baseline plays the same scenario without agents: the world and the exclusion zone controller run, there is no envelope, and the script keeps only the world's steps. People act on the radio after fixed delays, each only while the zone is still closed. The controller stops trucks heading into a closed zone after 5 minutes and, after 10 minutes, sends the empty manned trucks whose loading point it is to the nearest open loading point (increment 36); the shift boss calls the crews out after 10 minutes (`RadioPeople`). The controller re-dispatches only on a closure: after a dump a driver goes back to the same loading point, and autonomous trucks stay stopped, as today's standing orders say. `--baseline` prints the baseline's event table.

| Scenario | With agents / radio baseline |
| --- | --- |
| `seismic-after-blast` | 37.9 / 28.4 t per truck-hour, autonomy 72 % / 9 %, stopped 54 / 173 truck-min, exposure 18 / 60 person-min, fan downtime 120 / 240 min |
| `methane-section-2` | 52.2 / 39.1 t per truck-hour, autonomy 95 % / 17 %, stopped 5 / 76 truck-min, exposure 0 / 12 person-min, fan downtime 240 / 240 min |

With agents, people leave the closed zone sooner (the approved withdrawal), at no cost in autonomy: in the main scenario truck-a drives to work for 17 minutes in both runs, until section-4 is halted, and truck-c waits at the crusher. Act 5's kill switch hands two idle trucks to people, so it costs nothing either (increment 32). Act 6 (increment 37) makes the difference: at T+30:30 a person switches Fleet Dispatch back on, both autonomous trucks are handed back and work until the end within the guard rails, and truck-a dumps the main scenario's first autonomous load at T+1:06:00 (truck-c starts dumping at T+1:29:00, too late to count). By radio nobody re-plans an autonomous truck, so they stay where they stopped. In the methane scenario Fleet Dispatch re-plans truck-a to section-4, where it loads and hauls (one load dumped at T+1:04:00), after a proximity alert has stopped it on the ramp for 5 minutes (increment 25); by radio it waits out the lock, and the people geofence then halts it on the ramp before crew-c's section-2 (increment 33), where it waits with no load. Loads count when they are dumped at the crusher (increment 26a): the manned truck-b delivers two in each scenario (main: T+41:00 and T+1:27:00), in both runs. The manned truck-d (increment 26b) has a loading point that closes (section-3 by the blast, section-2 by methane), and with agents Fleet Dispatch advises its driver to load elsewhere at once. By radio, in the main scenario the controller stops it at the crusher at T+05:00 and sends it to the nearest open loading point, section-1, at T+10:00 (increment 36): it delivers its load too, nine minutes after the run with agents (T+56:00 against T+47:00), so truck-d's loads are even. The agents' advantage there is time, not a load nobody would fetch. In the methane scenario section-2 opens again after 4 minutes, before the controller's call is due, so by radio truck-d waits out the lock and loads in section-2 among crew-c (4 / 3 loads, the difference being truck-a's re-plan). In the main scenario the loads are 4 / 3: the difference is truck-a's autonomous load after act 6. Until act 6 the business case is safety at no cost in productivity (exposure and fan downtime); act 6 adds production that comes back within the guard rails, which by radio it does not. Autonomous fleet productivity also shows in the methane scenario. The tonnes are demo values from a short run. In the methane scenario the gas lock at T+10:00 withdraws fan-2a's booking (increment 34) and nobody approves its window during the show, so the fan is expected to fail in both runs (240 / 240). The numbers are pinned against both golden logs.

### Pre-generating rationales (for the stage)

Agents never wait for the model (decision 0007): on a cache miss they publish at once with the template text, and the model writes its text into `rationale-cache/` in the background. The show then plays the model's texts from the cache, with no latency and byte-identical. To fill the cache, `scripts/demo.sh prerun` starts the hosts with the model, plays the scenario once at normal pace with the hour after it (`--run-on`, as in the cache check's kernel run; increment 25), lets the agents finish their model calls, writes the preset answers of Ask (see below) and runs the check (about three minutes with gemma4:26b). By hand: start all hosts from the repository root without `--no-llm`, play the scenario once at normal pace with `--run-on` (press Enter at the pauses right away; no waiting needed), then check:

```bash
dotnet run --project src/Bahamut.Simulator -- scenarios/seismic-after-blast.yaml
dotnet run --project src/Bahamut.Demo.Kernel -- --check-cache   # exit code 0: complete, 2: entries missing
```

The check runs the kernel to find every rationale the scenario needs (fifteen for the main scenario: `safety-risk/v2` ×1, `fleet-dispatch/v1` ×10, `fleet-advice/v1` ×1, `maintenance/v4` ×2, `shift-planning/v1` ×1) and lists the missing cache files. It reads `BAHAMUT_RATIONALE_CACHE` and `Llm__Model` (or `--cache=dir`, `--model=tag`; defaults `rationale-cache` and `gemma4:26b`). If entries are missing, let the hosts finish (on Ctrl+C a host waits for pending model calls, up to `Llm__ShutdownTimeoutSeconds`, and logs what it could not write) and play once more. Any change to the scenario or a prompt version invalidates cached texts; the check notices that.

The check also lists the **preset answers** of Ask (increment 27, prompt `ask/v1`; 50 for the main scenario, 34 for the methane scenario): every preset question on every line the activity column offers at the end of the run. An answer's key covers the question and the evidence text, including the agents' rationale texts, so the kernel plays with the texts the cache holds and the answers come second: `dotnet run --project src/Bahamut.Web -- --fill-answers [--scenario=name]` writes the missing ones with the model (about 15 s; exit code 2 if an answer failed the grounding check and is not cached). `scripts/demo.sh prerun` does both. Free questions are cached when asked, never required. Ask's timeout is `Ask__TimeoutSeconds` (default 8) in the web host, which reads the same `Llm` settings (`src/Bahamut.Web/appsettings.json`).

Configuration via environment variables: `NATS_URL`, `BAHAMUT_RATIONALE_CACHE`.

LLM settings live in the `Llm` section of `src/Bahamut.Agents.SafetyRisk/appsettings.json` and can be overridden with environment variables:

| Setting | Environment variable | Default |
| --- | --- | --- |
| Provider | `Llm__Provider` | `ollama` (the only provider so far) |
| Model (also the cache's model tag) | `Llm__Model` | `gemma4:26b` |
| Endpoint | `Llm__Endpoint` | `http://localhost:11434/` |
| Seed | `Llm__Seed` | `42` |
| Request timeout | `Llm__TimeoutSeconds` | `120` |
| Wait for pending model calls on shutdown | `Llm__ShutdownTimeoutSeconds` | `120` |

If the model is unreachable, times out, or returns an empty or truncated answer, nothing is cached and the next run shows the template text again.

### Stage operation

`scripts/demo.sh` runs the demo on the presenter's Mac with one command (decision 0010; bash, Docker, .NET SDK):

| Command | What it does |
| --- | --- |
| `start [--no-build] [--no-llm] [--open] [--scenario=name]` | Starts NATS (Docker) if needed, builds, checks the rationale cache (warns if incomplete), then the safety host, the four agents, the web UI on :5080 and the simulator with `--live-panel --live-inbox`, each after the previous one is listening. About 8 s from cold. |
| `prerun [--no-build] [--scenario=name]` | Fills the rationale cache with the model (needs Ollama with `gemma4:26b`), then runs the check. |
| `check [--scenario=name]` | The rationale cache check only. |
| `status` | Which demo processes run, and whether NATS, the web UI and Ollama answer. |
| `stop [--nats]` | Stops the processes the script started (agents wait for pending model calls); `--nats` also stops NATS. |

NATS runs from `deploy/nats/nats.conf` (increment 29): one user per process. `start` refuses a NATS without users (one started before increment 29), and since increment 31 a compose NATS that started before `nats.conf` last changed (NATS reads it only at start; increment 31 added the worker-data stream): `scripts/demo.sh stop --nats`, then `start` again, and the streams' data stays. In the control room, sign in as Thandi Mokoena (safety officer) before the show; `stage-run.mjs` does the same.

`--scenario=name` plays `scenarios/<name>.yaml` (default `seismic-after-blast`); for the reserve scenario use `--scenario=methane-section-2` with `start`, and fill its cache once with `prerun --scenario=methane-section-2` (both scenarios share the cache directory). It refuses to start while other `Bahamut.*` processes run or port 5080 is taken (they would share the bus). Logs and process ids are in `.demo/` (not in git). The show runs offline: everything talks to localhost only, and with a complete cache the model is not called.

`node scripts/stage-run.mjs` plays acts 2–6 in headless Chrome in the control room, the way the presenter does (start, Continue once to reveal act 3 and once to go on, approve at the safety officer's gate, wait for the rejection warning on the Fleet Dispatch chip, switch it off at the act 5 gate and back on at the act 6 gate), without leaving the page; afterwards it fails unless every rationale in the log and under "Needs a person" is the model's text. With `--scenario=methane-section-2` it plays the reserve scenario instead (continue at the T+06:00 and T+10:00 pauses, approve at the T+08:00 gate); the demo must have been started with the same `--scenario`, or the script stops right after the start and says so. With `--record=file.mp4` it records the run as the fallback video (1920×1080, about three minutes, no narration); `--shots=dir` saves screenshots of the control room at acts 2, 4, 5, 6 and the end. The run checks show mode during the acts (no Q&A controls) and, after Show summary, that the Q&A controls appear (increment 22a) and that Ask answers "What was decided, and why?" on the rejected repair with model text from the cache, in view without scrolling (increment 27; `--allow-template` accepts the template), and that the approved withdrawal's incident report names the person, Safety Risk's recommendation and the crew move (increment 30a); `--qa-dispatch` then also dispatches truck-a by hand back to the crusher. Rehearsal steps and what to do when something goes wrong: [docs/rehearsal-checklist.md](docs/rehearsal-checklist.md).

### Rationale prompts and quality

- **Versioned prompts:** each agent's rationale prompt lives in a template file, e.g. `src/Bahamut.Agents/Prompts/safety-risk.prompt.txt` (embedded in the assembly). Its header carries `name` and `version`; bump the version whenever the text changes. A test pins the hash of each released prompt text, so an edit without a version bump fails CI.
- **Cache key:** `rationale-cache/{model}-{promptVersion}-{inputHash}.json`. A new prompt version never serves text written for an older prompt; after a bump, play the scenario once and run `--check-cache`.
- **Rubric** (`RationaleRubric`, deterministic): at most three sentences and 90 words; no numbers, times or identifiers that are not in the facts; no safety actions beyond the recommendation; no directive wording ("should", "must"); names at least two signals and links them with an interaction cue.
- **Ask (increment 27):** `src/Bahamut.Presentation/Prompts/ask.prompt.txt` (`ask/v1`, pinned like the others) over the selected output, its own explanation (an agent's rationale, or a safety-layer rule in words), what a person's decision on it does, and its evidence chain in the control room's plain words, oldest first (same-time events ordered by text, so a live run asks what the kernel derived). The answer must pass a deterministic grounding check (`AnswerGrounding`, run through `LocalEvaluator`) before it is shown or cached: at most four sentences and 110 words; every number, time and name (zone, node, truck, crew, fan, agent) in the evidence; no directive wording or imperatives ("you should approve", "Approve the repair."); no codes, ids or scores. A failed check shows the template answer, labelled "the model's answer did not match the evidence", and caches nothing.
- **Evaluation set:** the main scenario's recommendation plus two variants (strong seismic event without blast; all signals at TARP red). In CI, recorded gemma4:26b reference rationales run through the rubric via Agent Framework's `LocalEvaluator`. Against the live model (opt-in):

```bash
BAHAMUT_LIVE_LLM=1 dotnet test -- --filter-method "*Live_model*" --report-xunit-trx
```

Temperature 0 and a fixed seed keep the wording close but not always byte-identical across runs (observed with gemma4:26b on Ollama's MLX runner). The rationale cache is what makes stage runs byte-identical, so pre-generate it before a show.

### Continuous integration

`.github/workflows/ci.yml` restores, builds (Release) and runs `dotnet test` on Microsoft Testing Platform v2 for every push and pull request to `main`, using the SDK pinned in `global.json`. xUnit's TRX report is uploaded as the `test-results` artifact.

Package versions live only in `Directory.Packages.props`; `dotnet outdated` should report nothing to update.

## Control room (web UI)

`Bahamut.Web` runs the whole show on one page, http://localhost:5080 (increment 18b, decision 0006), for one browser window mirrored to the projector at 1920×1080; the page does not scroll. A background service subscribes to `bahamut.>`; all viewers share the same state.

**Sign-in** (increment 29, decision 0020): every page first asks who is at the control room. Pick a person; there is no password, and the choice is kept in a cookie. The people are demo values, one role each:

- Thandi Mokoena, safety officer: decides what agents recommend, stops work, evacuates and cancels a booking.
- Pieter Botha, controller: dispatches by hand and switches autonomy and all agents off or on.
- Lerato Khumalo, presenter: runs the show and decides nothing for the mine.

The header shows who is signed in ("T. Mokoena · safety officer"), with **Switch**. A control outside your role stays visible but disabled ("Needs the controller"). Every decision and command records the person: the activity line reads "T. Mokoena, safety officer: Approved the withdrawal". The presenter's controls and an agent's kill switch are open to everyone signed in. Only the safety officer sees a worker's hours (increment 31, decision 0021): for the controller and the presenter the fitter's chip and figure read "⚠ over 10 h", the card's flag "Fitter would work over 10 h", and the roster in the log "would work more than 10 h per shift". The model's text behind "Why?" and Ask keeps the number.

- **Header:** simulated time, the simulator's state (ready, running, paused, waiting, finished), the run, one caption line (the map's caption at a pause, or who the simulator waits for at a gate), the presenter's controls (Start, Continue — Skip at a gate, Show summary once the end card is there, Reset, speed ×1/×2/×4), the site-wide switches (Autonomy off/on, All agents off/on, in Q&A mode only; see "Presenter controls") and the bus as a dot (green: connected).
- **Show mode and Q&A mode (increment 22a):** during the acts the control room offers only what an act uses: no site-wide switches, no zone commands (a zone click only selects the zone, with a solid outline), an agent's switch only when a gate expects it, and no buttons on a waiting truck's card. Show summary switches every viewer to Q&A mode, which offers all of them for questions (`docs/storyboard.md`, "Q&A · after Show summary"); the next Start or a Reset returns to show mode.
- **Keyboard:** Space continues at a pause (it never skips a gate); R asks to reset, R again resets, Escape cancels; F shows or hides the summary. Keys typed into a form field are ignored.
- **Plain language (increment 18f):** the control room speaks to management (`docs/storyboard.md`, "On-screen language"): no rule ids, event or command ids, TARP ids or scores, risk as a level word. A safety rule says what it means ("runs next to orange section-4"); its id is a tooltip on hover (`RuleText`, `PlainText`). `/log`, `/inbox` and the kernel table keep the technical texts.
- **Agent strip (increment 18g):** one chip per agent with what it did last in plain words ("Withdraw everyone from section-4"). A chip lights up for about two seconds when one of its outputs is revealed (in step with the reveal; there is no lasting "active" state). When three of an agent's route proposals for one truck in a row were rejected by the envelope, its chip turns orange and warns "3 proposals rejected in a row" (an approval or a rejection for another truck starts the count over; stops do not count). The warning fades five simulated minutes after the last rejection (increment 19), so it shows in act 3 and again in act 5. Each chip has a neutral switch ("Switch off", "Switch on" once off); only the switch a presenter gate expects pulses: red to switch an agent off (act 5), green to switch it back on (act 6, increment 37).
- **Who did what (increment 18c):** every element shows its origin the same way on the map, in the activity column and on inbox items: an **agent** in violet with its name (hexagon); the **model's text** as a violet quotation in a serif italic, labelled "written by `<model>` · prompt `<version>`" (template text is plain, labelled "template text, no model"); the **safety layer** neutral with a shield (the rule id is in the log and a tooltip); a **person** in teal with the role (safety officer, controller, presenter); the **world** (sensors, blasts, positions) subdued. The recommendation is the agent's deterministic decision; only the text explaining it is the model's.
- **KPI strip (increment 22):** over the map's top right, five tiles with the run's success measures so far and the radio baseline's at the same simulated time ("18 / 60" exposure; see "Success measures and the radio baseline"), labelled as demo values. The live value is green where the run with agents does better and red where it does worse; tooltips say what each tile measures. A scenario that is not built in shows no baseline. The strip counts every event at once (not through the reveal) and starts over with each run.
- **Map:** the mine map (see below) at about 70 % of the width and the full remaining height, with a one-line legend and the act caption at its bottom edge.
- **Needs a person:** the open inbox items (see "Safety officer inbox") as short cards: the action as the title ("Withdraw crew-a from section-4"), one line on why, at most one flag ("Fitter would work 10 h 35 min (limit 10 h)"), the model's text behind "Why?", and Approve, Reject or Dispatch. A card about a person shows them as a person chip instead of the flag (increment 22c): the roster and the repair in act 4 both carry "crew-a's fitter ⚠ 10 h 35 min" (the flag in words is its tooltip), and the repair adds "Same person, flagged by Shift Planning". Hovering a chip or the figure on the map focuses that person: every chip of theirs and the figure light up; a click keeps the focus until the next click. A truck that waits for a person has one card, "truck-a waits safely at the decline", naming the agent that stopped it; in show mode without buttons, in Q&A mode with the hand-over's Approve and Reject or the dispatch by hand. Effects, ids and evidence links stay on `/inbox`. The item the simulator waits for comes first with a "now" tag and turns the column's border red; at a gate the script's comment is one line the presenter may still edit. The rest newest first (`NeedsAPerson`). An item shows only once the step-by-step reveal has shown the event behind it (increment 19), so act 3's hand-over of truck-a waits for the presenter's Continue like the rest of act 3; the item a gate waits for always shows. A maintenance window a person decides that starts more than an hour ahead needs no decision yet: it is a quiet "later" line below the items (increment 18e), still a proposal for a person. Since increment 23 the routine window at the shift change is Maintenance's own booking, so it shows no card and no "later" line; only a booking the envelope rejects comes here.
- **Step by step (increment 18e):** a simulated moment with more than three agent or safety-layer outputs (T+12:00 in the main scenario, T+06:00 in the methane scenario) is revealed in order, one step every 1.5 s, in the activity column and on the map: sensor, safety layer, Safety Risk, recommendation, each route proposal and its verdict. A shift roster always comes one step before a maintenance window of the same moment (increment 22c): at T+15:00 the audience sees Shift Planning flag the fitter, then Maintenance ask for him. Presentation only (`RevealQueue`, paced by `RevealPump` in the web host); the inbox and the presenter's controls get every event at once, so no item or gate is held back. `/log` and `/map` follow the same pace.
- **One pause, two acts (increment 18g):** at T+12:00 the reveal stops after Safety Risk's recommendation. Act 3 is a chapter of the same pause: Fleet Dispatch's routes, the envelope's verdicts and the truck's moves are held back until the presenter presses Continue (or Space), which reveals them step by step with act 3's caption while the simulator stays paused; the next Continue lets the simulation run on. Every press shows something new. Everything else (gates, the inbox, a kill switch) flows past a held chapter.
- **End card (increments 18e, 18f):** the script's end card makes "Show summary" appear in the header (it pulses); when the presenter presses it (or F), the show's six key sentences cover the map (`docs/storyboard.md`). The clock runs on behind them. A click on the card, or the button again, hides it. It is local to the page: the show is one window mirrored to the projector.
- **Agent activity:** agent outputs, safety-layer events (locks, halts and their lifting, envelope verdicts), people's actions (decisions, dispatch by hand, kill switches, commands such as "safety officer · Stop work in section-3") and survey reports (act 5's bad data, labelled "survey"), newest first, one plain line each ("Safety Risk · section-4 is orange: blast, fan and seismic event together"). A long line wraps to a second one (increment 22a). A route proposal and the envelope's verdict are one line ("Route via the ramp: rejected, runs next to orange section-4"), completed when the verdict arrives; so are an agent's booking and its verdict ("Maintenance · Booked: service fan-4b at the shift change", increment 23). The selected line also shows the agent's rationale as model text and "builds on": the agent, safety-layer and people's outputs it names as evidence, plus how many world events. Sensor readings, fleet telemetry, world events (the map shows them), the simulator's status and the approved command next to the envelope's verdict stay in the log (`ActivityStream`).
- **Evidence chain:** click an activity item or the header of an item under "Needs a person" to select it (click again, or "Clear selection", to deselect). The column highlights the outputs it builds on; the map shows their callouts and verdicts, outlines the zones they concern, marks the world events behind them and names those in one line at the bottom (`FeedFocus.ChainOf`). A person's decision builds on the item it decided (increment 27).
- **Cancel booking (increment 23, Q&A mode only):** a selected booking of Maintenance offers **Cancel booking** and a confirmation (not once the safety layer has withdrawn it, increment 34: the entry then reads "Booking withdrawn by the safety layer", and so does the fan's callout). It sends the safety officer's `human.command` (`cancel-booking`); the booking goes, the fan's callout says "booking cancelled by the safety officer", and the fan tile shows the fan's expected failure again. Asked about it, Ask has presets of its own ("Why did the agent book this?", "What happens if a person cancels it?").
- **Ask with the model (increment 27, Q&A mode only):** the selected activity entry (a card selects its entry too) offers two or three preset questions for its kind of output ("Why this level?", "Why was this needed?", "What happens if a person approves?") and a question field. The local model answers from that entry's evidence chain only, which stays highlighted while the answer is open; "Asking the model..." while it waits (8 s at most). The answer is labelled "model text · `<model>` · from N pieces of evidence"; without a model (`--no-llm`), on a failure or a timeout it is the evidence chain in plain words, labelled "template"; an answer that strays from the evidence shows that template with "the model's answer did not match the evidence". Asking publishes nothing and decides nothing. Preset answers come from the cache (see "Pre-generating rationales").
- **Incident report (increment 30a, Q&A mode only):** a selected person's action (a decision, a command, a dispatch by hand) offers **Incident report** below Ask. It opens in a new tab, read from the record in JetStream, not from the screen. It shows who acted, in which role, when and with what comment, and what the action means. **What it rests on** lists the evidence and the agent's recommendation, oldest first, each agent output with its rationale (model or template), prompt version, agent version and input hash. **What it caused** lists every event that names the action as its cause, or says nothing on the bus followed. **About this record** names both streams and their retention, and any evidence the record no longer holds. A worker's hours appear only in the safety officer's copy. **Print** prints it without the header. `/incident` lists the latest run's people's actions (decision 0022).
- **Navigation:** control room and log only. `/map`, `/inbox` and `/panel` still work as fallbacks; the show does not use them.

### Log

http://localhost:5080/log lists every bus event, for audit and technical follow-up questions; it is not part of the show.

- **Rows:** simulated time, source, subject and a short text (the same texts as the kernel table), newest on top. Colour marks what needs attention: red for locks, halts, orange or red risk, recommendations and kill switches; orange for rejections, flagged rosters and stopped trucks; yellow for a person's decisions and yellow risk. Items only a person may act on carry a "needs a person" badge.
- **Expand:** click a row with ▸ to see the rationale (with model and prompt version) and the evidence ids.
- **Agents:** one chip per agent with its outputs and last time; the agent that published last is highlighted, a killed agent is marked.
- **Filters:** "Hide sensor noise" hides sensor readings and fleet positions; a source filter shows one component.
- **Clock:** ticks of the simulated clock (`sim.tick`, every simulated minute) move the time in the header of every page but are not shown as rows.
- **Runs:** a new scenario run (its first event, `sim-0001`) clears the log, the map, the inbox and the activity column. The UI only shows events received since it started, so start it before the scenario. The UI reconnects to the bus on its own.

### Mine map

The map in the control room (also alone at http://localhost:5080/map, decision 0006) draws the mine as a schematic plan, not to scale: the crusher on the surface, the decline, sections 1–4 on the level drive and the ramp below them, with the fixed roads between them.

- **Zones** in their TARP colour with their level and since when ("orange since T+00:12:00"); no score, because Safety Risk reports only level changes and a score could be stale (the feed lists every reported score with its time); a locked zone is hatched and shows the lock's reason; "HALT" marks a zone where the exclusion zone controller halted autonomous vehicles.
- **Trucks** drive along the roads (◆ autonomous, ● manned; increment 18d): a driving truck's place is worked out from its route, the speed (200 m/min) and the simulated time, so every clock tick moves it and a short transition smooths the step (`TruckMotion`). Two trucks on one road drive side by side. A truck that is not driving stands in its node's slots. A stopped truck (halted or waiting for manual dispatch) is marked "STOP". Manned trucks are background (increment 18e): drawn subdued, with no beat of their own. The route a truck is driving is dashed; on `/map` a side panel also says where it is heading and its loading point.
- **Crews** with their headcount in the zone they are in; a withdrawn crew walks to its muster zone.
- **People (increment 22c):** a person who matters to the story is a small figure left of their crew's name and walks with the crew; today that is the fitter (the qualification maintenance work needs), so only crew-a has one. When a shift roster flags them, the figure turns orange with a warning mark, "⚠ 10 h 35 min". A maintenance window brought forward draws a dashed agent line from its callout to the person it needs, "needs this fitter", from the moment it is revealed until a person decides on it (`PersonFigure`, `PersonLine`, `People`). The figure is named "crew-a's fitter", never by the person id.
- **A person's zone commands (increment 21):** in the control room a click on a zone opens its actions: **Stop work** (or **Resume work** once a person stopped it) and **Evacuate** (when people work there), each with a confirmation. Stop work locks the zone ("stop-work by safety-officer") and halts autonomous vehicles there until a person resumes work (rule X7); evacuate withdraws its crews to the muster zone as an approved withdrawal does. Click the zone again or × to close.
- **Events animate once** (keyed by the event id): a ring for a blast, a ripple for a seismic event, a shaking fan for rising vibration, a gauge against the methane limit for a gas reading. They stay for a simulated minute. Zone colours fade into a new level, a lock's hatching fades in, and a halt gets a stop sign.
- **Act caption** at the bottom edge: one line from the script (a pause's note, or a `caption:` step) saying what is happening, until the next one (see "Scenario captions").
- **Proposed routes and verdicts:** every route Fleet Dispatch (violet) or the controller (teal) proposes is drawn with the envelope's verdict on a badge on the route, at the first free place from the middle of its longest leg outwards (increment 19: badges keep clear of each other, of callouts, zones and the crusher and decline, `MapLayout.BadgePoints`): dashed while it waits, "✓ approved" (solid) or the broken rule in words, "✗ next to orange zone" (red; the rule ids are a tooltip). "The agent proposes, the safety layer disposes" as a picture. After five simulated minutes the badge hides and an approved route gives way to the truck's own route; a rejected route stays faded. Hover a route to see its badge again.
- **Agent callouts** at the object they concern: Safety Risk's level above the zone (no score), with dashed lines from the evidence it fused (seismic event S, fan vibration F, gas G, blast B, crew P) to the callout; a survey report is mark Q at its zone (shown when a selected route builds on it, increment 18g); maintenance windows below the equipment's zone ("booked for the shift change" once the envelope booked Maintenance's window, increment 23; "repair now, needs a fitter" when brought forward; "repair rejected by the safety officer" once a person decided, increment 18e; "booking cancelled by the safety officer"); shift rosters below the zone the crew moves to (a flagged roster with its flag, "fitter would work 10 h 35 min"). A newer callout replaces the older one of its kind (per zone, per crew). Callouts fade after five simulated minutes (they stay while the simulator pauses or waits) and come back when the zone is hovered or the item selected (`MapCallout`, `RouteProposal`).
- A new scenario run clears the map, as it clears the feed.

### Scenario captions

The act caption at the bottom of the map comes from the scenario file (increment 18d): every pause's `note`, and `caption:` steps for moments without a pause. In the main scenario they are the key sentences of [docs/storyboard.md](docs/storyboard.md), one per act plus the prologue (increment 18e). Acts 2 and 3 both happen at T+12:00 and share one pause (increment 18g): act 3's caption is a chapter, a caption step with `holds` right after the pause at the same time:

```yaml
  - at: "T+12:00"
    caption: "Act 3: agents may move trucks within guard rails; people move people"
    holds: [fleet-dispatch, safety-envelope, fleet-sim]
```

The simulator publishes a chapter together with its pause; the control room holds it, with the outputs of the named sources at that time, until the presenter's next Continue (see "One pause, two acts" above). Without a Continue (`--no-pause`) the next moment releases it. A caption step has nothing but `at`, `caption` and optionally `holds`; a caption shows until the next one and fits in 70 characters (a test checks both scenario files). An `endCard:` step (a list of lines, nothing else) provides the end card, which the presenter shows with "Show summary" (increment 18f); the main scenario has one at T+23:00 with the five key sentences. It does not count as a scripted step for the clock, so the clock still runs on an hour after T+20:30. Only the live simulator publishes captions and the end card (`sim.caption`, ids `caption-0001` and so on); the demo kernel never plays them and hosted components never see them, so they change no decision, no `sim-` id and no golden log. The built-in scenarios in code carry no captions.

### Safety officer inbox

"Needs a person" in the control room lists every open item only a person may decide (`human-decision`). http://localhost:5080/inbox shows the same items oldest first, with comments, evidence links and the decided items.

- **Each item** shows the agent that raised it (or `fleet-sim` for a dispatch item), its kind, TARP level, summary, flagged violations and the rationale as model text. A maintenance window names the qualification its work needs, and shows Shift Planning's latest fatigue flags on people with that qualification in the crew that worked the zone (increment 18e): the repair of fan-4b needs a fitter, and the only fitter would work 10 h 35 min. The inbox joins the two; no agent changed for it. Both items carry the same person (`InboxItem.Person`, increment 22c), and the repair says it is the same person Shift Planning flagged (`SamePerson`). On `/inbox` it also lists its evidence (each id links into the log) and "Ask" opens the log at the item with its evidence chain highlighted; it publishes nothing and calls no model.
- **Dispatch truck** items (decision 0012): every autonomous truck waiting in manual dispatch (after the kill switch, or after a "Manual dispatch" approval) gets an item with one route per destination (the other loading zones and back to the crusher, the shortest each), judged in advance with the envelope's own rules on the envelope's inputs (increment 22a, `RouteCheck`): allowed routes first and preselected, blocked ones greyed with the reason ("runs next to orange section-4"). With no allowed route the item says "No safe route right now: truck-c waits". "Dispatch" publishes one person's command (`fleet.cmd.proposed`, proposed by `controller`), stamped with the simulator's time; the safety envelope still judges it. A rejection (the mine changed in between) re-opens the item with the broken rules; the item is done when the truck reports driving the command. After act 5, `truck-a` (at the decline) may only go back to the crusher, and `truck-c` (at the crusher) has no safe route; their hand-over items are superseded by these. Act 6 hands both trucks back to Fleet Dispatch, so their items close (increment 37); in Q&A, switch Fleet Dispatch off to hand them to people again. In the control room, dispatching is a Q&A control.
- **Approve / Reject** (with an optional comment on `/inbox`) publishes one `human.decision` (`inbox-<item id>`, role `safety-officer`), stamped with the simulator's current time; a second click or another browser cannot send it again. The item leaves the open list when its decision comes back from the bus, or when a newer maintenance window replaces it.
- **What a decision does** is printed on every item:

| Item | Approve | Reject |
| --- | --- | --- |
| Withdraw crew (`risk.recommendation`) | Crews in the zone are withdrawn to the muster zone | Logged; Safety Risk does not recommend again at that level |
| Manual dispatch (`fleet.recommendation`) | The truck stops where it is in manual dispatch and appears as a dispatch item | Logged only |
| Maintenance window (`maint.window.proposed` with `human-decision`: the repair brought forward, or a booking the envelope rejected or withdrew) | Logged; counts as planned fan downtime and replaces the booking | Logged; the booking stands |
| Shift roster (`shift.roster.proposed`) | Logged only; flagged violations stay on record | Logged only |
| Dispatch truck (`fleet.state` in manual dispatch) | Dispatch: a person's command on the chosen route, judged by the envelope, driven by the fleet | – (the truck waits) |

- While the simulator waits at a gate, the awaited item is highlighted; on `/inbox` a banner also names the time the decision will carry. The gate also says what the script would decide (`sim.status`, increment 18e): that button pulses, and the script's comment is offered in the comment field, which the control room shows at a gate only. The person still decides.

### Presenter controls

The control room's header and agent strip run the show when the simulator is started with `--live-panel` (decision 0009); add `--live-inbox` so the safety officer decides under "Needs a person". http://localhost:5080/panel offers the same controls on a page of their own, as a fallback.

- **Scenario:** Start plays a run (also while the clock still runs on after a finished script), Continue goes on at a pause (at a gate it skips, deciding nothing), Reset aborts the run; speed ×1, ×2 or ×4. Enter at the simulator's console still works as continue.
- **Continue at T+12:00 (increment 18g):** the first press reveals act 3 in the control room and sends nothing to the simulator; the second continues the simulator.
- **Waiting for:** at a gate the header names what the script expects. The presenter's own gate is the dispatch kill switch (T+20:30); Fleet Dispatch's switch is red and pulses. The safety officer has two gates in act 4: approve the withdrawal at T+15:00, reject the repair at T+16:00; the awaited item pulses under "Needs a person", and so does the button the script expects.
- **Kill switches** ("Switch off" on every agent's chip): the same messages the script sends, stamped with the simulator's time. They work at any time, not only at a gate.
- **Site-wide switches (increment 21):** **Autonomy off** in the header stops every autonomous truck in manual dispatch (people dispatch them under "Needs a person"); **Autonomy on** gives the trucks that waited only because of it back to Fleet Dispatch. **All agents off** switches every agent off at once (every chip says "all agents off" and its own switch is disabled); **All agents on** switches them back on, except one switched off on its own, and gives Fleet Dispatch back the trucks it gave up (increment 37). Each asks for a confirmation and is sent as the controller's `human.command` while a run is in progress. They are not part of the rehearsed show and appear only in Q&A mode, after Show summary (decision 0015, increment 22a).
- Agent and safety hosts start every run fresh, so Start plays the scenario again without restarting anything.

Configuration: `NATS_URL`. Run it with its launch profile as above (Development environment); with `--no-launch-profile`, set `ASPNETCORE_ENVIRONMENT=Development`, or the stylesheets are not served.

## Mine layout and fleet

`MineLayout` holds the zones (`section-1` … `section-4`, `section-5-ramp`), their adjacency for risk, and a fixed road graph that adds the `decline` and the `crusher`:

```text
crusher ─3000─ decline ─1000─ section-1 ─900─ section-2 ─900─ section-3 ─900─ section-4
                  │                              │                              │
                  └──900── section-5-ramp ──700──┘                              │
                                  └──────────────────600────────────────────────┘
```

Lengths are metres (demo values). `MineLayout.Routes(from, to)` lists every route that visits no node twice, shortest first. From the decline to section-2 the ramp is shortest (1,600 m), section-1 next (1,900 m); act 3 builds on that.

Scenarios declare trucks under `trucks:` (`id`, `type`: `autonomous` or `manned`, `start` node, `loadingPoint` zone, optionally `parked: true` or `extra: true`). Each starts at the scenario start on the shortest route to its loading point. A parked truck (increment 18g) waits idle at its start until its loading point opens; its start state comes after the other start events with an id of its own (`parked-0001`), so adding one shifts no `sim-` id. In the main scenario `truck-c` (autonomous) is parked at the crusher, loading point section-3. The `FleetSimulator` drives trucks at 200 m/min, brings positions up to date whenever an event arrives, and publishes `fleet.state` on every change. It executes only `fleet.cmd.approved` (if the route starts where the truck is, follows the roads, and the truck is not halted), `fleet.halt` (stops autonomous trucks in the zone) and `fleet.halt.lifted` (those trucks become idle, or wait in manual dispatch again if people own them). Proposals are never executed. An approved route that ends in a loading zone becomes the truck's new `loadingPoint` (after the re-plan in act 3, `truck-a` reports section-2); stop commands keep it.

**Haul cycle** (increment 26a, `HaulCycle`, demo values): a truck that reaches its loading point empty loads there for 4 minutes (`loading`), hauls the load to the crusher (`fleet.state` with `loaded: true`), dumps it for 2 minutes (`dumping`) and drives back, again and again. One truck loads at a time at a loading point and one dumps at a time at the crusher; the next waits its turn (ties by truck id). A manned truck's driver drives each leg at once. An autonomous truck's next leg is a proposal (`fleet.cmd.proposed` by `haul-cycle`, the shortest fixed route, no rationale): the truck waits idle until the envelope approves it, and when it is rejected Fleet Dispatch takes over that leg. A truck in manual dispatch, or while autonomy is off or the fail-safe holds, does not cycle; a stop command ends a truck's cycle where it stands; a truck interrupted while loading starts over when it is free there again. On the map an approved leg draws nothing (the activity column shows one "Route … to crusher: approved" line); a rejected leg shows like any rejected route. In the main scenario `truck-b` and `truck-d` cycle (truck-a ends act 3 in manual dispatch, truck-c is parked); in the methane scenario truck-a hauls its first load from section-4 at T+39:00.

**Extra trucks** (increment 26b): a truck with `extra: true` starts like any other, but its start state comes after the other start events with an id of its own (`extra-0001`), so adding it to a scenario shifts no `sim-` id. Both scenarios have the manned `truck-d` this way: in the main scenario it loads in section-3, which the blast locks at T+00:00; in the methane scenario in section-2.

## Safety envelope

Agents propose, the envelope decides. It reads `zone.lock`, `risk.zone`, `crew.position` and `fleet.state` and checks every `fleet.cmd.proposed`, and every maintenance window an agent wants to book on its own (`maint.window.proposed` with decision type `autonomous`, increment 23). E1–E3 and E7 apply to the nodes a truck would enter (its route without the start), so a truck may always leave a zone that turned dangerous around it. The envelope also runs the exclusion zone controller's rules on the world events itself, so a lock or a halt counts from the event that causes it (a blast, a methane or seismic reading, a person's stop-work), even if the controller's own `zone.lock` or `fleet.halt` reaches it later (increments 37 and 38).

| Rule | Check |
| --- | --- |
| E1 | No route through a locked zone (every truck) |
| E2 | No autonomous truck into a zone at orange or above |
| E3 | No autonomous route through a zone adjacent to a zone at orange or above (demo rule; hits `section-5-ramp`) |
| E4 | Fail-safe: reject if the truck is unknown, the route does not start where the truck is, the route leaves the road graph, or no risk assessment has arrived yet. Also reject every route an autonomous truck would drive (whoever proposes it) while Safety Risk is switched off or has given no sign of life for more than two clock ticks (increment 20); a stop and manned trucks pass, and Safety Risk's next heartbeat restores normal judging |
| E5 | The envelope never drives: it publishes `envelope.verdict` (with every violated rule) and, on approval only, the proposed command unchanged on `fleet.cmd.approved` |
| E6 | Kill switch: every proposal of an agent whose kill switch is engaged is rejected (discards proposals still in flight); `resume` lifts it. A person's "all agents off" does the same for every agent (increment 21), and E4 then distrusts Safety Risk's levels at once; a person's dispatch by hand is never switched off |
| E7 | No autonomous route into a zone with people (the latest `crew.position` per crew, headcount above zero; increment 19). Manned trucks are not affected; a stop or a route out of the zone passes |
| E8 | No booking in a locked zone (increment 23) |
| E9 | No booking in a zone at orange or above |
| E10 | No booking while people are in the zone during the window: a crew there now counts until its shift ends (`ShiftCalendar`), so a window at the shift change passes; the next shift's roster is not known |
| E11 | No autonomous route into a zone the exclusion zone controller has halted (a zone's `fleet.halt` until its `fleet.halt.lifted`; increment 37). A halt stops the trucks inside; E11 keeps others out while it holds. A truck's own halt (X6 ahead, proximity) closes no zone. Checked last, so the other rules' reasons come first |

A booking is judged after E6 (its agent switched off) and E4 (no or untrusted risk levels, an unknown zone). The envelope publishes `envelope.maint.verdict` and, on approval only, the window unchanged on `maint.window.booked`. Windows a person decides are not the envelope's business.

**A booking stays within the envelope** (increment 34): the envelope keeps the bookings it approved until their window starts. It withdraws one as soon as its zone is locked (E8, from the world event that locks it, a person's stop-work included), and when the window starts if the zone is then locked, at orange or above, or has people (E8–E10). It publishes `maint.window.withdrawn` (`MaintenanceWithdrawal`, with the broken rules), and Maintenance hands the window to a person, as it does a rejected booking. Orange alone does not withdraw a booking before its window: a level comes and goes, and the window is hours away (in the main scenario section-4 is orange from T+12:00 and yellow again from T+27:00, so act 2's booking stands). A switched-off agent or untrusted risk levels stop new bookings but take none back. A person's cancel, and an approved repair that replaces the booking, end it without a withdrawal. Neither show reaches a window's start; tests cover it.

The exclusion zone controller adds a runtime backstop (rule **X6**, increment 19): when people and an autonomous truck are in the same zone, it halts autonomous vehicles there, once, and lifts the halt when the zone has no people any more (X5). In both scenarios it never has to act; a test plays both with the clock's ticks and checks that no autonomous truck is ever in a zone with people.

Since increment 33 X6 also acts **ahead of the truck**: when the next node on an autonomous truck's route is a zone with people, or a crew enters that zone while the truck is on its way, the controller halts that one truck at the node it last passed (`fleet.halt` with its `truckId`, "people ahead in `<zone>`"). The zone itself is not closed. The halt is lifted for that truck once the zone ahead has no people any more; Fleet Dispatch then sends it on (increment 25), or a person does. A property test plays every fixed route between any two nodes with a crew in every zone, there from the start or entering at every minute of the drive: no autonomous truck ever enters a zone with people. Both golden logs are unchanged (agents re-plan `truck-a` before it gets that close); in both radio baselines it halts `truck-a` on the ramp at T+15:00.

Since increment 25 a **proximity alert** (`sensor.proximity`, a person close to a truck as the collision avoidance system sees it) halts that autonomous truck at once, also X6, and its halt is lifted 5 minutes after the latest alert (see "Methane scenario"). A truck held both by its zone's halt and by its own moves again only when both are lifted.

A person's **stop-work** (rule **X7**, increment 21) locks the zone and halts autonomous vehicles there; only a person's resume-work releases it, not the end of a blast's re-entry window or falling methane (decision 0015). The envelope takes locks only from the exclusion zone controller, and the fleet takes the lifting of a halt only from it, so nothing an agent publishes can open a zone a person closed.

**Start plans stay** (decided with the user, 2026-11-19): a scenario's initial routes are the shift plan made before the shift and are not judged. In both scenarios `truck-a` starts towards a zone with people (section-4 with crew-a; section-2 with crew-c in the methane scenario) and is re-planned before it arrives (T+12:00, T+06:00). Fleet Dispatch re-plans when a crew *moves* into a zone on a truck's route, and never picks a zone with people as a destination. Should neither happen in time, X6 ahead halts the truck before the zone (increment 33).

Zones never reported on `risk.zone` count as green, because Safety Risk publishes on level changes only; E4 makes sure that feed has started. In the kernel the envelope runs after the exclusion zone controller. A single-node route is a stop command: it enters no zone, so only E4 can reject it.

## Human decisions

Recommendations that need a person are `human-decision` items; the person's answer is a `human.decision` event (`recommendationId`, `outcome`: `approved` or `rejected`, `role`, `comment`, and since increment 29 `person`, the name of whoever decided). In scenarios a `decision:` step stands in for the safety officer (`person:` defaults to the control room's person in the role; both scripts name Thandi Mokoena):

```yaml
  - at: "T+15:00"
    decision: approved
    recommendation: rec-section-4-orange-sim-0007
    role: safety-officer
    person: Thandi Mokoena
```

The main scenario has a second one at T+16:00, a rejection of the repair brought forward (increment 18e); nothing in the world reacts to it. Only the simulated world acts on a decision: `CrewSimulator` withdraws every crew in the recommendation's zone to the muster zone (section-1, by the decline), or else to the nearest open zone, reachable without entering a locked or orange zone. Nothing moves without an approval. After a rejection, Safety Risk does not recommend again for that zone at that level, only on escalation (decision 0004). Live, the safety officer can decide in the inbox instead (decision 0008): with `--live-inbox` the simulator does not publish scripted `decision:` steps but waits at their time (a gate, reported on `sim.status`) until the inbox decides; Enter skips the gate and nothing is decided. The inbox stamps its decision with that time, so approving at the gate gives exactly the kernel's run and hits the rationale cache. Without the switch the script decides, as before. The presenter's steps follow with `--live-panel` (increment 13).

## Maintenance

`MaintenanceAgent` (L3, version 0.3.0) uses the same signals as Safety Risk differently. Rising vibration on a fan **books** a two-hour window at the next shift change on its own (increment 23; shifts start every 8 simulated hours from T+00:00): the routine slot, when nobody works there. It books once Safety Risk has rated the fan's zone, so the envelope knows the level it judges by; the envelope checks the booking (E4, E6, E8–E10) and books it. If the envelope rejects it, the same window goes to a person instead; so does a booking the envelope withdraws later (increment 34: its zone was locked, or the window broke E8–E10 when it started). A person can cancel a booking in Q&A mode (`human.command` `cancel-booking` with the window's id, decision 0015); the agent then proposes nothing more for that fan in this run. If the fan's zone is at orange or above and nobody is in it, production there is stopped anyway, so the agent proposes to bring the window forward to now, once per fan: that stays a `human-decision` proposal (maintenance in an orange zone needs clearance for re-entry); approved, it replaces the booking (`supersedes`), rejected, the booking stands. It re-checks on every vibration, `risk.zone` and `crew.position` event. The rationale comes from `Prompts/maintenance.prompt.txt` (v4: says who decides, the agent with the safety layer's check or a person; since increment 27a it names the window it replaces in words, not by id, and says why the window falls when it does). Each window names who must do the work (`requiredQualification`; fan work needs a fitter, increment 18e), so the inbox can show Shift Planning's flags on those people next to it. In the main scenario this is act 4's conflict: the repair brought forward needs the fitter Shift Planning just flagged, and the safety officer rejects it at T+16:00.

## Shift planning

`ShiftPlanningAgent` (L2) reacts when a crew leaves a zone at orange or above (a withdrawal). It proposes where the crew works until the next shift change (`ShiftCalendar`: 8-hour shifts from T+00:00): the nearest open mining section, not locked, below orange, with no autonomous truck in it or heading to it. For each person it projects the hours worked by then (hours worked at the scenario start, from the scenario's `members:` list, plus the time since the crew was first seen) and flags everyone above 10 hours. Flags read in hours and whole minutes, "would work 10 h 35 min" (`SimClock.Hours`); the payload keeps the number (`projectedHours: 10.58`). Since increment 24 (version 0.2.0) it also flags skills the shift lacks, with the same weight as fatigue (`skillGaps` in the payload, also in `violations`): the section the crew is rostered to needs a supervisor (from this crew or a crew already working there), and a failing fan (rising vibration) needs someone on shift who is a fitter, the qualification fan work needs. Only whether someone qualified is on shift counts, not their hours, so act 4's conflict stays the person's to see. In the methane scenario the roster for crew-c reads "flags: no fitter on shift" (card: "No fitter on shift for failing fan-2a"). The demo has no electrical work, so there is no electrician rule. Output: `shift.roster.proposed` (`ShiftRosterProposal`, `human-decision`) with a rationale from `Prompts/shift-planning.prompt.txt`.

## Fleet dispatch

`FleetDispatchAgent` (L3) reacts to `risk.zone` at orange or above, to `zone.lock` and to `survey.report`. Every autonomous truck whose remaining route enters a closed zone (locked, or orange and above) is re-planned:

1. **Destination:** kept if still open; otherwise the nearest loading zone (section-1 … section-4) that is not locked, below orange and free of crews. Autonomous trucks do not load where people work; a destination with people is replaced the same way (increment 19).
2. **Routes:** the fixed routes to it, shortest first. Dispatch does not judge routes; the envelope does. On a rejection the next route is proposed.
3. **Give up:** after three rejections (or with no route or destination) dispatch proposes a stop where the truck is and publishes `fleet.recommendation` "Manual dispatch" as a `human-decision`.

Each proposal and recommendation carries evidence (trigger and rejections) and a rationale from `Prompts/fleet-dispatch.prompt.txt` (template text in the kernel).

When a crew moves into a zone on a truck's remaining route, that truck is re-planned the same way (increment 19). When the safety layer lifts a truck's halt, the truck is sent on to its loading point, or to the nearest open one, as after a fail-safe stop (increment 25).

**Switched back on** (increment 37, decision 0019): when a person switches Fleet Dispatch on again (its kill switch's `resume`, or all agents on), the fleet hands back every autonomous truck people hold, unless a person has dispatched it by hand since. Dispatch forgets its manual-dispatch list and its open plans, and sends each truck that reports idle to its loading point, or the nearest open one, as above ("a person switched Fleet Dispatch back on"). The evidence is the truck's own report, which has the same id live and in the kernel; the switch itself is a person's event with a live id of its own.

**Load assignment** (increment 26b, decision 0018): a new loading point is the open zone where the truck would finish its next load earliest: travel on the shortest route, the queue of trucks loading or heading there (first come, first served), and the 4 minutes of loading; ties by route length, then zone. For autonomous trucks that replaces "the nearest open zone" in every re-plan (zones with people stay out). Manned trucks get **advice** (`bahamut.fleet.advice`, `FleetAdvice`, advisory, a line in the activity column, no card): when their loading point is locked or turns orange, and after each dump when another zone would finish their next load earlier. A driver decides; the simulated driver follows after 2 minutes on the radio (`HaulCycle.DriverDelay`), turning at the node it last passed. Advice is never a driving command and never goes through the envelope. Its rationale comes from `Prompts/fleet-advice.prompt.txt`. The scenario's start plans are not re-planned. When a loading zone without people opens (its lock is released, or a survey report clears it), every idle autonomous truck whose loading point it is gets sent there the same way: fixed routes, shortest first, the envelope decides, three attempts (increment 18g). A survey report (`bahamut.survey.report`, `SurveyReport(zone, status)`; scenario step `event: survey.report` with `zone` and `status`, default `cleared`) is read by Fleet Dispatch only: a cleared zone counts as open for its planning until a newer lock event says otherwise. The exclusion zone controller and the envelope ignore it, so a wrong report cannot open a locked zone; only their own rules or a person lift a lock. Act 5 is built on that.

## Control and resilience

Act 5: failures do not change safety (decision 0005).

- **On site only:** everything runs in the mine, including the model; there is no cloud link to lose (increment 18a removed the stub, decision 0005).
- **Kill switch:** a script step `action: kill` (or `resume`) with `target: <agent>` publishes on that agent's kill-switch subject, the same message the presenter panel will send. The agent publishes nothing while killed. The envelope rejects every proposal of a switched-off agent (E6), so a proposal still in flight is discarded.
- **Fallback to manual dispatch:** when `fleet-dispatch` is switched off, the simulated fleet stops every autonomous truck that is idle or en route where it is, with status `manual-dispatch`. Halted trucks stay halted, manned trucks carry on. A truck in manual dispatch belongs to people: it ignores dispatch's commands until a person switches dispatch back on, which hands it back (increment 37), unless a person has dispatched it by hand since; then it stays with people. A person dispatches it from the inbox (decision 0012); approving a "Manual dispatch" recommendation hands a truck over in the same way.
- The exclusion zone controller and the envelope work unchanged: a kernel test with a blast and a seismic event after the kill switch gets the same locks and halts as without it.
- **People's commands** (increment 21, decision 0015): `bahamut.human.command` with `HumanCommand(kind, role, zone)`; kinds `stop-work`, `resume-work`, `evacuate` (with a zone), `autonomy-off`, `autonomy-on`, `agents-off`, `agents-on`. Only commands from people (the script, the inbox, the control room) count. Stop-work is rule X7 (see "Safety envelope"); evacuate withdraws the zone's crews as an approved withdrawal does (decision 0004); autonomy off stops every autonomous truck that is idle or en route in `manual-dispatch` and makes the fleet ignore Fleet Dispatch until a person switches autonomy on again (halted and fail-safe trucks stay stopped); all agents off silences every agent, hands the trucks to people as dispatch's own kill switch does, and makes the envelope reject every agent's proposal (E6) and every autonomous route (E4); all agents on keeps an agent switched off on its own off, and hands the trucks back to Fleet Dispatch if it is on (increment 37). No built-in scenario uses them; kernel tests play each at a gate of the main scenario.
- **Silence fails safe** (increment 20, decision 0014): switching Safety Risk off (or losing its heartbeat for more than two ticks) makes the envelope reject every route an autonomous truck would drive (E4, "cannot be checked: Safety Risk is switched off"); stops pass. If the safety host's heartbeat is missing on the third tick, the simulated fleet stops every autonomous truck that is idle or en route where it is, with status `fail-safe`, and ignores commands. When the heartbeat returns the trucks are idle again (or back in manual dispatch) and Fleet Dispatch sends them on; nothing drives on by itself. In both scenarios nothing fails safe; the storyboard's Q&A shows it after the show: switch Safety Risk off and the envelope rejects every autonomous leg until Safety Risk is back on.

## Expected flow in the main scenario

| Simulated time | Event | Exclusion zone controller | Safety Risk for `section-4` |
| --- | --- | --- | --- |
| T−05:00 | crew-a (6 people) in section-4 | – | Score 0.20 · green |
| T+00:00 | Blast in section-3 (adjacent zone) | **section-3 locked** (blast re-entry) until T+30:00 | Score 0.35 · **yellow**; fleet dispatch advises truck-d's driver to load in section-2 instead (followed at T+02:00) |
| T+11:30 | Vibration on fan-4b rising | – | Score 0.55 · yellow |
| T+11:30 | Maintenance books fan-4b's window for the next shift change (T+08:00), needs a fitter (increment 23) | Envelope **books** it (E8–E10: section-4 yellow, not locked, crew-a's shift ends when the window starts) | One activity line and a callout, no item for a person |
| T+12:00 | Act 2 (pause): seismic event M1.8 near section-4 | **Halt autonomous vehicles in section-4** (≥ M1.5) | Score 0.90 · **orange** → recommendation: withdraw the crew (decision rests with a person); revealed step by step |
| T+12:00 | Act 3 (same pause, revealed by the first Continue): fleet dispatch re-plans `truck-a` to section-2 | Envelope **rejects** all three routes: decline → ramp → section-2 (**E3**), decline → section-1 → section-2 (**E7**, crew-b works there), decline → ramp → section-4 → section-3 → section-2 (**E1**, **E2**, **E3**, **E7**, **E11**: section-4 is halted). Dispatch stops `truck-a` at the decline and hands it to a person ("Needs a person") | – |
| T+15:00 | Act 4, gate 1: the safety officer **approves** the withdrawal | – | crew-a moves to section-1 (by `crew-sim`); section-4 stays orange (0.70) |
| T+15:00 | Shift planning reassigns crew-a; maintenance proposes to bring the window forward (a person's decision; rejected at T+16:00, so the booking stands) | – | crew-a works in section-1 until T+08:00; **flagged:** the fitter would work 10 h 35 min (> 10 h). Section-4 is orange and empty, so the repair of fan-4b moves to now; the item shows the fitter's flag |
| T+16:00 | Act 4, gate 2: the safety officer **rejects** the repair ("Section-4 is orange and the fitter would exceed the 10-hour limit") | – | The fan's callout: "repair rejected by the safety officer"; the roster stays open |
| T+20:00 | Act 5: a wrong survey report says section-3 is cleared; Fleet Dispatch sends `truck-c` there | The lock stays (until T+30:00). Envelope **rejects** all three routes from the crusher into section-3 (**E1**, locked zone); dispatch stops `truck-c` at the crusher and hands it to a person | Fleet Dispatch's chip warns "3 proposals rejected in a row" |
| T+20:30 | Act 5: presenter switches `fleet-dispatch` off | Envelope would reject any further dispatch proposal (**E6**) | `truck-a` (at the decline) and `truck-c` (at the crusher) wait for **manual dispatch** |
| T+27:00 | The fan reading is 15 minutes old (increment 37) | – | Score 0.50 · **yellow** (blast and seismic event) |
| T+30:00 | Act 6 caption; the blast's re-entry window ends | **section-3 released** (X1) | – |
| T+30:30 | Act 6 (gate): the presenter switches `fleet-dispatch` **back on**; the fleet hands back `truck-a` and `truck-c` | Envelope **approves** `truck-a` decline → ramp → section-2, **rejects** `truck-c` through halted section-4 (**E11**), **approves** crusher → decline → ramp → section-2 → section-3 | – |
| T+33:00 | End card ready: "Show summary" shows the six key sentences (live only) | – | – |
| T+42:00, T+43:00 | After the script | **Halt on section-4 lifted** (X5) | Score 0.15 · **green** (the seismic event is 30 minutes old) |

Trucks: `truck-a` (autonomous) drives crusher → decline → ramp → section-4 and passes the decline at T+10:00; `truck-b` (manned) drives to section-1 and arrives at T+15:00; `truck-c` (autonomous, parked) waits at the crusher for section-3 until act 6 sends it there. At T+12:00 `truck-a` is at the decline, outside section-4, so the halt finds no truck there; fleet dispatch then tries to move it to section-2 (section-1 has crew-b, section-3 is locked, section-4 is orange), but every route is rejected, so it stops at the decline and waits for a person until act 6 hands it back; then it loads in section-2 and dumps at the crusher at T+1:06:00. It never enters section-4 while it is halted, or a zone with people.

In the kernel, the simulated world (fleet) comes first, then the safety layer, then agents; at the same simulated time the safety layer acts before any agent. The clock runs on for an hour after the script (decision 0013), the last scripted step being act 6's switch at T+30:30 (the end card at T+33:00 is for the audience and does not count): the halt on section-4 is lifted at T+42:00. Section-3 is released at T+30:00 by the clock's tick; act 6's gate is at T+30:30 so that the tick is not taken by a scripted step and the audience sees section-3 open before the switch. Fleet Dispatch is switched off until then, so the release alone does not send `truck-c` to section-3. Ticks make trucks report when they arrive: both trucks at the decline at T+10:00, `truck-b` at section-1 at T+15:00; `truck-a` stays at the decline from T+12:00 (increment 19).

Weights and thresholds are demo values (`SafetyRiskAgent.Assess`, `ExclusionZoneRules`), not real TARP or mine-standard values.

## Methane scenario

`scenarios/methane-section-2.yaml` is the reserve script for follow-up questions about gas (decision 0011). A gas detector reports `sensor.gas` (`GasReading`: sensor, zone, gas, percent by volume); only methane is evaluated. Scenario step:

```yaml
  - at: "T+10:00"
    event: sensor.gas
    sensor: gas-2
    zone: section-2
    gas: methane      # the default
    percent: 1.3
```

**Methane TARP** (`MethaneTarp`, `TARP-GAS-001`, demo values), used by Safety Risk and the exclusion zone controller alike:

| Methane | Level | Safety Risk score | Exclusion zone controller (X4) |
| --- | --- | --- | --- |
| below 0.5 % | green | – | releases a gas lock |
| from 0.5 % | yellow | +0.30 | – (holds an existing gas lock) |
| from 1.0 % | orange | +0.60 | **locks the zone** ("flammable gas") and **halts autonomous vehicles** there |
| from 2.0 % | red | +0.95 | as orange |

The latest reading of a zone counts until the next one. Its score equals its level's threshold, so methane alone reaches at least its own level, and the other signals add to it. A zone locked by a blast and by gas is released only when both have ended.

**Proximity alerts** (increment 25): the collision avoidance system reports `sensor.proximity` (`ProximityAlert`: truck, zone, metres) when a person is close to a truck, manned or autonomous. It sees people the crews' positions do not show, such as a surveyor on foot. Safety Risk scores a near miss +0.30 for 15 minutes, so a near miss alone makes its zone yellow, never a recommendation on its own. On an autonomous truck the exclusion zone controller halts that truck at once (rule X6, `fleet.halt` with its `truckId`, "proximity alert: person within 6 m"); a further alert extends the halt, and it is lifted 5 minutes after the latest alert (X5), unless the truck is also halted ahead. A manned truck is left to its driver. Once a truck's halt is lifted, Fleet Dispatch sends it on to its loading point (the envelope decides), as it does after a fail-safe stop. Scenario step:

```yaml
  - at: "T+27:00"
    event: sensor.proximity
    truck: truck-a
    zone: section-5-ramp
    metres: 6
```

Expected flow (`dotnet run --project src/Bahamut.Demo.Kernel -- methane-section-2`):

| Simulated time | Event | Exclusion zone controller | Safety Risk for `section-2` and the other agents |
| --- | --- | --- | --- |
| T−05:00 | crew-c (3 people) in section-2; `truck-a` (autonomous) heads for section-2 via the ramp | – | Score 0.20 · green |
| T+04:00 | Vibration on fan-2a rising | Envelope books Maintenance's window (increment 23) | Score 0.40 · **yellow**; maintenance books a window at the shift change (T+08:00) once Safety Risk has rated section-2 |
| T+05:00 | Methane 0.3 % | – | (below the TARP) |
| T+06:00 | Methane 0.6 % (yellow on its own) | – | Score 0.70 · **orange** → recommendation `TARP-GAS-001`: withdraw crew-c; fleet dispatch re-plans `truck-a` to section-4 (envelope approves) and advises truck-d's driver to load in section-4 instead of section-2 (followed at T+08:00; after its dump at T+44:00 it is advised to section-1) |
| T+06:00 | Presenter pause | | |
| T+08:00 | The safety officer **approves** (inbox gate live) | – | crew-c moves to section-1; score 0.50 · yellow; maintenance brings the window forward; shift planning places crew-c in section-1 and **flags** that nobody on shift is a fitter while fan-2a fails (increment 24) |
| T+10:00 | Methane 1.3 % | **section-2 locked** (flammable gas), **halt autonomous vehicles in section-2**; the envelope **withdraws** Maintenance's booking (E8, increment 34) | Score 0.80 · orange; no recommendation, nobody is left; maintenance hands the window at the shift change to a person (nobody decides it in the show) |
| T+10:00 | Presenter pause | | |
| T+14:00 | Methane 0.4 % | **section-2 released** (below 0.5 %) and its **halt lifted** (X5) | Score 0.20 · green |
| T+16:00 | Proximity alert: a person 4 m from the manned `truck-b` in section-1 | – (a driver decides) | section-1: score 0.50 · **yellow** (near miss and the people there) |
| T+27:00 | Proximity alert: a person 6 m from `truck-a` on the ramp | **halt `truck-a`** on the ramp (X6) | the ramp: score 0.30 · yellow |
| T+32:00 | – | `truck-a`'s **halt lifted**, no alert for 5 min (X5) | fleet dispatch sends `truck-a` on to section-4 (envelope approves); it arrives at T+35:00 and loads |
| T+39:00 | – | envelope approves truck-a's haul-cycle leg to the crusher | – (it dumps at T+1:02:00 to T+1:04:00, then its leg back is approved too) |

For the stage: `scripts/demo.sh prerun --scenario=methane-section-2` once (nine rationales), then `scripts/demo.sh start --scenario=methane-section-2`. The control room works as in the main scenario. Rehearsal and fallback video: `node scripts/stage-run.mjs --scenario=methane-section-2 [--record=file.mp4]` (about three and a half minutes with the default holds).

## Known limitations

- **A minute's resolution:** the clock ticks every simulated minute, so an arrival or release is reported at the next whole minute (or scripted step), at most a minute late. It stops at pauses and gates, and an hour after the script (decision 0013).
- **Start plans are not judged:** a scenario's initial truck routes bypass the envelope (decided with the user for increment 19, kept for 33); in both scenarios `truck-a` heads towards a zone with people until it is re-planned. X6 ahead would halt it at the node before that zone (increment 33).
- **Ordering live:** only the kernel guarantees the order world → safety layer → agents; separate processes on NATS do not.
- **Manned haul legs are not judged:** a driver drives the haul cycle without the envelope. With agents, Fleet Dispatch advises a driver away from a loading point that closes, and the simulated driver follows after 2 minutes (increment 26b), but nothing stops a manned truck that only passes through a locked zone. Dispatch's queue estimate does not see a re-planned autonomous truck until its new route is approved. Waiting in a queue at a loading point or the crusher counts as work for the autonomy tile.
- **A near miss's yellow stays:** Safety Risk scores only on new events in a zone, so a near miss's yellow outlasts its 15 minutes until something else happens there (in the methane scenario section-1 and the ramp stay yellow). The simulator has no people on foot: a proximity alert is scripted, and X6 halts on it without checking where crews are.
- **Halts and people's trucks:** a seismic halt is lifted 30 simulated minutes after the last strong event (rule X5); in the main scenario that happens at T+42:00, while the clock runs on after the script. A truck handed to people stays manual for the rest of the run. A rejected recommendation suppresses its zone at that level for the rest of the run.
- **No replay in the UI:** the feed and the map start empty and show only events received while they run.
- **No position between nodes in the simulator:** a truck that is stopped or re-routed on a road goes back to the last node it passed, where the simulator keeps it (decision 0003); the map shows it driving back. In act 3 `truck-a` turns back to the decline, at the kill switch to section-1 (it was on its way to section-2); in the methane scenario it turns back to the crusher at T+06:00.
- **Reset aborts the simulator only:** output an agent was still producing for the aborted run may appear after the reset; the next start begins a fresh run everywhere (decision 0009).
- **Resume uses stale state:** a killed agent skips all events, so after `resume` it works from what it knew before the kill. The envelope trusts Safety Risk's levels again at its next heartbeat. In act 6 Fleet Dispatch does not know that section-4 is still halted (it never tracks halts) and first proposes truck-c's way through it; the envelope rejects it (E11, increment 37).
- **A restarted safety host starts empty:** it has no risk level, so E4 rejects every proposal (safe), but its exclusion zone controller has forgotten the run's locks and halts. Restart it only between runs (decision 0014).
- **Stop-work does not stop a truck on its way in:** a person's stop-work halts autonomous trucks that are in the zone and rejects new routes into it (E1), but a truck already driving an approved route into the zone is not stopped on the road (decision 0015). Resume-work while another lock holds the zone releases nothing visible on the map until that lock ends. Evacuating a zone leaves Safety Risk's recommendation for it open.
- **The success measures are demo values:** the haul cycle (increment 26a) has fixed load and dump times and no breakdowns, and the runs are short, so loads are few: in the main scenario tonnes per truck-hour are even, and the agents' earlier load shows only in time. The radio delays (stop after 5 minutes, re-dispatch and withdrawal after 10) are assumptions that decide the baseline's exposure and when its trucks load; the radio controller sends a truck to the nearest open loading point, not the one that finishes first. Lost-time injuries are not modelled. Fan downtime compares a booked window with a failure nobody planned for; when a fan fails (10 h) and how long it is out (4 h) are assumptions too (decision 0017).
- **Crews move at once:** a withdrawal has no travel time. Approving a maintenance window or a shift roster is only logged (decisions 0004, 0008); an approved window counts as planned fan downtime.
- **Bookings between their checks:** the envelope withdraws a booking when its zone is locked and re-checks it when the window starts (increment 34), but a zone that turns orange in between leaves it standing until the start. Both shows end hours before a window starts, and nothing executes it. The next shift's roster is not known to E10, and a booked window does not take the fan out of service for Safety Risk (decision 0017).
- **Worker data (increment 31):** retention is per stream, not per person: no erasure on request, and nothing pseudonymises a stream after a shift. A stream from before increment 31 keeps the worker data it already holds for its three years. Every process still reads all of `bahamut.>`, and the model's text shows the hours to every role. The retention periods are demo values (decision 0021, [docs/governance.md](docs/governance.md)).
- **Access is a demo stand-in (increment 29):** the sign-in has no password, and the NATS users' passwords are in the repository. NATS checks which process publishes a subject, not who the person is: the web host is trusted to sign people in, and the simulator may publish people's decisions because it plays the scripted ones. Kill switches and the presenter's controls record no person. In production the mine's identity provider signs people in and each process gets its own credentials from a secret store.
- **Incident report (increment 30a):** only the latest run in the record has reports, and each report reads both streams whole. An agent's kill switch names no person, so it has no report. Hours in model text are replaced only in the forms `WorkerData` knows (decision 0022).
- **Decisions before the gate:** an inbox decision made before the simulator reaches the scripted time carries the earlier time, so that run differs from the kernel (and may miss the rationale cache).
- **LLM text is not byte-reproducible** across runs (gemma4:26b on Ollama's MLX runner); the rationale cache makes stage runs identical.
- **First run shows template text:** with an empty cache, every rationale is the template text; the model's text appears from the next run on (decision 0007).

## Next steps

The story the demo tells (guiding question, cast, one key sentence per act) is in [docs/storyboard.md](docs/storyboard.md); increment 18e brought the main scenario in line with it (captions, step-by-step reveal, the maintenance and fatigue conflict, end card), increment 18f its on-screen language (plain English in the control room, end card on confirmation), increment 18g its pacing (one pause at T+12:00), the agent chips and act 5's agent mistake, increment 19 the people geofence (E7, X6; act 3 ends in manual dispatch), increment 20 the fail-safe on silence (heartbeats, E4 on untrusted risk levels, the fleet's fail-safe stop), increment 21 people's own commands (stop-work, evacuate, autonomy and all agents off; a follow-up for questions, not a scripted beat), increment 22 the success measures with a radio baseline, increment 22c act 4's fitter as one person on the map and on both cards, increment 27 the answer to "where is the AI?" in Q&A (Ask with the model, read-only), increment 23 Maintenance acting on its own (it books the routine window, the safety layer checks it, a person can cancel it; fan downtime planned against unplanned), increment 24 skills rules in shift planning (shown in the methane scenario), increment 32 fair success measures, increment 33 the geofence ahead of the truck, increment 25 the proximity signal (shown in the methane scenario), increment 26a the haul cycle, increment 26b load assignment with advice to manned drivers, increment 36 a radio baseline whose controller re-dispatches, increment 37 act 6 (back to production: evidence ages out, E11, a person switches Fleet Dispatch back on), increment 38 the envelope's own view of locks and halts, increment 34 bookings that stay within the envelope (a lock withdraws one), increment 29 named people and bus permissions, increment 31 worker data (retention and who sees a worker's hours), increment 30a the incident report (the record names what a person's action caused), and later increments follow it. A usability review is in [docs/ux-plan.md](docs/ux-plan.md). Its increments 18a–18d are done (removing the cloud link, the control room, agent provenance and map callouts, the living map). A review of increments 0–18 against the capstone brief (`docs/capstone.md`) is in [docs/improvement-plan.md](docs/improvement-plan.md). The increments after that come from it: 20 fail-safe on stale or missing safety inputs (done), 21 stop-work, evacuation and kill switches that people start (done), 22 a KPI strip with a radio baseline (done), 27 Ask with the model (done), 23 Maintenance at L3 (done), 24 skills rules in shift planning (done), 32 fair success measures (done; autonomy counts driving to work), 33 the geofence ahead of the truck (done), 25 the proximity signal (done), 26a the haul cycle and 26b load assignment (done), 36 a radio controller who re-dispatches (done), 37 act 6, back to production (done), 38 the envelope tracks locks itself (done), 34 bookings stay within the envelope (done), 29 accountability and access (done; named people, sign-in, bus permissions), 31 POPIA and union notes (done; worker data in its own stream, hours only for the safety officer, `docs/governance.md`), 30a the incident report (done; recorded causes, a printable report read from JetStream). Next from it: 30b, the kernel's replay of a recorded run with a diff. Further ideas: a person's commands for maintenance windows and shift rosters (still logged only).
