# 0002 · Deterministic kernel, event components and event-driven time

Status: accepted · Date: 2026-11-17 (increments 1–3)

## Context

The demo needs one deterministic run of the whole scenario (golden log, tests, cloud verification without NuGet) and the same behaviour live on NATS. Components run in separate processes live, but in one process in the kernel. There is no clock source other than scenario events.

## Decision

- **One component contract.** Everything that reacts to events implements `IEventComponent` (Contracts): it sees every event and returns output events stamped with the triggering event's `SimTimeMs`. Agents are wrapped by `AgentComponent<T>` (state, subscriptions, kill switch, rationale, output ids `<agent>-NNNN`). Live hosts (`AgentHost`, `ComponentHost`) and the kernel use the same wrappers, so behaviour cannot drift.
- **Kernel processing.** `DemoKernel` feeds scenario events one at a time. Each event goes to every component in registration order; outputs join a FIFO queue that is drained before the next scenario event. Guards: outputs must keep the trigger's simulated time; at most 1,000 events per scenario event.
- **Registration order** (`DemoComponents`): simulated world (`FleetSimulator`) → safety layer (`ExclusionZoneController`, `SafetyEnvelope`) → agents (`SafetyRiskAgent`, `FleetDispatchAgent`). At one simulated time, world changes precede safety reactions, which precede agent output. Commands issued in a later wave (e.g. `fleet.halt`) are executed when they are dequeued, so their effect (a halted `fleet.state`) can appear after same-time agent output.
- **Event-driven time, no clock ticks** (superseded by decision 0013, increment 18: a compiled tick every simulated minute). Time advances only with events. Time-based effects are evaluated lazily at the next event: exclusion-zone lock release, truck movement along routes. The result is published with that event's time, never earlier than due.
- **Package-free kernel.** The kernel must build without NuGet (CLAUDE.md). Therefore agent logic lives in `Bahamut.Agents` (hosts only wire NATS and LLM), and the main scenario exists as code in `BuiltInScenarios`; a test keeps it identical to `scenarios/seismic-after-blast.yaml`, because YAML parsing needs a package.
- **Golden log.** `tests/golden/seismic-after-blast.jsonl` pins every event (ids, order, payloads). It is LF-only via `.gitattributes`.

## Consequences

- Live, separate processes give no ordering guarantee between components; only the kernel guarantees order. Live tests check outcomes, not interleaving.
- Without ticks, a lock is released and a truck's position is reported at the next event, not at the exact moment. A scenario that ends early never shows later effects (the main scenario ends at T+20:00, before the section-3 release at T+30:00). Real ticks would come with simulator control (increment 13).
- Scenario event ids are a sequence over the whole script (`sim-NNNN`). Inserting any scripted event renumbers all later ids; evidence lists and the `inputHash` of recommendations change with them, so cached LLM rationales must be regenerated. Review such golden diffs by remapping ids (as done in increment 3).
