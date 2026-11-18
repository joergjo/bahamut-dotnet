# 0013 · Simulated clock

Status: accepted · Date: 2026-11-18 (increment 18)

## Context

Until increment 18, simulated time advanced only with events (decision 0002). Trucks reported arriving, and locks and halts were released, at the next scripted event, not when it happened. After the script, nothing moved at all: a truck dispatched from the inbox (decision 0012) never arrived. The plan feared that ticks would renumber `fleet-sim-` ids, change evidence and `inputHash`es and so miss the stage's rationale cache. A check of both golden logs showed that no evidence list cites a `fleet-sim` event, and that no truck passes more than one node between two scripted events. Ticks would therefore publish the same `fleet.state` events with the same ids, only at the exact time. The user chose ticks throughout the run, and a clock that runs on for an hour after the script.

## Decision

- **A tick per simulated minute, compiled.** `ClockTicks.Insert` (Bahamut.Scenario) merges a `bahamut.sim.tick` event (`SimTick`, no payload beyond the event's time) into the compiled scenario at every whole minute after the start that has no scripted step of its own, up to `AfterEnd` (60 minutes) after the last step. `ScenarioCompiler.Schedule` is `Compile` plus ticks; the kernel's golden run, the cache check and the simulator use it. Ticks have their own ids (`tick-T+00:10:00`), so `sim-` ids do not shift.
- **Kernel and live play the same list.** Live, the simulator publishes ticks like scripted events and feeds them to its in-process world. At a pause or a gate the clock stops, because the ticks after it wait like every later step. The kernel processes ticks but does not log them: they carry nothing but the time, and what they cause (a truck at a node, a lock released) is logged.
- **Who reads ticks.** The fleet simulator already advances on every event it sees. The exclusion zone controller counts ticks as world events (X3), so X1 and X5 release on time. Agents do not subscribe. The UI models take the time from ticks (the clock in every page header moves) but the feed shows no row for them.
- **After the script.** The simulator reports `finished` at the last scripted step, with the note "script ended; the clock runs on until …", which the presenter panel shows. It then ticks on for an hour (two minutes real at ×1) and reports `finished` again with the note "clock stopped" (`SimulationRunner.ClockStopped`). Start is accepted as soon as the script has ended: it stops the running clock and plays a new run (`SimulationRunner.ScriptEnded`). A scripted run without the panel (also `demo.sh prerun`) ticks during the script but stops with it, so it still exits at the end.

## Consequences

- Golden logs changed on purpose, with the same ids. Main scenario: `fleet-sim-0001`/`0002` (both trucks at the decline) at T+10:00 instead of T+11:30, and `fleet-sim-0005` (`truck-a` at section-1) at T+17:00 instead of T+20:00. After the script, section-3 is released at T+30:00 and the halt on section-4 is lifted at T+42:00. Methane: after the script, `truck-b` arrives at T+15:00 and `truck-a` at section-4 at T+29:00. No agent output changed.
- The rationale cache stays valid: `--check-cache` reports 6 of 6 (main) and 5 of 5 (methane) against the cache filled before increment 18, and `stage-run.mjs` passes twice in a row with the model's texts.
- During Q&A after the show, the map changes on its own: section-3 unlocks about 20 s and the HALT on section-4 disappears about 45 s after the end (at ×1).
- Positions are still reported per node (the last node passed, decision 0003), at most a minute late; trucks are not animated along roads.
- Live, every page re-renders once per tick (every 2 s at ×1) in addition to every event; harmless at this scale (decision 0006).
