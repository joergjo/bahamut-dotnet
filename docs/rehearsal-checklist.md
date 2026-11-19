# Rehearsal and show checklist

For the management cut (acts 2–5, about 10 minutes) on the MacBook. How the scripts work: decision 0010.

## The day before

- [ ] `git pull` on main, then `scripts/demo.sh start` once with network access: it builds, pulls nothing new, and shows whether the rationale cache is complete.
- [ ] `docker image ls nats` lists `nats:2.11` (the show starts NATS from it offline).
- [ ] If the cache check reports missing entries (after a scenario or prompt change): `scripts/demo.sh stop`, then `scripts/demo.sh prerun` (needs Ollama with `gemma4:26b`, about a minute), until it reports "Complete: 6 of 6".
- [ ] Reserve scenario for follow-up questions (decision 0011): `scripts/demo.sh check --scenario=methane-section-2` must report "Complete: 5 of 5"; if not, `scripts/demo.sh prerun --scenario=methane-section-2`.
- [ ] Reserve scenario rehearsal and video: `scripts/demo.sh stop`, `scripts/demo.sh start --scenario=methane-section-2`, then `node scripts/stage-run.mjs --scenario=methane-section-2 --record=$HOME/Movies/bahamut-methane-fallback.mp4` must end with "stage run passed (methane-section-2)". Watch it once.
- [ ] Back up the cache: `cp -R rationale-cache ~/bahamut-rationale-cache-$(date +%F)`. It is not in git.
- [ ] Rehearsal run: `node scripts/stage-run.mjs` must end with "stage run passed" (model texts in the log and under "Needs a person", no template text). Run it twice in a row: the second run must pass too.
- [ ] Fallback video: `node scripts/stage-run.mjs --record=$HOME/Movies/bahamut-fallback.mp4` (about three minutes, no narration). Watch it once. Re-record after any UI or scenario change.
- [ ] `scripts/demo.sh stop`.

## Before the show (15 minutes ahead)

- [ ] Docker Desktop running; Wi-Fi may be off.
- [ ] `scripts/demo.sh start --no-build --open`. It must say "demo ready" and "Complete: 6 of 6 rationales cached". A warning about the cache means the model's texts are missing: use the backup (`cp ~/bahamut-rationale-cache-*/* rationale-cache/`) and start again.
- [ ] One browser window with the control room (`/`, opened by `--open`), mirrored to the projector at 1920×1080, zoom 100 %. The page must not scroll; if it does, check the zoom.
- [ ] The header shows "READY" and a green bus dot. Do not press Start yet.
- [ ] Have the fallback video open in a player, paused at the start.

## During the show

1. **Start** in the header. Acts 0–2 play: blast, seismic events, Safety Risk at orange. Everything happens on this one page; no tab switching. The trucks drive down the decline, each event animates once on the map, and the line at the bottom of the map says which act is playing (from the script).
2. **Act 3 happens on its own** at T+12:00, before the pause: the envelope rejects the ramp route (red on the map, badge "E3 rejected"), fleet dispatch re-plans via section-1 ("approved"). Safety Risk's callout above section-4 shows the evidence it fused. Then the simulator pauses and the header and the map's caption show the act's note. `truck-a` turns back to the decline before it takes section-1: the simulator restarts a re-routed truck at its last node. Talk, then press **Continue** (or Space).
3. **Act 4: approve under "Needs a person" at the gate.** Wait until the header says the simulator waits for the safety officer (T+15:00) and the withdrawal item pulses at the top of the column. Approve only then. A decision made earlier (during the act 2 pause) carries the earlier time, so the withdrawal and everything after it differ from the rehearsed run and two rationales show template text (decision 0008).
4. **Act 5:** at T+20:30 press **Kill** on the fleet-dispatch chip in the agent strip (it pulses). The truck stops in manual dispatch.
5. After the end the simulated clock runs on for an hour (two minutes at ×1; the header says until when): about 20 s after the end section-3 unlocks on the map, about 45 s after it the HALT on section-4 disappears. That is intended (decision 0013).
6. Follow-up, if asked who moves the truck now: under "Needs a person", "Dispatch truck-a by hand" offers its routes. A route into section-4 is rejected by the envelope (E2, E3); section-2 via section-1 is approved. It does not change the rehearsed run. While the clock runs, the truck arrives in section-2 about 10 s later.
7. Follow-up, if asked "where is the AI?" or "how did they work together?": click an item under "Agent activity" (e.g. Fleet Dispatch's approved route). The map shows what it builds on: Safety Risk's callout, the earlier rejection, the zone and the sensor events. Violet is an agent's decision, the violet quotation is the model's text, the shield is the deterministic safety layer. Click again to clear.
8. To play again: press **Start** again (no reset needed after "finished"). Hosts start every run fresh.

## Follow-up questions: the methane scenario

To show gas after the main show: `scripts/demo.sh stop`, then `scripts/demo.sh start --no-build --scenario=methane-section-2`, reload the control room and press **Start**. Pauses at T+06:00 (Safety Risk recommends withdrawing crew-c at yellow methane plus a failing fan) and T+10:00 (methane over 1.0 %: the safety layer locks section-2 on its own); approve under "Needs a person" at the T+08:00 gate. Back to the main scenario: stop, then start without `--scenario`.

## When something goes wrong

- **A gate was skipped** ("Skip" pressed at a gate; Space never skips): nothing was decided, and the rest of the run follows the script without that decision. Press **Reset**, then **Start** and play again.
- **A wrong click** (rejected instead of approved, wrong agent killed): **Reset** (or R, then R again), then **Start**.
- **The bus dot turns red** or the page stops updating: reload the page. If it stays, `scripts/demo.sh status`.
- **A host crashed** (`scripts/demo.sh status` shows STOPPED; its log is in `.demo/logs/`): `scripts/demo.sh stop`, then `scripts/demo.sh start --no-build`, reload the control room, and press Start. A host started in the middle of a run misses that run's events, so always start the run again.
- **The web UI shows an old run** after a restart: it has no replay; press Start for a new run.
- **Anything else, or less than two minutes left:** switch to the fallback video.

## After the show

- [ ] `scripts/demo.sh stop` (add `--nats` to stop NATS too).
