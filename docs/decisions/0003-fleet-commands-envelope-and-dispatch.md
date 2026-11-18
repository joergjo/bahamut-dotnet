# 0003 · Fleet commands, safety envelope and dispatch semantics

Status: accepted · Date: 2026-11-17 (increments 3–5)

## Context

Act 3 shows agents proposing and the safety layer deciding. The plan fixes the rules (E1–E5, fixed routes, at most three attempts) but leaves open how trucks move, which data the envelope trusts, how a truck is stopped without an agent issuing a halt, and where dispatch sends a truck.

## Decision

- **Road graph.** `MineLayout.Roads` is a fixed, weighted graph (zones, `decline`, `crusher`); `Routes(from, to)` returns all simple paths, shortest first, ties by name. Zone adjacency for risk (`Neighbours`) is separate and unchanged. Lengths are chosen for act 3: from the decline to section-2 the ramp is shortest (1,600 m), section-1 next (1,900 m); a test pins this.
- **Fleet simulator** (`Bahamut.Scenario.FleetSimulator`): learns trucks only from the scenario's initial `fleet.state`; drives at 200 m/min; `FleetState.Node` is the last node passed. It executes only `fleet.cmd.approved` (route must start at the truck's node and follow roads; halted trucks ignore it) and `fleet.halt` (autonomous trucks whose node is the zone). A halt is a one-off order, not a standing zone ban; since increment 16 it is lifted when its causes have cleared (rule X5, decision 0012).
- **Stop command.** A `FleetCommand` whose route is a single node (the truck's node) means "stop here". It enters no zone, so only E4 can reject it. This lets an agent stop a truck through the envelope without the agent issuing `fleet.halt`, which stays reserved for the safety layer.
- **Envelope data.** E1–E3 judge only the nodes a truck would enter (route without its start), so a truck may always leave a zone that turned dangerous. Zones never reported on `risk.zone` count as green, because Safety Risk publishes on level change only; E4 requires that at least one risk assessment has arrived and that the route starts where the truck is. Crew positions are not used by any rule.
- **Approval is a copy.** On approval the envelope republishes the proposed `FleetCommand` unchanged (including evidence and rationale) on `fleet.cmd.approved`; it never creates commands.
- **Dispatch.** `FleetDispatchAgent` re-plans autonomous trucks whose remaining route enters a locked zone or one at orange+. New destination: the nearest loading zone (section-1 … section-4) that is open and **free of crews** (our rule: autonomous trucks do not load where people work; it is what makes act 3 pick section-2). Dispatch proposes routes shortest first and does not judge them; after three rejections, or with no route or destination, it proposes a stop and publishes `fleet.recommendation` "Manual dispatch" as a `HumanDecision`.

## Consequences

- Live, a proposal can arrive after the truck has moved on; E4 then rejects it as stale. Live act 3 needs the pause at T+12 or normal pacing, not `--fast`.
- A command carries only a route; the fleet simulator derives the loading point from it (increment 10a): an approved route that ends in a loading zone (section-1 … section-4) makes that zone the truck's `FleetState.LoadingPoint`. Stop commands and routes ending at the decline or the crusher keep the previous loading point. Nothing else reads `LoadingPoint` (dispatch uses `Route[^1]`), so the change touched only `fleet.state` payloads.
- Dispatch keeps a per-truck plan keyed by command id; verdicts for unknown or finished commands are ignored. A truck handed to manual dispatch is never re-planned again (no reset yet).
