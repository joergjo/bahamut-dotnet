# 0012 · Dispatch by hand and lifting halts

Status: accepted · Date: 2026-11-18 (increment 16)

## Context

Both retrospectives left the same debt open: approvals without an effect, no command for a person to dispatch a truck, halts that are never lifted, and no clock ticks (retrospective 10a–13, action 8). Increment 16 was to be cut down when picked up. The user chose a person's dispatch command and lifting halts; clock ticks stay open, because extra live `fleet.state` events would renumber `fleet-sim-` ids, change evidence lists and `inputHash`es, and miss the stage's rationale cache. The user chose the inbox as the place to dispatch. Neither scenario produces a "Manual dispatch" recommendation, though: the truck that waits for a person is `truck-a` after the act 5 kill switch. So the inbox also lists every truck waiting in manual dispatch (user's choice).

## Decision

- **A person's dispatch command** is a `FleetCommand` on `fleet.cmd.proposed` with `ProposedBy = FleetCommand.Controller` ("controller"). No new subject or payload: the envelope judges it with E1–E4 like any proposal (E6 never applies; a person has no kill switch), and only `fleet.cmd.approved` reaches the fleet. Agents never propose as "controller". The feed shows it as a decision.
- **Trucks belong to people once handed over.** The fleet simulator keeps a per-truck "manual" flag (internal, not in `FleetState`). It is set when the dispatcher's kill switch engages (also on a truck halted at that moment) and when a person approves a "Manual dispatch" recommendation (`fleet.recommendation` → `human.decision` approved: the truck stops where it is in `manual-dispatch`). A manual truck ignores the dispatcher's commands for the rest of the run, also after a resume and after a person dispatched it, and executes a person's commands. This keeps decision 0005's rule ("only someone else moves it again") and stops dispatch from taking back a truck a person sent off.
- **Inbox dispatch items** (`InboxItemKind.DispatchTruck`). Every `fleet.state` of an autonomous truck in `manual-dispatch` opens one item, with its fixed routes to every other loading zone (the two shortest per destination, shortest first). "Dispatch" builds one command (`controller-cmd-NNNN`, event `inbox-dispatch-NNNN`, stamped with the simulator's latest time, evidence: the `fleet.state` event); a second click or another browser sends nothing until the verdict is back. An envelope rejection re-opens the item with the broken rules. The item is done ("dispatched") when the truck reports driving that command, and superseded when the truck leaves manual dispatch another way (e.g. halted). There is no approve or reject.
- **Effect table** (decision 0008): approving a "Manual dispatch" recommendation now has an effect (the hand-over); a dispatch item's effect is the command. Maintenance windows and shift rosters stay logged only.
- **Rule X5: lifting halts** (exclusion zone controller). Each halt remembers its causes: a seismic halt (X2) holds for `SeismicQuietWindow` (30 min, demo value) after the last seismic event of M1.5 or more in its zone; a gas halt (X4) holds until the zone's gas lock is released. When no cause holds, the controller publishes `bahamut.fleet.halt.lifted` (`FleetHaltLifted(Zone, Reason)`), lazily with the first world event at or after the end (like X1). A strong event at the moment the window ends halts again without a lift in between. Lifting only removes a restriction: the fleet simulator sets the trucks that halt stopped to `idle` (or back to `manual-dispatch` if people own them); it moves nothing. A new subject instead of a flag on `FleetHalt`, so the existing `fleet.halt` payloads, and with them the main golden log, stay unchanged.

## Consequences

- The main scenario's golden log and rationale cache are unchanged: its seismic halt would lift at T+42:00, after the script ends. The methane golden log gained one line: the halt on section-2 is lifted at T+14:00 together with the gas lock.
- After act 5, `truck-a` waits in the inbox as "Dispatch truck-a by hand"; the open count in the navigation includes it. `stage-run.mjs` ignores it (it has no rationale).
- Without clock ticks, a dispatched truck's position changes only with the next event, and the live script has none after its end: the map shows the route being driven but the truck stays at its node.
- A killed and resumed dispatch agent may still propose for a manual truck from stale state; the envelope may approve, the fleet ignores it (decision 0005).
- Clock ticks remain open as their own reserve increment.
