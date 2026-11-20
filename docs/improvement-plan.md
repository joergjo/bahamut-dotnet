# Bahamut improvement plan

As of: 2026-11-20 · Basis: increments 0–27a (main at `233ccda`) compared with `docs/capstone.md` (Case Study 23). The P3 items (29–31) are not implemented yet; this review judges the demo without them.

The first review (2026-11-18, increments 0–18) found three gaps: no geofence around people, people could only answer and not start, and the business case was not on screen. Increments 19–22 closed all three, and 23, 24 and 27 added maintenance at L3, skills rules and Ask with the model.

## Verdict

On **safety and governance** the demo now meets the capstone convincingly. Every decision is a deterministic rule on simulated time, pinned by golden logs. The LLM only writes text (rationales, Ask), behind a cache with a template fallback. The safety layer can only restrict and fails safe on silence. People decide, and can also start, every evacuation and stop-work, and kill switches exist at every level.

The **business case** is the weak spot, and it is what the executive sponsor (the COO) looks at:

1. **The KPI strip argues against the agents in the main scenario.** Tonnes per truck-hour are equal (14.1 / 14.1), and autonomy (30 % / 100 %) and stopped minutes (119 / 0) are red. The cause is how they are measured, not what the agents do (see observation 1).
2. **Dispatch does not coordinate the manned fleet or assign loads** (item 26). The capstone's business challenge is explicitly the manual, radio-based coordination with manned equipment; truck-b is background only. Without load assignment the productivity tile cannot say anything.
3. **The people geofence acts only once a truck is among people** (rule X6 is same-zone only; see observation 2).

No P2 item is open besides 34; items 25 (proximity) and 26 (haul cycle, load assignment) are done.

## Capstone coverage

| Capstone element | Status | Where |
| --- | --- | --- |
| Safety Risk Agent, L2: fuses gas, seismic, ventilation, proximity; alarms human-triggered | Mostly. Seismic, blast, fan vibration, methane and crew presence feed a TARP score; withdrawal is a person's decision. Proximity alerts count as near misses since item 25 (reserve scenario); methane is the only gas. | `SafetyRiskAgent`, `MethaneTarp`, 0004, 0011 |
| Fleet Dispatch Agent, L3: assigns autonomous **and manned** trucks to loads, sequences routes | Partly. It re-plans autonomous trucks away from danger within the envelope (E1–E7) and hands them to a person after three rejections. **No load assignment, no manned trucks, no sequencing** (item 26). | `FleetDispatchAgent`, 0003 |
| Exclusion Zone Agent, L4: geofences autonomous equipment around people and blasting | Yes, with one gap. Blast, seismic, gas, people (X6) and a person's stop-work (X7) lock or halt autonomously, with lifting (X5); E7 keeps new routes out of zones with people. X6 halts only when truck and people are **in the same zone** (observation 2). | `ExclusionZoneRules`, `EnvelopeRules`, 0003, 0015 |
| Maintenance Trigger Agent, L3: predicts failures, books windows | Yes. Maintenance books the routine window itself, the envelope checks it (E8–E10), and a person can cancel it; re-entry into an orange zone stays a person's decision. "Predicts" is a rising-trend threshold, which is fine for a demo. A booking is checked only once (observation 4). | `MaintenanceAgent`, 0017 |
| Shift Planning Agent, L2: rosters within fatigue and skills rules | Yes. 10-hour fatigue rule, supervisor per working section, fitter on shift for a failing fan (shown in the methane scenario). An approved roster is only logged, which fits L2. | `ShiftPlanningAgent`, 0004 |
| Edge orchestrator, intermittent connectivity; cloud for training and cross-site | Edge: yes; everything runs on localhost and offline, so "the site keeps working without a link" is true. Cloud training and cross-site optimisation stay in the talk track (item 28 dropped by the user). | 0005, 0010 |
| Safety-critical logic outside the LLM | **Yes, and strongly.** Rationales and Ask answers are text only: stateless, no tools, cached, grounding-checked (Ask), template fallback, no effect on any decision. | 0001, 0007 |
| Humans control evacuation and stop-work | Yes: as `HumanDecision` on an agent's recommendation and as a person's own command (stop-work X7, evacuate). | 0004, 0008, 0015 |
| Kill switches at every level | Yes: per agent (E6), autonomy off, all agents off, stop-work per zone, and fail-safe on missing heartbeats (E4, fleet stop). | 0005, 0014, 0015 |
| MHSA accountability | Partly. Every decision is a bus event with evidence ids in JetStream, and Ask shows the evidence chain. Decisions carry a role, not a person; the UI has no sign-in; the bus is open (P3, items 29 and 30). | 0004, 0008 |
| POPIA for worker data, union consultation | Not addressed (P3, item 31). Since 22c the fitter's hours ("10 h 35 min") are shown large on the projector; the ids are pseudonymous. | – |
| Outcomes: LTIFR, haulage productivity +12 %, unplanned downtime −25 %, autonomous utilization | Partly. Exposure (stand-in for LTIFR) 18 / 60 person-min and fan downtime 120 / 240 min (unplanned: 0 with agents) support the case. Tonnes per truck-hour are equal, and autonomy and stopped minutes are worse (observation 1). | `KpiMeter`, 0016 |

**Engineering achievements worth keeping:** one decision path for kernel and live; golden logs for two scenarios; 419 tests, including a full live run on the in-memory bus checked against the golden log; heartbeats and fail-safe; a one-command stage and a browser-driven stage run; 17 decision records; and every PR merged with CI green.

## Critical observations

1. **The success measures compare unlike states.**
    - Autonomy 30 % / 100 % and stopped 119 / 0 truck-min (whole run, the script plus an hour) come **only** from act 5's kill switch, a presenter's action: truck-a and truck-c are in manual dispatch from T+20:30 to T+1:20 (`KpiTests`). The radio baseline does not replay that kill.
    - The meter counts status flags, not utilization. In the baseline the radio stop (`RadioPeople.Stop`, a one-node route) leaves truck-a idle, and idle counts as autonomous. With agents truck-a also stands idle at the decline from T+12:00, waiting for a person, and counts as autonomous until the kill. A truck with no task counts as "autonomy".
    - Tonnes per truck-hour are 14.1 / 14.1 because the only load in the whole run is the manned truck-b's. **The autonomous trucks move no tonnes in either run**, which is the opposite of the message "safety is the precondition for autonomous fleet ROI".
    - Exposure and fan downtime are fair and favourable, but rest on fixed assumptions (radio delays 5 and 10 min; a fan fails after 10 h and is out 4 h), as the README says.
2. **The geofence lets a truck reach the people first.** X6 halts only when people and an autonomous truck share a zone; the case in the first review's item 19, "a crew enters a zone an autonomous truck is heading to", was not built. Together with two documented limitations (start plans are not judged; stop-work does not stop a truck on its way in), truck-a heads for section-4 and its six people from T−05:00. Without the seismic event, only its arrival among them would stop it. This does not show on stage, but a mining expert will ask.
3. **Manned equipment has no part in the story.** The capstone names coordination with manned equipment as the problem; the demo shows coordination with the safety officer very well, with manned vehicles not at all. Item 26 is also what would make the productivity tile meaningful.
4. **Bookings are checked once.** A zone that is locked or turns orange after an agent's booking does not cancel it (it happens in the methane scenario). "Acts within the envelope" is more credible if the envelope re-checks a booking when its zone changes or when the window starts.
5. **Without P3, two questions have no on-screen answer.** Anyone in the browser can approve as the safety officer, and any process can publish `fleet.cmd.approved` or `fleet.halt` (item 29). The fitter's hours on the projector invite a POPIA question (item 31). For the management cut a prepared sentence each is enough; for an engineering audience, item 29 is the likely first question.
6. **Documentation drift.**
    - README, "Expected flow": "section-3 locked … until T+00:30" should be T+30:00, and "truck-a at section-1 at T+17:00" is stale since increment 19 (the golden log keeps truck-a at the decline).
    - `CLAUDE.md`, non-negotiables: "The LLM only writes `Rationale` text" no longer holds since Ask (increment 27, decision 0001).

## Improvement plan

Each item is an increment in the usual workflow: branch, tests, golden log, decision record, README. Priorities: **P1** fixes something an expert audience would catch on stage. **P2** closes capstone coverage. **P3** is the production path, shown in a short demo or only described in the talk track.

### Done since the first review

19 people geofence (E7, X6) · 20 fail-safe on stale or missing safety inputs · 21 people's stop-work, evacuation and kill switches · 22 KPI strip with radio baseline · 23 maintenance at L3 · 24 skills rules in shift planning · 27 Ask with the model · 32 fair success measures (with 35, documentation drift) · 33 geofence ahead of the truck · 25 proximity signal. How they work is in the decision records (0003, 0014–0017, 0004, 0001; 32 in 0016; 25 in 0003 and 0011).

### P1: the business case and the geofence

**32 · Fair success measures.** *Done (increment 32, decision 0016): autonomy is driving to work with no closed zone ahead; no kill replay, since the kill hits idle trucks. Main scenario 10 % / 10 %, stopped 153 / 153.*

- Autonomy counts productive time: an autonomous truck is "under autonomy" while it drives a route with a task (to a loading point or the crusher). Halted, in manual dispatch, stopped fail-safe, or idle with no task counts as stopped, in both runs.
- Compare like with like: either the baseline replays the script's kill switch (the controller dispatches by radio after a fixed delay), or the autonomy and stopped tiles are measured up to the end of act 4 and the kill is shown separately. *Design fork: ask the user which option before writing any code for this item.*
- Until item 26 exists, the talk track says "safer, with no loss in productivity", not "+12 %".
- Acceptance: `KpiTests` pins the new values against both golden logs and the baseline; the README's table changes; a test shows a radio-stopped idle truck counts as stopped.

**33 · Geofence ahead of the truck (X6 extension, maybe E7 on start plans).** *Done (increment 33, decision 0003): X6 ahead halts a truck at the node before a zone with people; start plans stay unjudged (user, 2026-11-20). Main golden log unchanged, as predicted.*

- X6: halt an autonomous truck at its current node when the next node on its route is in a zone with people, or when a crew enters the zone the truck is about to enter. Lift as today (X5).
- Optionally judge start plans through the envelope (E7), so that no autonomous truck ever heads into a zone with people.
- Acceptance: a property test over all routes and crew placements in `MineLayout`: no autonomous truck ever enters a zone with people. The main scenario's golden log should not change (truck-a is re-planned at T+12:00, before T+17:30); check it.

### P2: capstone coverage

**26 · Dispatch assigns loads (manned and autonomous).** *Done (increments 26a and 26b, decision 0018): the haul cycle, and load assignment by earliest finish with advice to manned drivers; truck-d, whose loading point closes, shows the difference (main 21.2 / 10.6 t per truck-hour).*

- Load queue per loading point, crusher sequencing, a haul cycle in the simulator (load, haul, dump, return), so that tonnes per truck-hour can differ.
- Manned trucks get advisory assignments, because a driver decides; autonomous trucks get proposals through the envelope.
- Deterministic optimisation, for example earliest finish with fixed tie-breaks. No LLM.
- This is the logic behind "haulage productivity" in item 32 and the capstone's "coordination with manned equipment".

**25 · Proximity signal.** *Done (increment 25, decisions 0003 and 0011): both alerts in the reserve scenario (manned truck-b near crew-b, autonomous truck-a on the ramp); X6 halts the autonomous truck by its id for 5 quiet minutes; a near miss alone is yellow (+0.30, 15 min); Fleet Dispatch sends a truck on after a lifted halt (user, 2026-11-20). Done before 26, by the user's choice.*

- New world event `sensor.proximity` (a vehicle–person alert from the collision avoidance system), also for manned trucks.
- Safety Risk scores near misses; X6 uses a proximity alert as an immediate halt trigger.
- A short scripted moment in the reserve scenario rather than in the main one. Fits well after 26, when manned trucks have work near people.

**34 · Bookings stay within the envelope.**

- The envelope re-checks an agent's booking when its zone is locked or turns orange or above, and at the window's start; a booking that no longer passes is withdrawn and goes to a person, as a rejected booking does today.
- Optional: a booked window takes the fan out of service for Safety Risk (the remaining part of the original item 23).
- Acceptance: a kernel test for the methane scenario (section-2 locked from T+10:00) shows the booking withdrawn; fan downtime changes accordingly.

**35 · Documentation drift (no increment of its own; with the next one).** *Done with increment 32.* Fix the README's expected flow (T+30:00; truck-a stays at the decline) and the LLM line in `CLAUDE.md` (rationales and Ask answers, both text only).

### P3: production path and governance (not implemented)

**28 · Store-and-forward to the cloud.** *Dropped (user, 2026-11-19): the system works only on site. Cloud training and cross-site optimisation stay in the talk track.*

**29 · Accountability and access.**

- Named demo sign-in for the control room, with roles: safety officer, controller, presenter. `human.decision` and `human.command` record the person as well as the role.
- NATS accounts or permissions so that only the envelope publishes `fleet.cmd.approved` and only the exclusion zone controller publishes `fleet.halt` (in `compose.yaml`).
- A test shows that a forged approval is refused by the bus.

**30 · Incident report and replay.**

- Export one incident's chain from JetStream (evidence → score → recommendation → decision → effect, with rationale and prompt version) as a printable page, for MHSA accountability. Ask's evidence chain is a good starting point.
- `Bahamut.Demo.Kernel --replay <stream>` re-runs a recorded live run and diffs it against the kernel.

**31 · POPIA and union notes.**

- Retention (`MaxAge`) on the stream; fatigue hours shown only to the safety officer role (needs 29), or as a flag without the number on the projector.
- A short `docs/governance.md`: purpose limitation for worker data, what is monitored and why, how union consultation shapes it. Mostly talk track; the code changes are small.

### Talk track until P3 exists

- "Who may approve?": the demo has roles, not sign-ins; in production every decision carries a named person (item 29).
- "Can a process forge an approval?": in the demo the bus is open; in production NATS permissions let only the safety layer publish approvals and halts (item 29).
- "What about worker data?": crews are pseudonymous; fatigue data serves the fatigue rule only, with retention and role-based visibility in production (item 31).

### Suggested order

32 → 33 make the business case and the geofence hold up in front of a mining audience, and are small. Then 26 (with 25 after it) if the demo is to show productivity and the manned fleet; it is the largest item and changes both golden logs. 34 and 35 go with whichever increment comes next. P3 items suit a technical follow-up session more than the management cut.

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
