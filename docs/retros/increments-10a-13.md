# Retrospective · increments 10a–13

Date: 2026-11-18 · Scope: increments 10a, 10b, 10c, 11, 12 and 13 · Next: increment 13b (stage polish), then 14 (stage operation)

## Facts

- 6 increments, 6 pull requests (#16–#21), each a single commit with CI green; from first commit (17:32 on 2026-11-17) to last merge (11:12 on 2026-11-18), with the evening pause between 10b and 10c.
- Tests: 170 → 212 `[Fact]`/`[Theory]` (247 test cases); about 3,900 lines added in `src` and `tests`.
- Decision records 0007 (rationale timing), 0008 (scripted vs. live decisions) and 0009 (simulator control and run reset); the plan shrank from 30 KB to 11 KB.
- The golden log changed once (10a: three `loadingPoint` values); every later increment left it untouched.

## What went well

- **All seven actions of the last retrospective are done:** loading point (10a), decision 0008 (10c), the inbox's effect table (12), rationale latency (10b), the lean plan (10c), single-commit pull requests (every PR), and this retrospective.
- **Live equals kernel, now proven by tests.** 10b removed the model from the decision path; 12 and 13 added tests that replay the inbox's and the panel's decisions at their gates and get the golden log back, the last one with every component as a separate host on the in-memory bus.
- **Browser checks found real problems.** Headless Chrome over the DevTools protocol caught the map's overlapping labels (11) and drove the acceptance runs of 12 and 13 with clicks only.
- **Mutation checks every increment.** Each key rule was broken once on purpose and the intended test failed.
- **Asking at a real fork paid off.** In 10b the user chose "template now, model later" and added the cache check and clean shutdown, which made the stage pre-run simple.

## What did not go well

- **A planned fix did not fit the goal.** 10b's scope proposed two narrow fixes; only at implementation time did it show that fleet dispatch's own proposals would still wait for the model. The design question came late.
- **Decision numbers were promised too early.** The plan reserved "0007" for 10c; 10b needed a record first, so 10c's became 0008 and the plan had to be renumbered.
- **Edits by script hit more than intended.** Bulk text replacements (Python `str.replace`) changed a second, unrelated place twice (11, 12) and needed follow-up fixes before the build was green.
- **Test bugs, not code bugs.** A race in a background-call test (10b) and a test helper that built the panel's command before the panel had seen the gate (13) each cost a round; both were in the tests.
- **The German README lags.** It was last updated for increment 10; six increments of README changes wait for translation.
- **No run with the real model since increment 9.** All live checks used `--no-llm`; the local rationale cache holds 5 of 6 texts (shift planning is missing).

## Debt (stage risk)

| # | Debt | Since | State |
| --- | --- | --- | --- |
| 1 | Live runs diverge from the kernel | 0–10 | **Fixed** (10b, tested in 12 and 13) |
| 2 | Scripted vs. live control | 0–10 | **Fixed** (0008, 12, 13) |
| 3 | Hosts keep state between runs | 0–10 | **Fixed** (13) |
| 4 | Stale `LoadingPoint` | 0–10 | **Fixed** (10a) |
| 5 | Approvals of fleet recommendations, maintenance windows and rosters are only logged; no person's dispatch command; halts are permanent | 0–10 | Open, stated in the UI; reserve increment 16 |
| 6 | No clock ticks: trucks jump node to node, nothing moves after the last scripted step | 0–10 | Open; reserve increment 16 |
| 7 | The map shows section-4 at its last reported score (0.90) after the withdrawal, while Safety Risk's internal score is 0.70 | 11 | Open; confusing on stage → 13b |
| 8 | A decision made before its gate (e.g. during the act 2 pause) carries the earlier time and may miss the rationale cache | 12 | Operator discipline → checklist in 14 |
| 9 | The real model has not run live since increment 9; cache incomplete | 10b | → 14 (pre-run and check) |
| 10 | Reset aborts the simulator only; an agent's late output can follow it | 13 | Accept; stated in decision 0009 |

## Actions

All actions are tracked in `docs/implementation-plan.md`, because sessions read the plan, not this retrospective.

| # | Action | Where |
| --- | --- | --- |
| 1 | Stage polish: the map must not show a stale score as current; review the stage pages at 1920×1080 for anything else that reads wrong from the back of a room. | New increment 13b |
| 2 | Pre-run with gemma4:26b, `--check-cache` complete, and one full browser-driven run with the real model before declaring the stage ready. | Increment 14 scope and acceptance |
| 3 | Rehearsal checklist: start the UI before the scenario; approve at the gate, not during the act 2 pause; what to do if a gate is skipped. | Increment 14 scope |
| 4 | Before implementing an approach the plan suggests, check that it reaches the increment's goal; if not, ask before coding. | Workflow step 2a |
| 5 | Refer to future decision records by topic, not by number. | Working notes |
| 6 | Edit with unique anchors (the Edit tool, or one replacement per anchor and a count check); never a blind replace-all in a script. | Working notes |
| 7 | Every pull request lists the README sections that changed, so the German translation can follow. | Workflow step 6 |
| 8 | Keep the open debts 5 and 6 visible: approvals with an effect, a person's dispatch command, lifting halts, clock ticks. | New reserve increment 16 |
