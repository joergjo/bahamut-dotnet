# 0016 · KPI strip and radio baseline

Status: accepted · Date: 2026-11-19 (increment 22)

## Context

The capstone names its success measures: lost-time injury frequency, tonnes per truck-hour, unplanned downtime and autonomous fleet utilization. The demo showed none of them. The improvement plan (item 22) asks for deterministic metrics from the event stream, shown in the UI and the kernel table, and for a "radio baseline", the same scenario without agents, to compare against. Everything is labelled as demo values.

Three of the plan's assumptions did not hold against the simulator, and the user decided them (2026-11-19):

- **Exposure needs a hazard reference both runs share.** "People in a zone at orange or above" depends on Safety Risk, an agent, so a baseline without agents would have no orange at all. Decided: exposure counts people in a zone the **safety layer** has closed (locked, or halted by the exclusion zone controller). The controller runs in both runs and uses no agent.
- **Fan downtime has no source yet.** No event takes a fan out of service; maintenance windows are only proposed, and the main scenario's is rejected. Decided: count **approved** maintenance windows as downtime. That is 0 in both scenarios today; improvement item 23 (booked windows) fills it in.
- **The measuring window.** Decided: the **whole run**, from the scenario's start to its last clock tick (the script plus an hour), and live up to the current simulated time. Switching an agent off costs autonomy, and the strip shows that honestly.

## Decision

- **Metrics (`KpiMeter`, `KpiValues`, package-free in `Bahamut.Presentation`).** A fold over the event stream in time order. State carries forward between events, so quiet time counts too, and `At(t)` adds the time up to any later moment (never before the latest event).
  - *Tonnes per truck-hour:* loads × 60 t (`KpiMeter.TonnesPerTrip`, a demo value) over truck-hours. A load is a truck arriving at its loading point (`fleet.state` idle there, after being en route). Truck-hours count every truck from its first state to the end.
  - *Autonomous utilization:* the share of autonomous truck time not halted, in manual dispatch or stopped fail-safe.
  - *Stopped minutes:* autonomous truck-minutes halted, in manual dispatch or fail-safe.
  - *Exposure:* person-minutes (headcount × minutes) in a zone that is locked (`zone.lock`) or halted (`fleet.halt` until `fleet.halt.lifted`). Both count only from the exclusion zone controller, as in the envelope and the fleet (decision 0015). Stop-work (X7) and the people geofence (X6) count, because they close the zone.
  - *Fan downtime:* minutes of approved maintenance windows (`human.decision` approving a `maint.window.proposed`), for the part that lies within the run so far.
- **Radio baseline (`RadioBaseline` in `Bahamut.Presentation`, `RadioPeople` in `Bahamut.Scenario`).** The same scenario with the world (fleet, crews), the exclusion zone controller and the safety host's heartbeat. It has no agents and therefore no envelope, which exists to judge agents' proposals and needs Safety Risk's levels (E4). The script keeps only the world's steps: `decision:` steps answer agents' recommendations and kill switches switch agents, so neither exists here. Clock ticks run to the same end as the demo run's schedule, so both runs are measured over the same time. People act on the radio after fixed delays (demo values), each only if the zone is still closed when the call is due:
  - 5 minutes after a zone closes, the controller stops every truck whose route still leads into it, where it is. The command goes straight to the fleet as `fleet.cmd.approved`, proposed by `controller`: without agents there is no envelope.
  - 10 minutes after a zone closes, the shift boss evacuates it (`human.command`, role `shift-boss`), if people are still there.
  - People act on the safety layer's heartbeat at or after the due time. The heartbeat comes after the fleet's moves at the same tick, so a stop names the node the truck is at. At a whole minute taken by a scripted step there is no tick, and the call waits for the next one.
  - The radio's events carry the script's source (`simulator`), like every person's event in a kernel run, so `HumanCommand.FromPerson` accepts them. `PeopleSources` is unchanged.
  - `RadioBaseline.Run` plays the baseline synchronously under the kernel's rules. A test pins it byte-for-byte against `DemoKernel` on the same components, so the web needs no kernel reference.
- **Kernel.** After the table, the kernel prints both runs' measures over the same time ("with agents", "radio baseline"). `--baseline` plays the radio baseline's table instead.
- **Control room (`KpiStrip`, `KpiTiles`, `KpiStripView`).** One shared `KpiStrip` takes every bus event at once, not through the reveal: the values add up time, not moments. It starts over with each run (`ScenarioRun.Starts`) and clears at a reset. The run's built-in scenario is recognised from its start events (crews and trucks at the start time: ids, subjects, payloads). A scenario of its own has no baseline, and its tiles show the live value only.
  - The baseline is measured at the live run's latest time from its events *before* that moment. At a gate the live world has not played that moment yet (it waits for a person), so counting the baseline's events at the same moment showed truck-b's load at T+15:00 as a red "0.0 / 60.0" for the whole gate.
  - Five tiles: t / truck-h, Autonomy, "Stopped, truck-min", "Exposure, person-min" and "Fan down, min". Each shows "live / baseline". The live value is green when the run with agents does better and red when it does worse, comparing the values as shown. Tooltips say what each tile measures and that it is a demo value; the strip is labelled "demo values, agents / radio".
  - **Placement:** over the map's top right, not in the header as the plan said. At 1920×1080 the header had no room left: the strip pushed the presenter's caption ("Waiting for the safety officer…") out of the header and the state badge overlapped. The map's top band is empty at that size. Zone actions keep the top left.

## Consequences

- Both golden logs and the rationale cache are unchanged. The metrics are pinned against both golden logs, and the kernel run measures like its golden log.
- Main scenario, T−05:00 to T+1:20:00, with agents / radio: 14.1 / 14.1 t per truck-hour (one load each: truck-b; truck-a stops at the decline with agents, on the ramp by radio), autonomy 30 % / 100 %, 119 / 0 stopped truck-minutes (the act 5 kill switch hands truck-a and truck-c to people for the last hour), exposure 18 / 60 person-minutes (crew-a withdrawn at T+15:00 by the approved recommendation, at T+22:00 by radio), fan downtime 0 / 0.
- Methane scenario, T−05:00 to T+1:14:00: 45.6 / 45.6 t per truck-hour, autonomy 100 % / 97 %, 0 / 2 stopped truck-minutes, exposure 0 / 18, fan downtime 0 / 0. In the baseline, the stop due at T+15:00 is not made (section-2 opened at T+14:00). truck-a then drives in among crew-c, and the people geofence (X6) halts it at T+18:00. The shift boss's call, due since the lock at T+10:00, finds section-2 closed again and evacuates it at T+20:00.
- On stage, at the end of the show, the strip reads 41.4 / 41.4 t per truck-hour, 88 % / 100 % autonomy, 7 / 0 stopped minutes and 18 / 60 exposure. The clock has not run its hour yet.
- The numbers depend on demo assumptions, and the tooltips and the README say so. The simulator has no haul cycle (a truck drives once to its loading point), so loads are few and tonnes per truck-hour hardly differ. The radio delays decide the baseline's exposure: a 3-minute withdrawal would equal the run with agents (pinned by a test). Lost-time injuries are not modelled; exposure stands in for them.
- The stage run passed twice in a row with the strip.

## Implementation notes (increment 23)

- Fan downtime now has a source (decision 0017): planned windows (booked by the envelope for Maintenance, or approved by a person) count their whole length; a fan nobody planned for in time is expected to fail 10 h after its first rising reading and be out for 4 h. Counted over the fan's horizon, not up to the measured time, and labelled "booked or expected". Both scenarios: 120 / 240 min. The other measures are unchanged.
