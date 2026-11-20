# 0004 · Human decisions and crew withdrawal

Status: accepted · Date: 2026-11-17 (increment 7)

## Context

Act 4: the safety officer's approval, not the script, must move crew-a out of section-4. Kernel runs must stay deterministic, and live the decision will come from the inbox (increment 12). The plan leaves open how a scripted decision names its recommendation, where withdrawn crews go, and what "does not recommend again at the same level" means after a rejection.

## Decision

- **Payload and script.** `HumanDecision(RecommendationId, Outcome, Role, Comment)` on `bahamut.human.decision`; `Outcome` is `approved` or `rejected`. A scenario `decision:` step names the recommendation by its id (e.g. `rec-section-4-orange-sim-0007`); `role` defaults to `safety-officer`. A test checks that the scripted id is one the kernel actually produces, because ids shift when scripted events are added (decision 0002).
- **Only the world acts.** `CrewSimulator` (world component in `Bahamut.Scenario`, live via `LiveWorld`) remembers open `risk.recommendation`s and, on an approval, withdraws every crew in that zone at once (no travel time), once per recommendation. Rejections, unknown ids and other recommendation kinds move nobody.
- **Where crews go.** To the muster zone `MineLayout.MusterZone` (section-1, by the decline), or else the nearest open zone, in both cases only if a road leads there without entering a locked zone or one at orange or above. If none exists, nobody is moved.
- **Rejections.** Safety Risk (0.2.0) records which recommendation it issued for which zone and level. After a rejection it does not recommend again for that zone at that level or below, even if the level drops and rises again; only an escalation (e.g. orange → red) produces a new recommendation. The suppression is never reset within a run. Approvals change nothing in Safety Risk.

## Consequences

- The main scenario's T+15:00 step is now the safety officer's approval; crew-a's move is published by `crew-sim`, so later evidence ids (e.g. the maintenance window brought forward) refer to `crew-sim-0001`.
- Approving a `fleet.recommendation` ("Manual dispatch"), a `maint.window.proposed` or a `shift.roster.proposed` has no effect yet; decision 0008 and increment 12 state this per item.
- A rejected zone stays suppressed for the rest of the run at that level; a reset (e.g. after green for some time or a new shift) would be a later rule.
- Live, the scripted `decision:` step and the inbox are reconciled by decision 0008 (`--live-inbox`, gates at the scripted time).

## Implementation notes (increment 8, shift planning)

- The shift pattern lives in `ShiftCalendar` (Contracts): 8-hour shifts from T+00:00, used by maintenance and shift planning.
- `ShiftPlanningAgent` treats a withdrawal as a crew leaving a zone at orange or above. Target: the nearest open mining section with no autonomous truck in it or heading to it. Fatigue: hours worked at the scenario start (`members:` on the initial `crew.position`) plus the time since the crew was first seen, projected to the next shift change; above 10 hours is flagged.
- Main scenario: crew-a works in section-1 until T+08:00; exactly one violation (the fitter, 10 h 35 min). The roster is a `HumanDecision` proposal; approving it does nothing yet.

## Implementation notes (increment 18e, storyline)

- Maintenance windows name the qualification their work needs. In the main scenario the safety officer rejects the repair brought forward at T+16:00 (a second `decision:` step, a second inbox gate live), because the only fitter is the one Shift Planning flagged. The rejection changes nothing in the world or in any agent; the inbox and the map show it. Approving a maintenance window or a roster is still only logged.
