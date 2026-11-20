# 0011 · Methane scenario

Status: accepted · Date: 2026-11-18 (increment 15)

## Context

Increment 15 adds a second script for follow-up questions ("what about gas?"). The plan asked for a gas payload, rules in Safety Risk and the exclusion zone controller, and TARP levels "as in the schema from the earlier design work". That schema is not in the repository or its history, so the user chose demo values proposed in the increment. The main scenario had to stay unchanged: same golden log, same rationale cache keys.

## Decision

- **Payload.** `GasReading(Sensor, Zone, Gas, Percent)` on the existing subject `bahamut.sensor.gas`, percent by volume. Only `Gas = "methane"` is evaluated; other gases are logged and ignored by every rule. Scenario step: `event: sensor.gas` with `sensor`, `zone`, `percent` and an optional `gas` (default methane).
- **Methane TARP (`MethaneTarp`, Contracts, demo values).** `TARP-GAS-001`: green below 0.5 %, yellow from 0.5 %, orange from 1.0 %, red from 2.0 %. One table, used by both the agent and the safety layer, so the two never disagree about a threshold. It lives in Contracts because the safety layer must not depend on agent code.
- **Safety Risk.** The latest methane reading of a zone stands until the next one (no time window: a reading is a current state, not an event that fades). It adds the weight of its own level to the fused score: yellow 0.30, orange 0.60, red 0.95, exactly the level thresholds, so methane alone reaches at least its own TARP level, and other signals can raise it (yellow methane with a failing fan and people present is orange). The recommendation names `TARP-GAS-001` whenever methane is at yellow or above. The template text says "Methane alone reaches TARP <level>" when methane on its own reaches the zone's level, else keeps the fusion sentence. The rubric knows the signal (`methane`, `gas`, `firedamp`). The prompt and the agent version are unchanged: either change would alter every recommendation's prompt hash or `inputHash` in the main scenario and invalidate its rationale cache.
- **Exclusion zone controller, rule X4.** A methane reading of 1.0 % or more (the TARP's orange level) locks its zone ("flammable gas") and halts autonomous vehicles there, once until released; a reading below 0.5 % (yellow) releases the lock. The gap between the two levels is hysteresis, so a reading hovering at the limit does not toggle the lock. Blast and gas locks are kept apart in the state (`LockedUntil`, `GasLocked`): a zone held by both is released only when both have ended, because every consumer treats `zone.lock` as a plain locked/unlocked flag. Like X2, it acts on sensor data alone, before and without any agent.
- **Scenario `methane-section-2`.** crew-c (3 people) works in section-2; autonomous truck-a heads there. The section's auxiliary fan starts failing (T+04:00), methane rises to 0.6 % (T+06:00): Safety Risk fuses yellow methane, the fan and the crew to orange and recommends withdrawal; fleet dispatch re-plans truck-a to section-4 via the ramp. The safety officer approves at T+08:00 (an inbox gate live); maintenance brings the fan's window forward and shift planning places crew-c in section-1. Methane reaches 1.3 % (T+10:00): X4 locks section-2 and halts autonomous vehicles there, with no agent involved; Safety Risk reports orange but recommends nothing, because nobody is left. At 0.4 % (T+14:00) the lock is released. Two presenter pauses, at T+06:00 and T+10:00. Its own golden log: `tests/golden/methane-section-2.jsonl`.
- **Stage tooling.** `scripts/demo.sh start|prerun|check --scenario=<name>` plays `scenarios/<name>.yaml` (default `seismic-after-blast`). Both scenarios share the rationale cache directory; their keys differ. `stage-run.mjs` takes the same `--scenario` (increment 17, see the implementation notes).

## Consequences

- The golden-log test and the YAML/code equivalence test run for every built-in scenario (`[Theory]` over the names); a new scenario needs a `BuiltInScenarios` entry, a YAML file, its golden file and an `InlineData` line.
- The methane scenario needs its own pre-run: `scripts/demo.sh prerun --scenario=methane-section-2` (five rationales: `safety-risk/v2`, `fleet-dispatch/v1`, `maintenance/v1` ×2, `shift-planning/v1`).
- Since increment 16, releasing the gas lock also lifts the X4 halt (rule X5, decision 0012); the methane golden log gained that line at T+14:00. Lifting resumes nothing by itself.
- On the map, a zone that is both locked and halted shows the lock ("LOCKED · flammable gas"), not "HALT" (increment 13b).
- Methane readings in the scenario are scripted values; there is no gas model that links ventilation and concentration.

## Implementation notes (increment 17)

- **Stage run per scenario.** `scripts/stage-run.mjs --scenario=<name>` (default `seismic-after-blast`) keeps the shared steps (start, the safety officer's gate, the closing rationale check, screenshots, recording) and one show function per scenario. The methane show waits for section-2 at orange on the map, continues at the T+06:00 pause, approves at the T+08:00 gate, waits for the "flammable gas" lock, continues at the T+10:00 pause and waits for the release. It expects at least five rationales from four prompts (the main scenario: six from four).
- **Scenario mismatch.** The script cannot ask the simulator which scenario it plays, so right after the start it looks for the scenario's first crew on the map (`crew-a` or `crew-c`) and fails with the `demo.sh start --scenario=…` hint when it is missing. That run is left in progress; the next stage run resets it.
- **Fallback video.** `--record` works unchanged for both: the methane video is about 200 s at 1920×1080 with the default 8 s holds.

## Implementation notes (increment 25)

- **Proximity alerts in the reserve scenario.** After the lock is released come two scripted alerts (decision 0003): at T+16:00 a person 4 m from the manned truck-b in section-1 (Safety Risk: near miss, section-1 yellow; the driver keeps control), at T+27:00 a person 6 m from truck-a on the ramp (X6 halts it at once, X5 lifts it at T+32:00, Fleet Dispatch sends it on to section-4). Each has a caption. The main scenario stays without them.
- **Safety Risk scores a near miss** +0.30 for 15 minutes (`NearMissWindow`), so a near miss alone reaches yellow and never a recommendation on its own; with people present or another signal it can reach orange (decided with the user). Its version is 0.3.0, which changes every recommendation's input hash: both scenarios need a prerun. The rationale rubric names the signal "near miss" ("near miss", "proximity", "collision").
- **Prerun plays the hour after the script.** The cache check derives its keys from a kernel run that includes the hour after the script (decision 0013), but `demo.sh prerun` used to stop the simulator with the script, so an output after the last step (truck-a's route at T+32:00) never got its rationale. The simulator's `--run-on` lets the clock run that hour (panel mode always does); prerun uses it and takes about three minutes.
- **Stage run.** The methane show waits for section-1's yellow, for "truck-a stopped at the ramp: a person close by" (screenshot `methane-proximity`) and for "truck-a may drive on (no alert for 5 min)"; it expects six rationales.
