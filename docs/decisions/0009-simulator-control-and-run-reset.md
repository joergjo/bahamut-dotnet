# 0009 · Simulator control and run reset

Status: accepted · Date: 2026-11-18 (increment 13)

## Context

Increment 13 lets the presenter run acts 2–5 from the browser: start the scenario, continue at pauses, act at the presenter's gates (decision 0008), change speed and reset. Until now the simulator played the script once and exited, Enter at its console was the only "continue", and agent and safety hosts kept their state across runs, so a second run without restarting them differed (no new recommendation). The plan left open whether a reset restarts the hosts or tells them to reset.

## Decision

- **Every run starts fresh in every host.** `ComponentHost` takes a factory and builds a new component when a new run starts, recognised by the run's first event (`sim-0001` from the simulator, `ScenarioRun.Starts`), the same rule the feed, map, inbox and panel models already use. Agent hosts and the safety host use it. No restart, no extra reset message, and a run stays identical to the kernel however many runs came before. A component's kill switch is released by the new run too.
- **Panel mode.** With `--live-panel` the simulator stays up as a `ScenarioDirector` and takes commands on `bahamut.sim.control` (`SimControl`):
    - `start` plays a run (ignored while one is in progress) with a fresh simulated world and fresh gates;
    - `continue` continues at a pause or skips a gate, exactly like Enter;
    - `speed` multiplies the scenario's time scale (×0.25 … ×16), taking effect within 100 ms;
    - `reset` aborts the run in progress and reports `ready`.
  It reports `ready` when it starts and after a reset (`SimState.Ready`). The world of the last run keeps reacting until the next start or reset, so a kill switch after the end still stops the trucks.
- **Presenter steps are gates.** `--live-panel` hands `StepActor.Presenter` steps to the panel (decision 0008): the cloud link at T+20:00 (removed in increment 18a, decision 0005) and the kill switch at T+20:30 (the act 5 pause before it is the same gate). `--live-inbox` still hands the safety officer's decision to the inbox; the show uses both.
- **One "continue".** `PresenterSignal` merges Enter at the console and the panel's continue. A press completes only what waits right now; a press while nothing waits is dropped, so a stray click never skips the next pause.
- **The panel's events** (`LiveControl`, source `presenter-panel`, ids `presenter-panel-NNNN`) are the script's own messages (`ControlCommand` on the agent's kill-switch subject or on `bahamut.control`), stamped with the latest simulated time seen on the bus, the gate's time while the simulator waits there.
- **No clock ticks yet.** Time still advances only with events (decision 0002); after the last scripted step the world reacts to events but nothing moves on its own. Ticks would change the golden log and are left out.

## Consequences

- Hosts can stay up for a whole rehearsal or show; only the simulator in panel mode and the web UI need to be running before the first start. Restarting a host mid-run still loses that run's state.
- The fully live run (inbox and panel acting at the gates, people making the scripted choices) produces the kernel's events unchanged, apart from the three scripted steps the people take; a test plays it on the in-memory bus with all components as separate hosts.
- A reset aborts the simulator only; agents may still finish an event they were handling, and that output belongs to the aborted run. The next start begins a new run everywhere.
- Speed is pacing only: decisions do not depend on it. At high speed, agents with a slow model still publish at once (decision 0007).
- `sim.status` ids carry the run number (`sim-status-r2-0001`), so they never repeat within the feed.
