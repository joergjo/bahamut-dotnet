# 0008 · Scripted vs. live decisions

Status: accepted · Date: 2026-11-18 (increment 10c; implemented in increments 12 and 13)

## Context

The main scenario scripts two kinds of steps that a person takes on stage: the safety officer's approval at T+15:00 (`decision:` step, decision 0004) and the presenter's actions in act 5 (`cloud.disconnect` at T+20:00, `kill` of `fleet-dispatch` at T+20:30, decision 0005). The inbox (increment 12) and the presenter panel (increment 13) will publish the same events live. If both the script and a person publish them, the run gets two approvals or two kill switches. If the script simply drops them, the person's event carries whatever simulated time is current, so input hashes change (for example the maintenance window brought forward "now"). The rationale cache then misses, and the live run no longer matches the kernel even when the person does exactly what the script does.

Guardrail: evacuation and stop-work stay `HumanDecision`; no code may approve a withdrawal on its own.

## Decision

- **Every scripted step has an actor.** `world` (sensor readings, blast, initial crews and trucks), `safety-officer` (`decision:` steps) or `presenter` (`action:` steps and `pause:` steps). The compiler records it on `ScheduledItem`; it does not change event ids or payloads.
- **The kernel always plays every step.** Tests, the golden log and `--check-cache` use the full script, so they stay deterministic and unchanged.
- **Live, people's steps can be handed over, one role at a time.** Two simulator switches, both off by default:
    - `--live-inbox` (increment 12): `safety-officer` steps are not published; the inbox decides.
    - `--live-panel` (increment 13): `presenter` steps are not published; the panel sends kill switch, resume and cloud actions (cloud removed in increment 18a, decision 0005), and continues at pauses instead of the Enter key.
  Without the switches the simulator plays the script as today, so terminal runs, the pre-run and CI stay reproducible. The show (increment 14) turns both on.
- **A handed-over step becomes a gate at its scripted time.** The simulator plays everything before it, publishes `bahamut.sim.status` with the gate's simulated time and what it waits for (e.g. "safety officer: rec-section-4-orange-sim-0007"), and waits. A gate opens when the matching event arrives on the bus: a `human.decision` for that recommendation (either outcome), or the kill switch or cloud action for that target. A pause directly followed by a gate at the same time is one gate. The presenter can skip a gate (Enter, or the panel's continue): the scenario goes on and nothing is decided for the person.
- **People's events carry the simulator's time.** The inbox and the panel stamp their events with the latest simulated time seen on the bus; while the simulator waits at a gate, that is the gate's `bahamut.sim.status`; they publish the same subjects and payloads as the script (`HumanDecision`, `ControlCommand` on the agent's kill-switch subject, cloud actions on `bahamut.control`) with their own source and ids (`inbox-NNNN`, `presenter-panel-NNNN`). World components and agents do not care who sent them. A person may act before the gate is reached, for example approving during the act 2 pause; then the event carries that earlier time, and the run legitimately differs from the kernel.
- **Scripted ids stay put.** Ids are assigned at compile time (`sim-NNNN`), so a step that is not published leaves a gap and shifts nothing. Recommendation ids such as `rec-section-4-orange-sim-0007` stay valid.
- **`bahamut.sim.status`** (payload `SimStatus`: state `running`, `paused`, `waiting` or `finished`, note, what a gate waits for) is introduced with increment 12, because the inbox needs the simulator's time. Increment 13 adds `bahamut.sim.control` (start, continue, speed, reset) on top. Both go into `Subjects.cs` and `Payloads.cs`; the feed treats `sim.status` as control noise.

## Consequences

- A live show where people make the scripted choices at the gates produces the kernel's decisions and input hashes, so the pre-generated rationale cache is hit. Different choices (a rejection, an approval during the act 2 pause) are allowed and fall back to template text where the cache has no entry.
- `sim.status` is published on the bus only; the live world does not process it. The world catches up when the person's event arrives with the gate's time, exactly as it would at the scripted step.
- Nothing ever approves on a person's behalf in live mode: an unanswered gate waits, and a skipped gate decides nothing.
- Approving in the inbox has an effect only where a world component acts on it: risk recommendations (crew withdrawal, decision 0004). Approvals of fleet recommendations, maintenance windows and shift rosters are logged only, until a later increment gives them an effect (increment 12 states this per item).
- The terminal remains a fallback: without the switches, or by skipping gates, the scenario can always be played to the end.

## Implementation notes (increment 12, inbox)

- **Actors and gates.** `ScheduledItem.Actor` (`StepActor`: `World`, `SafetyOfficer`, `Presenter`) is set by the compiler. `ScenarioHandover` (`Bahamut.Scenario`, package-free) decides which steps are handed over, matches a person's event to a step by a key (decision on the same recommendation, either outcome; same control action and target; same kill-switch target and direction), ignores events from the scenario itself, and remembers decisions made before a gate is reached. The simulator feeds it every bus event.
- **Runner.** `SimulationRunner` publishes `sim.status` (`sim-status-NNNN`, source `simulator`): `paused` and `running` around a pause it waits at, `waiting` and `running` around a gate, `finished` at the end. With `--no-pause` (or input redirected, e.g. started by a script) there is no presenter: pauses do not wait and gates wait for people only. Enter at a gate skips it; nothing is decided. One background thread reads the console into a channel (`PresenterConsole`), so a gate a person opened never swallows the next Enter.
- **Inbox.** `Inbox` (`Bahamut.Presentation`) is a third singleton fed by `FeedListener`. It offers every `HumanDecision` item, closes items on any `human.decision` (the script's too), supersedes maintenance windows, and builds a decision only for an open item, once: `inbox-<item id>`, role `safety-officer`, stamped with the latest simulated time seen. The item stays `Sent` until its decision comes back from the bus; `BusPublisher` (web) publishes it and the page re-opens the item if publishing fails. "Ask" links to `/?focus=<event id>`, which expands the item in the feed and highlights its evidence chain (`FeedFocus`).
- **Equivalence.** A kernel test replaces the scripted approval with the inbox's decision stamped at the gate: every other event of the golden log is byte-identical, so input hashes and the rationale cache match. Nothing in the main scenario names the decision's id as evidence.
- **Live check.** Hosts with `--no-llm`, the web UI and `--live-inbox` with input redirected: the simulator waited at T+15:00, an Approve click in headless Chrome published `inbox-rec-section-4-orange-sim-0007` at T+15:00, crew-a moved and the run finished like the kernel.
