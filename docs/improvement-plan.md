# Bahamut improvement plan

As of: 2026-11-18 · Basis: increments 0–18 compared with `docs/capstone.md` (Case Study 23)

## Verdict

The demo is a strong answer to the capstone's hardest requirement, **"safety-critical logic outside the LLM, humans control evacuation and stop-work"**. Every decision is a deterministic rule on simulated time, pinned by golden logs; the LLM only writes cached rationale text; a separate safety layer can only restrict; and the run you see live is provably the kernel's run.

It covers the capstone's breadth less well. Three gaps would be visible to a mining audience:

1. **The exclusion zone does not protect people.** The capstone's L4 agent "geofences autonomous equipment around people and blasting". We geofence blasts, seismic events and gas, but no rule reads crew positions. In act 3 the envelope *approves* `truck-a` on decline → **section-1** → section-2 while crew-b works in section-1. crew-a musters there at T+15:00, the truck passes at T+17:00, and at T+20:30 it stops for manual dispatch in the same zone (golden log line 20).
2. **People can only answer, not start.** The safety officer approves or rejects what agents propose. They cannot raise an evacuation, a stop-work or a manual lock on their own. "Kill switches at every level" is today one switch per agent, with no site-wide or fleet-wide stop.
3. **The business case is not on screen.** Productivity +12%, downtime −25%, LTIFR and autonomous utilization are the success measures, but the demo measures none of them.

## What we achieved

| Capstone element | Status | Where |
| --- | --- | --- |
| Safety Risk Agent, L2: fuses gas, seismic, ventilation, **proximity**; alarms human-triggered | Mostly. Seismic, blast, fan vibration, methane and crew presence feed a TARP score, and withdrawal is a human decision. **No proximity data**, and only methane among gases. | `SafetyRiskAgent`, `MethaneTarp`, 0004, 0011 |
| Fleet Dispatch Agent, L3: assigns autonomous **and manned** trucks to loads, sequences routes | Partly. It re-plans autonomous trucks away from danger within the envelope (E1–E6). It does no load assignment, no manned trucks and no sequencing or productivity logic. | `FleetDispatchAgent`, 0003 |
| Exclusion Zone Agent, L4: geofences around **people** and blasting | Partly. Blast, seismic and gas locks and halts are enforced autonomously, with hysteresis and lifting (X1–X5). **Nothing geofences around people** (see verdict 1). | `ExclusionZoneRules`, `EnvelopeRules` |
| Maintenance Trigger Agent, L3: predicts failures, **books** windows | Partly. A vibration trend proposes a window, which is brought forward when the zone is unsafe and empty. Every window is a `HumanDecision` and approval is only logged, so it behaves like L2. "Predicts" is a threshold. | `MaintenanceAgent` |
| Shift Planning Agent, L2: rosters within fatigue **and skills** rules | Partly. It reassigns withdrawn crews and flags anyone over 10 h. Qualifications are carried in the payload but **no skills rule exists**. | `ShiftPlanningAgent` |
| Edge orchestrator, intermittent connectivity, cloud for training and cross-site | Edge: yes (all localhost, NATS, runs offline). Cloud: none, by design (the stub was removed in 18a). No store-and-forward, training or cross-site; they stay in the talk track. | 0005, 0010 |
| Safety logic outside the LLM | **Yes, and strongly.** The LLM writes rationales only, behind a cache with a template fallback. Prompts are versioned and hash-pinned, and a rubric evaluates the output. | 0001, 0007 |
| MHSA accountability | Partly. Every decision is a bus event with evidence ids, stored in JetStream. Decisions carry a free-text *role*, not a person; the web UI has no sign-in. | 0004, 0008 |
| POPIA for worker data | Not addressed. Crew ids look pseudonymous, but hours worked (fatigue data) is visible to every viewer, and the stream has no retention limit. | – |
| Kill switches at every level | Per agent only, plus fail-safe E6 and fallback to manual dispatch. No site-wide, fleet-autonomy or safety-layer level. | 0005 |
| Humans control evacuation and stop-work | Yes for what agents recommend (`HumanDecision`, never automatic). No human-initiated path. | 0004, 0008, 0012 |

**Engineering achievements worth keeping:** one decision path for the kernel and live (`AgentComponent`, `ComponentHost`); golden logs for two scenarios; 248 tests, including a full live run on the in-memory bus checked against the golden log; a simulated clock; run reset without restarts; a one-command stage (`scripts/demo.sh`); a browser-driven stage run and fallback video; 13 decision records; and every PR merged with CI green.

## Critical observations beyond the capstone checklist

- **The safety layer depends on an agent.** Envelope rules E2 and E3 read `risk.zone`, which the Safety Risk Agent publishes. If `safety-risk` is killed, the envelope keeps judging on its last levels, with no staleness check. This breaks the layering the demo argues for, because a switched-off L2 agent quietly weakens the L4 layer.
- **There is no fail-safe on loss of the safety layer.** If `Bahamut.Safety.Host` stops, autonomous trucks keep driving their approved routes. Real autonomous haulage systems stop on a missing safety heartbeat. Since increment 18 the simulated clock makes a heartbeat cheap to build.
- **The bus is open.** Any process may publish `fleet.cmd.approved` or `fleet.halt`, and the fleet simulator obeys. The envelope is a convention, not an enforced boundary. That is fine for a demo, but it should be shown as solved, because an audience of engineers will ask.
- **"Agentic" is mostly rules with narration.** This is deliberate and defensible, but someone will ask "where is the AI?". The capstone's "support safety officers with real-time risk assessment" and "cloud used for model training" offer two honest answers we do not show yet: read-only Q&A over evidence, and a trained model behind a deterministic, versioned interface.
- **Live ordering is not guaranteed** (known limitation). Only the kernel orders world → safety → agents. A live replay of the recorded JetStream run through the kernel would turn "live equals kernel" from a test claim into an audit tool.
- **Smaller limitations, already documented:** one-minute resolution, trucks drawn at their last node, stale state after `resume`, and an inbox decision made before its gate carrying an earlier time. None needs action before the items below.

## Improvement plan

Each item is an increment in the usual workflow: branch, tests, golden log, decision record, README. Numbering continues from 18. Priorities: **P1** fixes something an expert audience would catch on stage. **P2** closes capstone coverage. **P3** is the production path, shown in a short demo or only described in the talk track.

### P1: safety credibility

**19 · People geofence (rules X6 and E7).** *Design fork: decide before coding.*

- E7 (envelope): no autonomous route enters a zone with people (from `crew.position`; the envelope already reads world events).
- X6 (exclusion zone controller, runtime, L4): when people and an autonomous truck share a zone, or a crew enters a zone an autonomous truck is heading to, halt autonomous vehicles there. Lift the halt when the zone is clear (as X5).
- Consequence for act 3: all three routes to section-2 are rejected (E3 ramp, E7 section-1, E1/E2 via section-4/3). Dispatch hands `truck-a` to a person at T+12:00, so manual dispatch moves from act 5 into act 3. **Option A:** keep this; it is a stronger "the envelope says no" moment. **Option B:** move crew-b or change the road graph so one route stays legal, which keeps today's act 3 story.
- Acceptance: the golden log shows no autonomous truck in a zone with people at any tick. A property test over all routes and crew placements in `MineLayout` checks the same. Mutation check on E7 and X6.

**20 · Fail-safe on stale or missing safety inputs.**

- The envelope treats `risk.zone` as untrusted once `safety-risk` is killed or silent for N simulated minutes: E4 rejects autonomous proposals, while stop commands still pass.
- `Bahamut.Safety.Host` publishes a heartbeat on every tick. The fleet simulator halts autonomous trucks after two missed heartbeats (new rule in the world, decision record).
- Act 5 gains an optional beat: kill `safety-risk` and watch the envelope fail safe.
- Acceptance: kernel tests for a killed Safety Risk agent and a missing heartbeat, and the golden log unchanged when nothing fails.

**21 · Human-initiated stop-work, evacuation and kill switches at every level.**

- Inbox or panel actions (`human.command`, new payload): *stop-work in zone* (lock and halt by a person, lifted only by a person), *evacuate zone* (crews withdrawn, as an approved recommendation), *autonomy off* (all autonomous trucks to manual dispatch) and *all agents off* (site-wide kill, E6 for every agent).
- The safety layer executes these deterministically, because a person's order restricts. Agents only observe them.
- Acceptance: each action is replayed in the kernel at a gate and gives a pinned log. Nothing an agent publishes can lift a person's lock.

### P2: capstone coverage

**22 · KPI strip with baseline comparison.** Deterministic metrics from the event stream:

- tonnes per truck-hour, autonomous utilization, minutes of halt or manual dispatch, unplanned downtime (fan out of service), and exposure minutes (people in an orange-or-above zone);
- shown in the UI and in the kernel table;
- a "radio baseline" variant of the scenario (no agents, fixed delays for a person's dispatch) gives a before/after comparison, labelled honestly as demo values.

This puts the business case on screen without claiming real numbers.

**23 · Maintenance acts at L3.** *Done (increment 23, 2026-11-20): act 2's routine window is the agent's own booking, checked by the envelope; see decision 0017.*

- Book a window autonomously when the fan's zone is green or yellow and empty (a maintenance envelope: no booking into a locked zone or one at orange or above, and no booking while people are scheduled there).
- Only re-entry into an orange zone stays a `HumanDecision`.
- A booked window takes the fan out of service and feeds the ventilation signal back into Safety Risk, so downtime becomes measurable for item 22.

**24 · Skills rules in shift planning.** *Done (increment 24, 2026-11-20): shown in the methane scenario, a failing fan with no fitter on shift; see decision 0004.*

- Rules: each working section needs a supervisor; a maintenance window needs a fitter, which links to item 23; electrical work needs an electrician.
- Flag a violation with the same weight as fatigue.
- Uses the `qualification` field that already exists.

**25 · Proximity signal.**

- New world event `sensor.proximity` (a vehicle–person proximity alert from the collision avoidance system).
- Safety Risk scores near misses. X6 uses a proximity alert as an immediate halt trigger.
- Give it a short scripted moment in the reserve scenario rather than changing the main one.

**26 · Dispatch assigns loads (manned and autonomous).**

- Load queue per loading point and crusher sequencing.
- Manned trucks get advisory assignments, because a driver decides. Autonomous trucks get proposals through the envelope.
- Optimisation stays deterministic, for example earliest finish with fixed tie-breaks. This is the logic behind "haulage productivity" in item 22.

**27 · "Ask" answers with the model (read-only).**

- The inbox's Ask button answers safety-officer questions over the item's evidence chain.
- Constraints: stateless, no tools, cached per question and evidence hash, template fallback, and no effect on any decision.
- This is the capstone's "support safety officers with real-time risk assessment" and the honest answer to "where is the AI?". It needs an update to decision 0001.

### P3: production path and governance

**28 · Store-and-forward to the cloud.** *Dropped (user, 2026-11-19): the system works only on site, and increment 18a removes the cloud link stub (`docs/ux-plan.md`). Cloud training and cross-site optimisation stay in the talk track.*

**29 · Accountability and access.**

- Named demo sign-in for the inbox and panel, with roles: safety officer, controller, presenter. `human.decision` records the person as well as the role.
- NATS accounts or permissions so that only the envelope publishes `fleet.cmd.approved` and only the exclusion zone controller publishes `fleet.halt` (in `compose.yaml`).
- A test shows that a forged approval is refused by the bus.

**30 · Incident report and replay.**

- Export one incident's chain from JetStream (evidence → score → recommendation → decision → effect, with rationale and prompt version) as a printable page, for MHSA accountability.
- `Bahamut.Demo.Kernel --replay <stream>` re-runs a recorded live run and diffs it against the kernel.

**31 · POPIA and union notes.**

- Retention (`MaxAge`) on the stream, and fatigue hours shown only to the safety officer role.
- A short `docs/governance.md`: purpose limitation for worker data, what is monitored and why, how union consultation shapes it. This is mostly talk track; the code changes are small.

### Suggested order

19 → 20 → 21 make the safety story unassailable and touch the golden log, so do them before any rehearsal. 22 makes the business case visible. Then pick from 23–27 by the audience; 27 is the cheapest "AI" moment. P3 items suit a technical follow-up session more than the management cut.

### Explicitly not planned

- Real TARP values, real mine standards or real sensor integrations. Demo values stay labelled as such.
- An LLM in any decision path, including dispatch optimisation (item 26 stays deterministic).
- Multi-site deployment. Three countries stay in the talk track; cross-site work is out of scope (item 28 is dropped).

### Decisions (2026-11-18)

1. Item 19: **option A**. All three routes in act 3 are rejected, and `truck-a` goes to manual dispatch at T+12:00.
2. Items 19–22 are now open increments in `docs/implementation-plan.md`, which holds their working scope. Items 23–31 stay here as the backlog.
3. 2026-11-19: a usability review added increments 18a–18d before 19 (`docs/ux-plan.md`): remove the cloud link, one control room view, agent provenance on screen, a living map. UI for 19–22 goes into the control room.
