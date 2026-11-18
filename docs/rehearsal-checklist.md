# Rehearsal and show checklist

For the management cut (acts 2–5, about 10 minutes) on the MacBook. How the scripts work: decision 0010.

## The day before

- [ ] `git pull` on main, then `scripts/demo.sh start` once with network access: it builds, pulls nothing new, and shows whether the rationale cache is complete.
- [ ] `docker image ls nats` lists `nats:2.11` (the show starts NATS from it offline).
- [ ] If the cache check reports missing entries (after a scenario or prompt change): `scripts/demo.sh stop`, then `scripts/demo.sh prerun` (needs Ollama with `gemma4:26b`, about a minute), until it reports "Complete: 6 of 6".
- [ ] Reserve scenario for follow-up questions (decision 0011): `scripts/demo.sh check --scenario=methane-section-2` must report "Complete: 5 of 5"; if not, `scripts/demo.sh prerun --scenario=methane-section-2`.
- [ ] Reserve scenario rehearsal and video: `scripts/demo.sh stop`, `scripts/demo.sh start --scenario=methane-section-2`, then `node scripts/stage-run.mjs --scenario=methane-section-2 --record=$HOME/Movies/bahamut-methane-fallback.mp4` must end with "stage run passed (methane-section-2)". Watch it once.
- [ ] Back up the cache: `cp -R rationale-cache ~/bahamut-rationale-cache-$(date +%F)`. It is not in git.
- [ ] Rehearsal run: `node scripts/stage-run.mjs` must end with "stage run passed" (model texts in the feed and inbox, no template text). Run it twice in a row: the second run must pass too.
- [ ] Fallback video: `node scripts/stage-run.mjs --record=$HOME/Movies/bahamut-fallback.mp4` (about three minutes, no narration). Watch it once. Re-record after any UI or scenario change.
- [ ] `scripts/demo.sh stop`.

## Before the show (15 minutes ahead)

- [ ] Docker Desktop running; Wi-Fi may be off.
- [ ] `scripts/demo.sh start --no-build --open`. It must say "demo ready" and "Complete: 6 of 6 rationales cached". A warning about the cache means the model's texts are missing: use the backup (`cp ~/bahamut-rationale-cache-*/* rationale-cache/`) and start again.
- [ ] Browser tabs: presenter panel (`/panel`), map (`/map`), inbox (`/inbox`), feed (`/`). Zoom so the map fits the projector.
- [ ] The panel shows "ready" and "Cloud link: Connected". Do not press Start yet.
- [ ] Have the fallback video open in a player, paused at the start.

## During the show

1. **Start** in the panel. Acts 0–2 play: blast, seismic events, Safety Risk at orange.
2. **Act 3 happens on its own** at T+12:00, before the pause: the envelope rejects the ramp route (red on the map), fleet dispatch re-plans via section-1. Then the simulator pauses. Talk, then press **Continue**.
3. **Act 4: approve in the inbox at the gate.** Wait until the inbox badge lights up and the banner says the simulator waits for the safety officer (T+15:00). Approve only then. A decision made earlier (during the act 2 pause) carries the earlier time, so the withdrawal and everything after it differ from the rehearsed run and two rationales show template text (decision 0008).
4. **Act 5:** at T+20:00 press **Disconnect** (highlighted), then at T+20:30 **Kill** for fleet dispatch (highlighted). The truck stops in manual dispatch.
5. After the end the simulated clock runs on for an hour (two minutes at ×1; the panel says until when): about 20 s after the end section-3 unlocks on the map, about 45 s after it the HALT on section-4 disappears. That is intended (decision 0013).
6. Follow-up, if asked who moves the truck now: in the inbox, "Dispatch truck-a by hand" offers its routes. A route into section-4 is rejected by the envelope (E2, E3); section-2 via section-1 is approved. It does not change the rehearsed run. While the clock runs, the truck arrives in section-2 about 10 s later.
7. To play again: press **Start** again (no reset needed after "finished"). Hosts start every run fresh.

## Follow-up questions: the methane scenario

To show gas after the main show: `scripts/demo.sh stop`, then `scripts/demo.sh start --no-build --scenario=methane-section-2`, reload the browser tabs and press **Start**. Pauses at T+06:00 (Safety Risk recommends withdrawing crew-c at yellow methane plus a failing fan) and T+10:00 (methane over 1.0 %: the safety layer locks section-2 on its own); approve in the inbox at the T+08:00 gate. Back to the main scenario: stop, then start without `--scenario`.

## When something goes wrong

- **A gate was skipped** (Continue pressed at a gate, or "Skip"): nothing was decided, and the rest of the run follows the script without that decision. Press **Reset**, then **Start** and play again.
- **A wrong click** (rejected instead of approved, wrong agent killed): **Reset**, then **Start**.
- **A page shows "Bus not connected"** or stops updating: reload the page. If it stays, `scripts/demo.sh status`.
- **A host crashed** (`scripts/demo.sh status` shows STOPPED; its log is in `.demo/logs/`): `scripts/demo.sh stop`, then `scripts/demo.sh start --no-build`, reload the browser tabs, and press Start. A host started in the middle of a run misses that run's events, so always start the run again.
- **The web UI shows an old run** after a restart: it has no replay; press Start for a new run.
- **Anything else, or less than two minutes left:** switch to the fallback video.

## After the show

- [ ] `scripts/demo.sh stop` (add `--nats` to stop NATS too).
