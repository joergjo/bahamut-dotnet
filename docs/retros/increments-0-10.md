# Retrospective · increments 0–10

Date: 2026-11-17 · Scope: increments 0, 0b, 1b and 1–10 · Next: increment 11 (mine map)

## Facts

- 13 increments in one day (first commit 11:00, last merge 17:11), 14 pull requests, every CI run green.
- 170 tests (`[Fact]`/`[Theory]`); about 4,300 lines of production code and 3,550 lines of test code.
- Six decision records (0001–0006), working notes and per-increment carry-over notes in the plan.

## What went well

- **Small, self-contained increments.** One branch and one pull request per increment, CI before merge, typically 5–15 minutes from feature commit to merge. Main never broke.
- **Determinism held.** The golden log (from increment 1) guards every change. Envelope rules E1–E6 and "evacuation and stop-work stay `HumanDecision`" were never weakened.
- **Sessions start cold.** Decision records, working notes and the "Notes from earlier increments" give each new session what it needs. The findings pass after increment 5 paid off; making "record findings" part of every increment (`CLAUDE.md`) was the right consequence.
- **Working without NuGet.** The offline runner with a minimal xUnit shim verifies the package-free logic in the cloud workspace; CI covers the rest.

## What did not go well

- **Process settled late.** Two "initial commit" commits and a solution-setup fix; the git workflow entered `CLAUDE.md` only after 1b, the findings rule only after increment 5. The order 0b → 1b → 1 was not planned that way.
- **Follow-up commits on open pull requests.** Increments 0, 9 and 10 got a second commit after the pull request was opened (plan tick, German README), each triggering another CI run.
- **German README lags.** It needed catch-up commits in increments 9 and 10.
- **The plan is getting heavy.** Plan and decision records are about 44 KB and every session reads them in full.

## Accumulated debt (stage risk)

1. **Live runs diverge from the kernel.** Agents publish an event's outputs only after the rationale is written; live with a model and without pauses, the run differs (confirmed in increment 7). Today only "wait at T+12:00" or a full cache prevents this.
2. **Approvals without effect.** Approved fleet recommendations, maintenance windows and shift rosters do nothing; nothing lifts `fleet.halt`; no dispatch command for a person exists. The inbox (increment 12) will make this visible.
3. **Scripted vs. live control.** The scripted `decision:` step and the kill step at T+20:30 will compete with the inbox (12) and the presenter panel (13).
4. **Hosts keep state across runs.** A second run without restarts differs; reset is planned for increment 13.
5. **No clock ticks.** Time advances only with events and the fleet stops when the script ends; on the map (11), trucks jump from node to node.
6. **Stale `FleetState.LoadingPoint`** after a re-plan (decision 0003); the plan says to fix it first in increment 11.

## Actions

All actions are tracked in `docs/implementation-plan.md` (increments 10a–10c and 13a, notes in 11 and 12, workflow step 6), because sessions read the plan, not this retrospective.

| # | Action | When |
| --- | --- | --- |
| 1 | Fix `FleetState.LoadingPoint` in its own increment; on the map, show truck positions honestly as "last node passed". | 10a; note in 11 |
| 2 | Decision record 0007 "Scripted vs. live decisions": a simulator switch that skips scripted `decision:` and `kill` steps. Applies to 12 and 13. | 10c |
| 3 | For every inbox approval, state whether it has an effect or is only logged; make it part of increment 12's acceptance. | Note in 12 |
| 4 | Fix rationale latency (publish rationale-free outputs first) as a small increment instead of relying on presenter pauses. | 10b |
| 5 | Slim the plan: move "Done" notes of finished increments into decision records; keep only what open increments need. | 10c |
| 6 | Tick the plan and update the README in the feature commit, so a pull request needs no follow-up commit. | Workflow step 6 |
| 7 | Hold a short retrospective after increment 13 (before stage operation). | 13a |
