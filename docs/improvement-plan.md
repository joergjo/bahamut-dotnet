# Bahamut improvement plan

As of: 2026-11-21 · Basis: increments 0–27a, 32, 33, 25, 26a and 26b (main at `a8e7078`) compared with `docs/capstone.md` (Case Study 23). The P3 items (29–31) are not implemented yet; this review judges the demo without them.

Earlier reviews: 2026-11-18 (increments 0–18; gaps closed by 19–22) and 2026-11-20 (increments 0–27a; items 32–35, all done except 34). How finished items work is in the decision records, not here.

## Verdict

The demo now covers the capstone almost completely. Safety and governance were already strong: deterministic rules on simulated time, the LLM only writes text, a safety layer that can only restrict and fails safe on silence, people deciding and starting every evacuation and stop-work, kill switches at every level. Since the last review the people geofence acts ahead of the truck, proximity is a signal, and Fleet Dispatch runs a haul cycle, assigns loads and advises manned drivers, which is the capstone's "coordination with manned equipment". The success measures are fair: autonomy and stopped minutes are even in the main scenario instead of red.

The weak spot is now the **credibility of the productivity gain**, not how it is shown:

1. **The radio baseline never re-dispatches a manned truck** (observation 1). The main scenario's 21.2 / 10.6 t per truck-hour (+100 %) is one load, truck-d's, which by radio nobody sends on. Next to the capstone's +12 %, that reads as implausible rather than impressive.
2. **The autonomous trucks deliver nothing in the main scenario** (observation 2). The whole gain comes from a manned truck; autonomous fleet ROI shows only in the methane scenario (autonomy 95 % / 17 %).
3. **On stage the tonnes tile is empty at the end card** (observation 3), and the rehearsal checklist still speaks of "no loss in productivity".

## Capstone coverage

| Capstone element | Status | Where |
| --- | --- | --- |
| Safety Risk Agent, L2: fuses gas, seismic, ventilation, proximity; alarms human-triggered | Yes. Seismic, blast, fan vibration, methane, crew presence and near misses (proximity alerts, reserve scenario) feed a TARP score; withdrawal is a person's decision. Methane is the only gas. | `SafetyRiskAgent`, `MethaneTarp`, 0004, 0011, 0003 |
| Fleet Dispatch Agent, L3: assigns autonomous and manned trucks to loads, sequences routes | Yes. Haul cycle with queues at loading points and the crusher; load assignment by earliest finish; autonomous re-plans through the envelope (every autonomous leg is judged); advice to manned drivers, who decide. | `FleetDispatchAgent`, `HaulCycle`, 0003, 0018 |
| Exclusion Zone Agent, L4: geofences autonomous equipment around people and blasting | Yes. Blast, seismic, gas, people in the same zone and ahead of the truck (X6), proximity alerts (X6) and a person's stop-work (X7), with lifting (X5). Start plans stay unjudged (user, 2026-11-20). | `ExclusionZoneRules`, `EnvelopeRules`, 0003, 0015 |
| Maintenance Trigger Agent, L3: predicts failures, books windows | Yes. Books the routine window itself, checked by the envelope (E8–E10), cancellable by a person. A lock withdraws a booking, and it is checked again when its window starts (item 34). | `MaintenanceAgent`, 0017 |
| Shift Planning Agent, L2: rosters within fatigue and skills rules | Yes. 10-hour fatigue rule, supervisor per working section, fitter on shift for a failing fan. | `ShiftPlanningAgent`, 0004 |
| Edge orchestrator, intermittent connectivity; cloud for training and cross-site | Edge: yes, everything runs offline. Cloud training and cross-site optimisation stay in the talk track (item 28 dropped). | 0005, 0010 |
| Safety-critical logic outside the LLM | **Yes, and strongly.** Rationales, advice texts and Ask answers are text only: stateless, no tools, cached, template fallback, no effect on any decision. | 0001, 0007 |
| Humans control evacuation and stop-work | Yes, as `HumanDecision` and as a person's own command. | 0004, 0008, 0015 |
| Kill switches at every level | Yes: per agent, autonomy off, all agents off, stop-work per zone, fail-safe on missing heartbeats. | 0005, 0014, 0015 |
| MHSA accountability | Yes, as a demo: named people and bus permissions (item 29), and the record names what a person's action caused, printed as an incident report from JetStream (item 30a). The kernel replays a recorded run and compares it (item 30b). | `BusPermissions`, `Causes`, `IncidentReport`, 0020, 0022 |
| POPIA for worker data, union consultation | Yes, as a demo (item 31, 2026-11-25): worker data in its own stream with a short retention, hours only for the safety officer, `docs/governance.md` for purpose, retention and what goes to the unions. | `AuditStreams`, `WorkerData`, 0021 |
| Outcomes: LTIFR, haulage productivity +12 %, unplanned downtime −25 %, autonomous utilization | Mostly. Main scenario, with agents / radio: exposure 18 / 60 person-min, fan downtime 120 / 240 min, 21.2 / 10.6 t per truck-hour, autonomy 10 % / 10 %. Methane: 52.2 / 39.1 t per truck-hour, autonomy 95 % / 17 %. The productivity comparison rests on a baseline that never re-dispatches (observation 1). | `KpiMeter`, 0016, 0018 |

**Engineering achievements worth keeping:** one decision path for kernel and live; golden logs for two scenarios; 456 tests, including a full live run on the in-memory bus against the golden log and a property test for the geofence over every route; heartbeats and fail-safe; a one-command stage and a browser-driven stage run; 18 decision records; every design fork decided with the user and recorded; every PR merged with CI green.

## Critical observations

1. **The radio baseline is a straw man for productivity.**
    - The main scenario's difference is one load: truck-d, whose loading point section-3 is locked by the blast. With agents Fleet Dispatch advises its driver to load in section-2 at T+00:00; by radio the controller stops it at the crusher at T+05:00 and nobody sends it on (decision 0018). In the methane scenario, by radio truck-d waits out the lock.
    - A real controller would send the driver to another loading point over the radio, only later. A mining audience will say "our people do that today", and +100 % next to the capstone's +12 % invites that question.
    - The agents' honest advantage is time (minutes earlier, without anyone watching the board), not a load nobody would ever fetch. Item 36.
2. **The autonomous trucks deliver nothing in the main scenario.**
    - Autonomy is fair now (10 % / 10 %), but no load comes from an autonomous truck: truck-a ends act 3 in manual dispatch, truck-c stays parked. The capstone's core claim, "safety orchestration is the precondition for autonomous fleet ROI", shows only in the methane scenario.
    - The deferred act 6 "back to production" (`docs/implementation-plan.md`) would close this in the main scenario. Item 37.
3. **The tonnes tile on stage.**
    - The first loads are dumped at T+41:00 (truck-b) and T+45:00–T+47:00 (truck-d); the end card comes at T+23:00. At the end card the tile reads 0.0 / 0.0 and turns green about 50 s later at ×1, while the presenter talks.
    - `docs/rehearsal-checklist.md` ("If asked for the business case") still says "safer, with no loss in productivity" and does not mention truck-d or the tile's timing; the README says "safer and more productive". Item 36.
4. **An agent acts in act 1.** Fleet Dispatch's advice to truck-d's driver shows at T+00:00, in the act whose key sentence is "Safety reflexes need no AI". It is about productivity, not safety, but the audience sees an agent's line in the act without AI. Check it in a stage run (item 36).
5. **Still open from the last review:** without P3, "who may approve?", "can a process forge an approval?" and "what about worker data?" have only talk-track answers (see below).

## Improvement plan

Each item is an increment in the usual workflow: branch, tests, golden log, decision record, README. Priorities: **P1** fixes something an expert audience would catch on stage. **P2** closes capstone coverage. **P3** is the production path, shown in a short demo or only described in the talk track.

### Done

From the first review: 19 people geofence · 20 fail-safe on stale or missing safety inputs · 21 people's stop-work, evacuation and kill switches · 22 KPI strip with radio baseline · 23 maintenance at L3 · 24 skills rules in shift planning · 27 Ask with the model. From the second review: 32 fair success measures (with 35, documentation drift) · 33 geofence ahead of the truck · 25 proximity signal · 26 haul cycle and load assignment (26a, 26b). From the third review: 36 a radio controller who re-dispatches (observations 1, 3 and 4; the agents' advantage on truck-d is time) · 37 act 6, back to production (observation 2; the main scenario now shows an autonomous load, autonomy 72 % / 9 %). Found on the way: 38 the envelope tracks locks itself. Backlog: 34 bookings stay within the envelope. How they work: decision records 0001, 0003, 0004, 0014–0019.

### P1: a productivity gain that holds up

**36 · A radio controller who re-dispatches, and the talk track to match.** Done (2026-11-21, decision 0016, implementation notes for increment 36).

- In the radio baseline the controller sends a manned truck whose loading point has closed to the nearest open loading point after a fixed radio delay (demo value, for example 10 minutes), the way `RadioPeople` already stops trucks after 5 minutes. Open questions for the user: the delay; whether the controller also re-dispatches after a dump (as Fleet Dispatch's earliest finish does) or only on a closure; whether autonomous trucks stay stopped by radio (today's standing orders) or are re-dispatched too.
- The agents' advantage then comes from time; the README's table and `KpiTests` show how much. If the main scenario then shows no difference in loads over its horizon, say so honestly rather than tuning the scenario: exposure and fan downtime still carry the case, and act 6 (item 37) can carry productivity.
- `docs/rehearsal-checklist.md`, "If asked for the business case": the current values, which truck makes the difference, and when the tonnes tile fills (after T+41:00, about 50 s into the end card at ×1). Align the wording with the README.
- Check act 1 in a stage run: if Fleet Dispatch's advice at T+00:00 distracts from "Safety reflexes need no AI", hold it with the next act's reveal or move it to a quiet line (decision 0006).
- Acceptance: `KpiTests` pins the new baseline values against both scenarios; a `LoadAssignmentTests` case for the radio controller's re-dispatch; README table and talk track agree.

**38 · The envelope tracks locks itself (E1, E8).** Done (2026-11-22, decision 0003, implementation notes for increment 38; both inputs kept). Found while fixing a CI failure in increment 37 (decision 0019, "E11 without a race").

- The problem: the envelope learns locks only from the exclusion zone controller's `zone.lock`, and the controller runs in its own subscription. Live, a proposal or a booking that the same world event causes can reach the envelope before the lock does: for example, a methane reading locks a zone and also makes Safety Risk report orange, which makes Fleet Dispatch or Maintenance act; or a blast; or a person's stop-work. The verdict then lacks its E1 or E8 line, so the live run differs from the kernel. If no other rule rejects it, the envelope approves a route or a booking in a zone that has just been locked. E11 had the same race at T+12:00 and is fixed (increment 37).
- Latent today: no verdict in either golden log falls in the same minute as a lock, so no test fails and no show moment hits it. It can happen in Q&A, or as soon as a scenario changes.
- The fix: take the locked zones, and their release, from the copy of the controller's state that the envelope already keeps for E11 (`EnvelopeState.Zones`, `ExclusionZoneState.IsLocked`). Increment 21's rule that only the controller locks a zone still holds, because the copy runs the controller's rules. Open for the user: keep the controller's `zone.lock` as a second input, as E11 does (unit tests that feed locks keep working), or read locks only from the copy.
- Also check: the inbox's route pre-check (`RouteCheck`) and `Inbox` use the envelope's state, so the dispatch cards follow it (`ShowModeTests`). Fleet Dispatch plans from the `zone.lock` it receives and may still propose a route through a zone that was just locked; the envelope rejects it, so that is not a safety issue.
- Acceptance: tests like `E11_holds_from_the_world_event_that_halts_the_zone_before_the_controllers_halt_arrives` for a gas lock and a stop-work lock, judged before the controller's `zone.lock` arrives, for a route (E1) and a booking (E8); both golden logs unchanged; a mutation check.

### P2: capstone coverage

**37 · Act 6: back to production (main scenario).** Done (2026-11-21, decision 0019).

**34 · Bookings stay within the envelope.** Done (2026-11-22, decision 0017, implementation notes for increment 34). Decided with the user: a lock withdraws a booking at once, the window's start re-checks E8–E10, orange alone withdraws nothing (it would take back the main show's act 2 booking at T+12:00); the optional part (the fan out of service during a window) stays out.

- The envelope re-checks an agent's booking when its zone is locked or turns orange or above, and at the window's start; a booking that no longer passes is withdrawn and goes to a person, as a rejected booking does today.
- Optional: a booked window takes the fan out of service for Safety Risk (the remaining part of the original item 23).
- Acceptance: a kernel test for the methane scenario (section-2 locked from T+10:00) shows the booking withdrawn; fan downtime changes accordingly.

### P3: production path and governance (not implemented)

**28 · Store-and-forward to the cloud.** *Dropped (user, 2026-11-19): the system works only on site. Cloud training and cross-site optimisation stay in the talk track.*

**29 · Accountability and access.** Done (2026-11-25, decision 0020). Decided with the user: pick a person to sign in (one role each, controls outside the role disabled), the scripted decisions name the safety officer, one permission table for NATS and the kernel, the forged approval tested against NATS in a container (Testcontainers).

- Named demo sign-in for the control room, with roles: safety officer, controller, presenter. `human.decision` and `human.command` record the person as well as the role.
- NATS accounts or permissions so that only the envelope publishes `fleet.cmd.approved` and only the exclusion zone controller publishes `fleet.halt` (in `compose.yaml`).
- A test shows that a forged approval is refused by the bus.

**30 · Incident report and replay.** Split with the user (2026-12-04): 30a, the incident report, is done (decision 0022: the record names what a person's action caused, a printable report in Q&A mode read from JetStream, worker hours as on screen). 30b, the replay, is done (2026-12-04, decision 0022, implementation notes).

- Export one incident's chain from JetStream (evidence → score → recommendation → decision → effect, with rationale and prompt version) as a printable page, for MHSA accountability. Ask's evidence chain is a good starting point.
- `Bahamut.Demo.Kernel --replay <stream>` re-runs a recorded live run and diffs it against the kernel.

**31 · POPIA and union notes.** Done (2026-11-25, decision 0021). Decided with the user: the number by role (only the safety officer sees the hours; the show is unchanged), two streams (worker data 30 days, the audit trail three years), and the model's text keeps the hours.

- Retention (`MaxAge`) on the stream; fatigue hours shown only to the safety officer role (needs 29), or as a flag without the number on the projector.
- A short `docs/governance.md`: purpose limitation for worker data, what is monitored and why, how union consultation shapes it. Mostly talk track; the code changes are small.

### Talk track until P3 exists

- "Who may approve?": since item 29 every decision and command names the person signed in, and only the safety officer decides; in production the mine's identity provider signs people in.
- "Can a process forge an approval?": since item 29 NATS lets only the safety host publish approvals and halts, and a test shows the bus refusing an agent's forged approval; in production with per-process credentials from a secret store.
- "What about worker data?": since item 31 only the safety officer sees a worker's hours (Switch to the controller to show it), crew positions and rosters have their own stream with a 30-day retention, and `docs/governance.md` says what is monitored, why, and what goes to the unions.

### Suggested order

36, 37, 38, 34, 29, 31, 30a and 30b are done. No item is open.

### Explicitly not planned

- Real TARP values, real mine standards or real sensor integrations. Demo values stay labelled as such.
- An LLM in any decision path, including dispatch optimisation (item 26 stays deterministic).
- Multi-site deployment. Three countries stay in the talk track; cross-site work is out of scope (item 28 is dropped).

### Decisions

- 2026-11-18: item 19 option A (all three routes in act 3 rejected, truck-a to manual dispatch at T+12:00); items 19–22 moved to `docs/implementation-plan.md`.
- 2026-11-19: a usability review added increments 18a–18d before 19 (`docs/ux-plan.md`); UI for 19–22 goes into the control room. Item 28 dropped.
- 2026-11-20: this review. Items 32–35 added; open: the design fork in item 32 and the order of 26 against 32/33. Ask the user about both before starting any of these items.
- 2026-11-20: item 32 picked by the user. The fork was first decided as "the baseline replays the kill switch"; once the new autonomy rule showed the kill hits only idle trucks, the user chose "no credit near danger" (driving towards a closed zone does not count) and no replay. Item 35 went with it.
- 2026-11-20: item 25 picked by the user before 26. Decided with the user: both alerts in the reserve scenario, X6 halts the autonomous truck by its id and lifts it after 5 quiet minutes, a near miss alone is yellow, and Fleet Dispatch sends a truck on after a lifted halt.
- 2026-11-20: item 26 split into 26a (haul cycle) and 26b (load assignment, manned advice). Decided with the user: the simulator loops the cycle, the envelope judges every autonomous leg, manned drivers follow advice after a radio delay, no new beat on stage.
- 2026-11-20: item 26b. A check before coding showed truck-d on section-1 changes no load; the user chose a loading point the scenario closes (section-3 main, section-2 methane).
- 2026-11-21: third review (after 26b). Items 36 and 37 added; open: the fork in item 36 (delay and scope of the radio controller's re-dispatch) and act 6's design in item 37. Ask the user about both before starting either item.
- 2026-11-21: item 36 picked by the user. Decided with the user: the radio controller re-dispatches 10 minutes after a closure, only on a closure (not after a dump), and autonomous trucks stay stopped. Result: the main scenario's tonnes are even (2 / 2 loads); not tuned, as the item asked. Act 1's advice line checked in a stage run and left as it is.
- 2026-11-21: item 37 picked by the user. Decided with the user: switching Fleet Dispatch back on hands back its trucks (one gate), the gate follows section-3 opening (T+30:30), key sentence "Once the danger has passed, the agents bring production back, within the same guard rails.", the end card after act 6 with six lines, and a new envelope rule E11 (no autonomous route into a halted zone), found while building the act.
- 2026-11-21: item 38 added by the user, after CI caught E11's race on the increment 37 pull request. Open: whether the controller's `zone.lock` stays a second input. Ask the user before starting it.
- 2026-11-22: item 38 picked by the user. Decided with the user: the controller's `zone.lock` stays a second input, as for E11.
- 2026-11-25: item 31 picked by the user. Decided with the user: the number by role, two streams, the model's text keeps the hours.
- 2026-12-04: item 30 picked by the user and split: 30a the incident report (a control room page, anchored on a person's action, built from JetStream, worker hours as on screen), 30b the replay. The record had no link from a person's action to its effect; the user chose to record the cause on the bus event.
- 2026-12-04: item 30b. Decided with the user: the kernel is fed people's steps as recorded (not the script), reads the latest run from JetStream as its own read-only bus user or from a file, ignores the rationales' text and model, and stays on the command line.
