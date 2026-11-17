# 0007 · Rationale timing: template now, model in the background

Status: accepted · Date: 2026-11-17 (increment 10b) · Supersedes the working note "Rationale latency live" in the plan

## Context

`AgentComponent` published all outputs of an event only after every rationale for it was written. Live with a model and a cold cache, a model call takes seconds, while the simulator plays the next scripted event 6 s of real time after T+12:00 (time scale 30). In increment 7 fleet dispatch heard of orange only after `truck-a` had passed the ramp, so its proposals (and input hashes) differed from the kernel; the scripted approval at T+15:00 could also arrive before the recommendation. Presenters had to wait at T+12:00 until the model was done.

The plan suggested two narrow fixes: publish rationale-free outputs (such as `risk.zone`) first, and let `CrewSimulator` hold an approval until its recommendation arrives. They do not cover fleet dispatch, whose own proposals each carry a rationale (two model calls in a row in act 3).

## Decision

- **The model is never on the decision path.** `BackgroundRationaleProvider` (`Bahamut.Agents.Core`) sits in front of `CachedRationaleProvider` in every agent host. A cache hit is returned at once. On a miss it returns the template text at once, so the agent publishes immediately, and starts one background model call per cache key that writes only into the cache, for the next run.
- **Nothing else changes.** Payloads, the feed and the kernel's golden log stay as they were; `AgentComponent` and the agents are untouched. A failed, empty or truncated answer is still never cached (decision 0001).
- **The plan's two narrow fixes are not implemented.** With decisions independent of model latency, `risk.zone` and the recommendation leave together without delay, and the recommendation is out before the approval arrives, so neither is needed.
- **Clean shutdown.** On Ctrl+C an agent host stops starting model calls and waits up to `Llm:ShutdownTimeoutSeconds` (default 120) for pending ones; then it cancels the rest and logs every cache file that was not written. A second Ctrl+C ends the process at once.
- **Cache completeness check.** `RationaleCacheCheck` (`Bahamut.Demo.Kernel`, package-free) runs the kernel with a recording rationale provider and checks that the cache holds a readable, non-empty text for every key the scenario needs. The expected keys come from the run, not from a list, so scenario and prompt changes are covered. Command line: `dotnet run --project src/Bahamut.Demo.Kernel -- --check-cache` (exit code 0 complete, 2 incomplete). Live runs need the same keys because they now match the kernel.

## Consequences

- A run with an empty cache shows template text for every rationale; the model's text appears from the next run on. Pre-generating is one normal run with the model, no waiting at T+12:00, followed by the cache check.
- The main scenario needs six cached texts (`safety-risk/v2` ×1, `fleet-dispatch/v1` ×2, `maintenance/v1` ×2, `shift-planning/v1` ×1); seven payloads carry them, because the envelope copies the approved proposal onto `fleet.cmd.approved`.
- The check uses `BAHAMUT_RATIONALE_CACHE` and `Llm__Model` (or `--cache=`, `--model=`), not the hosts' `appsettings.json`; pass `--model=` if the hosts use another model.
- Live, NATS still gives no cross-process ordering guarantee (decision 0002); this decision only removes the model as a source of delay.
