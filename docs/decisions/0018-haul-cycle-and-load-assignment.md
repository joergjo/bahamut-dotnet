# 0018 · Haul cycle and load assignment

Status: accepted · Date: 2026-11-20 (increment 26a; 26b to follow)

## Context

Improvement item 26: dispatch did not coordinate the manned fleet or assign loads. The simulator drove each truck once to its loading point and left it idle there, so "tonnes per truck-hour" counted arrivals, and autonomy had nothing to measure after the first trip. The capstone's business challenge is the radio-based coordination of autonomous and manned equipment, and the productivity tile cannot say anything without a haul cycle.

The item is large: a haul cycle in the simulator, load queues, crusher sequencing, load assignment, and advice for manned trucks.

## Decision

Decided with the user (2026-11-20):

- **Split:** 26a is the haul cycle in the simulator and success measures that count real loads; 26b is Fleet Dispatch assigning loads (earliest finish, fixed tie-breaks, no LLM) and advising manned trucks. Each has its own golden-log change and pull request.
- **The simulator loops the cycle:** a truck with a loading point cycles loading point → crusher → loading point by itself. Dispatch acts only when an assignment changes (26b). Few proposals, few rationales, a calm feed.
- **The envelope judges every autonomous leg:** when an autonomous truck has loaded or dumped, the fleet proposes its next leg itself (`fleet.cmd.proposed` by `haul-cycle`, no rationale, no LLM) and the truck waits until the envelope approves it. On a rejection Fleet Dispatch takes over that leg. Every autonomous move stays judged. Manned trucks' drivers drive their legs at once.
- **Manned trucks (26b):** dispatch advises them; a simulated driver follows the advice after a fixed radio delay, deterministically, like the radio people of the baseline. The advice is a line in the activity column, not a card.
- **No new beat on stage:** trucks visibly cycle on the map, and the KPI strip and end card count real loads. No new act, caption or pause; the storyboard only updates truck-b's role. The radio baseline cycles the same way with fixed loading points.

## Consequences

- `TruckStatus` has `loading` and `dumping`; `FleetState.Loaded` marks a truck carrying a load (left out of the JSON when false, so most golden-log lines did not change).
- A load counts when it is dumped at the crusher; loading, hauling and dumping count as work for autonomy.
- The radio baseline has no envelope, so its fleet drives autonomous legs without one (`FleetSimulator(judgedLegs: false)`): the mine as it runs today, with standing orders and radio stops.
- Each judged leg adds an envelope verdict, so Ask has more preset answers to cache (prerun).

## Implementation notes (increment 26a)

- **Times and queues** (`HaulCycle`, demo values): loading 4 min, dumping 2 min, one truck at a time at each loading point and at the crusher; a truck that arrives while another works waits in `loading` or `dumping` until its turn (ties within one event by truck id). The cycle runs on exact times: a manned truck departs when its load is done, whatever event brings the fleet up to date; an autonomous truck departs when its leg is approved (with the clock's ticks, the next whole minute).
- **The leg** is the shortest fixed route (`HaulCycle.Leg`), with command ids `haul-cycle-0001` on, from source `fleet-sim`. It shows in the log; in the control room only the envelope's verdict shows, as one "Route … to crusher: approved" line in the activity column. Its provenance is the world, not an agent. On the map an approved leg draws no route and no badge; a rejected leg draws like any rejected route.
- **Who cycles:** manned trucks always; autonomous trucks unless people own them (manual dispatch), autonomy is off or the fail-safe holds. A stop command (a single-node route) ends a truck's cycle where it stands until it gets a new route, so "stop here" means stop. Halts, the fail-safe, autonomy off and the hand-over to people now also stop a truck that is loading or dumping; when it is free again where it works, it starts that over.
- **Fleet Dispatch:** a rejected `haul-cycle-` leg starts a plan for that truck: the other fixed routes to the crusher with a load (the rejected one left out), or to its loading point without (the nearest open one if it is closed or has people), then manual dispatch after three rejections as usual. A loaded truck that is sent on (after a lifted halt, a fail-safe stop, autonomy back on) goes to the crusher; a loaded truck is never sent to a loading zone that opens.
- **Effects.** Main golden log: truck-b's cycle (loads T+15:00–T+19:00, dumps T+39:00–T+41:00, second load from T+1:01:00) and every later `fleet-sim-` id one or more higher (hence the inbox item ids `dispatch-truck-a-fleet-sim-0007` and `dispatch-truck-c-fleet-sim-0008`). Methane golden log: truck-b's cycle, and truck-a loads in section-4 from T+35:00, hauls on an approved leg at T+39:00, dumps T+1:02:00–T+1:04:00 and drives back on an approved leg. Success measures: main scenario unchanged (truck-b's one load is now dumped at T+41:00); methane with agents / radio 58.7 / 39.1 t per truck-hour, autonomy 95 % / 17 %, stopped 5 / 76 truck-min.
- **Tests** (`HaulCycleTests`): the cycle's timing, the queue, a judged leg and a rejected one, the baseline driving its own legs, manual dispatch and a stop ending the cycle, a halt while loading, the envelope on a leg, dispatch taking over a rejected leg and sending a loaded truck to the crusher, the map and the texts. Mutation checks: autonomous legs without the envelope, no queue, and dispatch retrying the rejected route each fail at least one test.
