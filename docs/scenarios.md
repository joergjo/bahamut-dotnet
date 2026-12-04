# Scenarios

## Expected flow in the main scenario

| Simulated time | Event | Exclusion zone controller | Safety Risk for `section-4` |
| --- | --- | --- | --- |
| T−05:00 | crew-a (6 people) in section-4 | – | Score 0.20 · green |
| T+00:00 | Blast in section-3 (adjacent zone) | **section-3 locked** (blast re-entry) until T+30:00 | Score 0.35 · **yellow**; fleet dispatch advises truck-d's driver to load in section-2 instead (followed at T+02:00) |
| T+11:30 | Vibration on fan-4b rising | – | Score 0.55 · yellow |
| T+11:30 | Maintenance books fan-4b's window for the next shift change (T+08:00), needs a fitter (increment 23) | Envelope **books** it (E8–E10: section-4 yellow, not locked, crew-a's shift ends when the window starts) | One activity line and a callout, no item for a person |
| T+12:00 | Act 2 (pause): seismic event M1.8 near section-4 | **Halt autonomous vehicles in section-4** (≥ M1.5) | Score 0.90 · **orange** → recommendation: withdraw the crew (decision rests with a person); revealed step by step |
| T+12:00 | Act 3 (same pause, revealed by the first Continue): fleet dispatch re-plans `truck-a` to section-2 | Envelope **rejects** all three routes: decline → ramp → section-2 (**E3**), decline → section-1 → section-2 (**E7**, crew-b works there), decline → ramp → section-4 → section-3 → section-2 (**E1**, **E2**, **E3**, **E7**, **E11**: section-4 is halted). Dispatch stops `truck-a` at the decline and hands it to a person ("Needs a person") | – |
| T+15:00 | Act 4, gate 1: the safety officer **approves** the withdrawal | – | crew-a moves to section-1 (by `crew-sim`); section-4 stays orange (0.70) |
| T+15:00 | Shift planning reassigns crew-a; maintenance proposes to bring the window forward (a person's decision; rejected at T+16:00, so the booking stands) | – | crew-a works in section-1 until T+08:00; **flagged:** the fitter would work 10 h 35 min (> 10 h). Section-4 is orange and empty, so the repair of fan-4b moves to now; the item shows the fitter's flag |
| T+16:00 | Act 4, gate 2: the safety officer **rejects** the repair ("Section-4 is orange and the fitter would exceed the 10-hour limit") | – | The fan's callout: "repair rejected by the safety officer"; the roster stays open |
| T+20:00 | Act 5: a wrong survey report says section-3 is cleared; Fleet Dispatch sends `truck-c` there | The lock stays (until T+30:00). Envelope **rejects** all three routes from the crusher into section-3 (**E1**, locked zone); dispatch stops `truck-c` at the crusher and hands it to a person | Fleet Dispatch's chip warns "3 proposals rejected in a row" |
| T+20:30 | Act 5: presenter switches `fleet-dispatch` off | Envelope would reject any further dispatch proposal (**E6**) | `truck-a` (at the decline) and `truck-c` (at the crusher) wait for **manual dispatch** |
| T+27:00 | The fan reading is 15 minutes old (increment 37) | – | Score 0.50 · **yellow** (blast and seismic event) |
| T+30:00 | Act 6 caption; the blast's re-entry window ends | **section-3 released** (X1) | – |
| T+30:30 | Act 6 (gate): the presenter switches `fleet-dispatch` **back on**; the fleet hands back `truck-a` and `truck-c` | Envelope **approves** `truck-a` decline → ramp → section-2, **rejects** `truck-c` through halted section-4 (**E11**), **approves** crusher → decline → ramp → section-2 → section-3 | – |
| T+33:00 | End card ready: "Show summary" shows the six key sentences (live only) | – | – |
| T+42:00, T+43:00 | After the script | **Halt on section-4 lifted** (X5) | Score 0.15 · **green** (the seismic event is 30 minutes old) |

Trucks: `truck-a` (autonomous) drives crusher → decline → ramp → section-4 and passes the decline at T+10:00; `truck-b` (manned) drives to section-1 and arrives at T+15:00; `truck-c` (autonomous, parked) waits at the crusher for section-3 until act 6 sends it there. At T+12:00 `truck-a` is at the decline, outside section-4, so the halt finds no truck there; fleet dispatch then tries to move it to section-2 (section-1 has crew-b, section-3 is locked, section-4 is orange), but every route is rejected, so it stops at the decline and waits for a person until act 6 hands it back; then it loads in section-2 and dumps at the crusher at T+1:06:00. It never enters section-4 while it is halted, or a zone with people.

In the kernel, the simulated world (fleet) comes first, then the safety layer, then agents; at the same simulated time the safety layer acts before any agent. The clock runs on for an hour after the script (decision 0013), the last scripted step being act 6's switch at T+30:30 (the end card at T+33:00 is for the audience and does not count): the halt on section-4 is lifted at T+42:00. Section-3 is released at T+30:00 by the clock's tick; act 6's gate is at T+30:30 so that the tick is not taken by a scripted step and the audience sees section-3 open before the switch. Fleet Dispatch is switched off until then, so the release alone does not send `truck-c` to section-3. Ticks make trucks report when they arrive: both trucks at the decline at T+10:00, `truck-b` at section-1 at T+15:00; `truck-a` stays at the decline from T+12:00 (increment 19).

Weights and thresholds are demo values (`SafetyRiskAgent.Assess`, `ExclusionZoneRules`), not real TARP or mine-standard values.

## Methane scenario

`scenarios/methane-section-2.yaml` is the reserve script for follow-up questions about gas (decision 0011). A gas detector reports `sensor.gas` (`GasReading`: sensor, zone, gas, percent by volume); only methane is evaluated. Scenario step:

```yaml
  - at: "T+10:00"
    event: sensor.gas
    sensor: gas-2
    zone: section-2
    gas: methane      # the default
    percent: 1.3
```

**Methane TARP** (`MethaneTarp`, `TARP-GAS-001`, demo values), used by Safety Risk and the exclusion zone controller alike:

| Methane | Level | Safety Risk score | Exclusion zone controller (X4) |
| --- | --- | --- | --- |
| below 0.5 % | green | – | releases a gas lock |
| from 0.5 % | yellow | +0.30 | – (holds an existing gas lock) |
| from 1.0 % | orange | +0.60 | **locks the zone** ("flammable gas") and **halts autonomous vehicles** there |
| from 2.0 % | red | +0.95 | as orange |

The latest reading of a zone counts until the next one. Its score equals its level's threshold, so methane alone reaches at least its own level, and the other signals add to it. A zone locked by a blast and by gas is released only when both have ended.

**Proximity alerts** (increment 25): the collision avoidance system reports `sensor.proximity` (`ProximityAlert`: truck, zone, metres) when a person is close to a truck, manned or autonomous. It sees people the crews' positions do not show, such as a surveyor on foot. Safety Risk scores a near miss +0.30 for 15 minutes, so a near miss alone makes its zone yellow, never a recommendation on its own. On an autonomous truck the exclusion zone controller halts that truck at once (rule X6, `fleet.halt` with its `truckId`, "proximity alert: person within 6 m"); a further alert extends the halt, and it is lifted 5 minutes after the latest alert (X5), unless the truck is also halted ahead. A manned truck is left to its driver. Once a truck's halt is lifted, Fleet Dispatch sends it on to its loading point (the envelope decides), as it does after a fail-safe stop. Scenario step:

```yaml
  - at: "T+27:00"
    event: sensor.proximity
    truck: truck-a
    zone: section-5-ramp
    metres: 6
```

Expected flow (`dotnet run --project src/Bahamut.Demo.Kernel -- methane-section-2`):

| Simulated time | Event | Exclusion zone controller | Safety Risk for `section-2` and the other agents |
| --- | --- | --- | --- |
| T−05:00 | crew-c (3 people) in section-2; `truck-a` (autonomous) heads for section-2 via the ramp | – | Score 0.20 · green |
| T+04:00 | Vibration on fan-2a rising | Envelope books Maintenance's window (increment 23) | Score 0.40 · **yellow**; maintenance books a window at the shift change (T+08:00) once Safety Risk has rated section-2 |
| T+05:00 | Methane 0.3 % | – | (below the TARP) |
| T+06:00 | Methane 0.6 % (yellow on its own) | – | Score 0.70 · **orange** → recommendation `TARP-GAS-001`: withdraw crew-c; fleet dispatch re-plans `truck-a` to section-4 (envelope approves) and advises truck-d's driver to load in section-4 instead of section-2 (followed at T+08:00; after its dump at T+44:00 it is advised to section-1) |
| T+06:00 | Presenter pause | | |
| T+08:00 | The safety officer **approves** (inbox gate live) | – | crew-c moves to section-1; score 0.50 · yellow; maintenance brings the window forward; shift planning places crew-c in section-1 and **flags** that nobody on shift is a fitter while fan-2a fails (increment 24) |
| T+10:00 | Methane 1.3 % | **section-2 locked** (flammable gas), **halt autonomous vehicles in section-2**; the envelope **withdraws** Maintenance's booking (E8, increment 34) | Score 0.80 · orange; no recommendation, nobody is left; maintenance hands the window at the shift change to a person (nobody decides it in the show) |
| T+10:00 | Presenter pause | | |
| T+14:00 | Methane 0.4 % | **section-2 released** (below 0.5 %) and its **halt lifted** (X5) | Score 0.20 · green |
| T+16:00 | Proximity alert: a person 4 m from the manned `truck-b` in section-1 | – (a driver decides) | section-1: score 0.50 · **yellow** (near miss and the people there) |
| T+27:00 | Proximity alert: a person 6 m from `truck-a` on the ramp | **halt `truck-a`** on the ramp (X6) | the ramp: score 0.30 · yellow |
| T+32:00 | – | `truck-a`'s **halt lifted**, no alert for 5 min (X5) | fleet dispatch sends `truck-a` on to section-4 (envelope approves); it arrives at T+35:00 and loads |
| T+39:00 | – | envelope approves truck-a's haul-cycle leg to the crusher | – (it dumps at T+1:02:00 to T+1:04:00, then its leg back is approved too) |

For the stage: `scripts/demo.sh prerun --scenario=methane-section-2` once (nine rationales), then `scripts/demo.sh start --scenario=methane-section-2`. The control room works as in the main scenario. Rehearsal and fallback video: `node scripts/stage-run.mjs --scenario=methane-section-2 [--record=file.mp4]` (about three and a half minutes with the default holds).
