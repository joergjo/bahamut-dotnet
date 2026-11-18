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
    - `--live-panel` (increment 13): `presenter` steps are not published; the panel sends kill switch, resume and cloud actions, and continues at pauses instead of the Enter key.
  Without the switches the simulator plays the script as today, so terminal runs, the pre-run and CI stay reproducible. The show (increment 14) turns both on.
- **A handed-over step becomes a gate at its scripted time.** The simulator plays everything before it, publishes `bahamut.sim.status` with the gate's simulated time and what it waits for (e.g. "safety officer: rec-section-4-orange-sim-0007"), and waits. A gate opens when the matching event arrives on the bus: a `human.decision` for that recommendation (either outcome), or the kill switch or cloud action for that target. A pause directly followed by a gate at the same time is one gate. The presenter can skip a gate (Enter, or the panel's continue): the scenario goes on and nothing is decided for the person.
- **People's events carry the simulator's time.** The inbox and the panel stamp their events with the latest `SimTimeMs` from `bahamut.sim.status`; they publish the same subjects and payloads as the script (`HumanDecision`, `ControlCommand` on the agent's kill-switch subject, cloud actions on `bahamut.control`) with their own source and ids (`inbox-NNNN`, `presenter-panel-NNNN`). World components and agents do not care who sent them. A person may act before the gate is reached, for example approving during the act 2 pause; then the event carries that earlier time, and the run legitimately differs from the kernel.
- **Scripted ids stay put.** Ids are assigned at compile time (`sim-NNNN`), so a step that is not published leaves a gap and shifts nothing. Recommendation ids such as `rec-section-4-orange-sim-0007` stay valid.
- **`bahamut.sim.status`** (payload `SimStatus`: state `running`, `paused`, `waiting` or `finished`, note, what a gate waits for) is introduced with increment 12, because the inbox needs the simulator's time. Increment 13 adds `bahamut.sim.control` (start, continue, speed, reset) on top. Both go into `Subjects.cs` and `Payloads.cs`; the feed treats `sim.status` as control noise.

## Consequences

- A live show where people make the scripted choices at the gates produces the kernel's decisions and input hashes, so the pre-generated rationale cache is hit. Different choices (a rejection, an approval during the act 2 pause) are allowed and fall back to template text where the cache has no entry.
- Live world components see `sim.status` like any event, so the fleet's positions are brought up to date at the gate's time; they carry the same time and content they would get from the scripted step.
- Nothing ever approves on a person's behalf in live mode: an unanswered gate waits, and a skipped gate decides nothing.
- Approving in the inbox has an effect only where a world component acts on it: risk recommendations (crew withdrawal, decision 0004). Approvals of fleet recommendations, maintenance windows and shift rosters are logged only, until a later increment gives them an effect (increment 12 states this per item).
- The terminal remains a fallback: without the switches, or by skipping gates, the scenario can always be played to the end.
