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
- Approving a `fleet.recommendation` ("Manual dispatch") or a `maint.window.proposed` has no effect yet; the inbox (increment 12) has to decide what those approvals do.
- A rejected zone stays suppressed for the rest of the run at that level; a reset (e.g. after green for some time or a new shift) would be a later rule.
