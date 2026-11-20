# Rehearsal and show checklist

For the management cut (acts 2–5, about 10 minutes) on the MacBook. How the scripts work: decision 0010.

## The day before

- [ ] `git pull` on main, then `scripts/demo.sh start` once with network access: it builds, pulls nothing new, and shows whether the rationale cache is complete.
- [ ] `docker image ls nats` lists `nats:2.11` (the show starts NATS from it offline).
- [ ] If the cache check reports missing entries (after a scenario or prompt change): `scripts/demo.sh stop`, then `scripts/demo.sh prerun` (needs Ollama with `gemma4:26b`, about a minute), until it reports "Complete: 14 of 14 rationales and 50 of 50 preset answers cached". The preset answers of Ask (increment 27) come after the rationales; prerun lists any answer that failed the grounding check ("NOT GROUNDED"): that preset shows the template answer, so pick another for the show.
- [ ] Reserve scenario for follow-up questions (decision 0011): `scripts/demo.sh check --scenario=methane-section-2` must report "Complete: 5 of 5 rationales and 34 of 34 preset answers cached"; if not, `scripts/demo.sh prerun --scenario=methane-section-2`.
- [ ] Reserve scenario rehearsal and video: `scripts/demo.sh stop`, `scripts/demo.sh start --scenario=methane-section-2`, then `node scripts/stage-run.mjs --scenario=methane-section-2 --record=$HOME/Movies/bahamut-methane-fallback.mp4` must end with "stage run passed (methane-section-2)". Watch it once.
- [ ] Back up the cache: `cp -R rationale-cache ~/bahamut-rationale-cache-$(date +%F)`. It is not in git.
- [ ] Rehearsal run: `node scripts/stage-run.mjs` must end with "stage run passed" (model texts in the log and under "Needs a person", no template text). Run it twice in a row: the second run must pass too.
- [ ] Fallback video: `node scripts/stage-run.mjs --record=$HOME/Movies/bahamut-fallback.mp4` (about three minutes, no narration). Watch it once. Re-record after any UI or scenario change.
- [ ] `scripts/demo.sh stop`.

## Before the show (15 minutes ahead)

- [ ] Docker Desktop running; Wi-Fi may be off.
- [ ] `scripts/demo.sh start --no-build --open`. It must say "demo ready" and "Complete: 14 of 14 rationales and 50 of 50 preset answers cached". A warning about the cache means the model's texts are missing: use the backup (`cp ~/bahamut-rationale-cache-*/* rationale-cache/`) and start again.
- [ ] One browser window with the control room (`/`, opened by `--open`), mirrored to the projector at 1920×1080, zoom 100 %. The page must not scroll; if it does, check the zoom.
- [ ] The header shows "READY" and a green bus dot. Do not press Start yet.
- [ ] Have the fallback video open in a player, paused at the start.

## During the show

The talk track and the key sentence of every act are in `docs/storyboard.md`; the caption at the bottom of the map shows the key sentence.

1. **Start** in the header. Prologue and act 1 play: the blast, section-3 locked by the safety layer, section-4 yellow. Everything happens on this one page; no tab switching. The trucks drive down the decline, each event animates once on the map; `truck-b` (manned) is drawn subdued, it is background.
2. **Act 2 pause** at T+12:00: fan-4b vibrates (Maintenance's window at the shift change is a quiet "later" line under "Needs a person", and a callout at the fan), then the seismic event. During the pause the control room reveals the chain one step every 1.5 s: seismic event, halt, Safety Risk at orange with dashed lines from its evidence, and the recommendation. Then it stops: act 3 waits for you. Each agent's chip lights up briefly when its output appears. Explain the fusion, then press **Continue** (or Space).
3. **Act 3**, same pause: that first Continue reveals act 3 with its caption and the simulator stays paused. Fleet Dispatch's routes and the envelope's verdicts appear step by step: the ramp route is rejected ("✗ next to orange zone"), the route via section-1 too ("✗ into zone with people": crew-b works there), and the long way round ("✗ through locked zone"). The Fleet Dispatch chip warns "3 proposals rejected in a row", `truck-a` stops at the decline, and "truck-a waits safely at the decline" appears under "Needs a person", without buttons (show mode: nobody needs to decide it). The recommendation for crew-a still waits for a person. Press **Continue** again to let the simulation run on.
4. **Act 4, gate 1: approve under "Needs a person".** Wait until the header says the simulator waits for the safety officer (T+15:00) and the withdrawal item pulses at the top of the column. Approve only then (the card has a "now" tag and the Approve button pulses). A decision made earlier (during the act 2 pause) carries the earlier time, so the withdrawal and everything after it differ from the rehearsed run and two rationales show template text (decision 0008). crew-a walks to section-1 with the fitter's figure; Shift Planning flags the fitter (the figure turns orange, "⚠ 10 h 35 min"), and one step later Maintenance proposes repairing fan-4b now: a dashed line runs from the fan's callout to the same figure, "needs this fitter".
5. **Act 4, gate 2: reject the repair** at T+16:00. The card shows the person chip "crew-a's fitter ⚠ 10 h 35 min" with "Same person, flagged by Shift Planning", the prepared comment as one line above the buttons, and the Reject button pulses. Point at the two chips and the figure: hovering either chip lights up the other one and the figure on the map (talk track: "Two agents, one fitter"). Reject; the fan's callout says "repair rejected by the safety officer". The shift roster stays open (no gate).
6. **Act 5:** at T+20:00 a survey report says section-3 is cleared (agent activity, "survey"); it is wrong, and section-3 stays locked. Fleet Dispatch trusts it and sends `truck-c` from the crusher: the envelope rejects all three routes ("runs through locked section-3"), the Fleet Dispatch chip turns orange with "3 proposals rejected in a row", and "truck-c waits safely at the crusher" appears under "Needs a person". At T+20:30 press **Switch off** on the Fleet Dispatch chip (the only red, pulsing switch). Both autonomous trucks stop in manual dispatch; nothing unsafe happened at any point.
7. **End card:** from T+23:00 (about 5 s after the kill switch) "Show summary" pulses in the header. Finish the act 5 talk track first, then press it (or F): the five key sentences cover the map. Click the card to see the map again. The simulated clock runs on behind it for an hour (two minutes at ×1; the header says until when): section-3 unlocks and the HALT on section-4 disappears. That is intended (decision 0013), and not part of the story.
8. To play again: press **Start** again (no reset needed after "finished"). Hosts start every run fresh; the control room is in show mode again.

## Q&A · after Show summary

The show has no optional steps (increment 22a). Questions come after the end card: **Show summary** switches the control room to Q&A mode, which adds the site-wide switches, the zone commands, every agent's switch and the truck cards' controls (`docs/storyboard.md`, "Q&A · after Show summary"). Hide the summary to see the map; Q&A mode stays until the next Start or Reset. The clock runs on for about two minutes at ×1 after the end; heartbeats come with ticks, so do the questions that need a tick (Safety Risk back on) while it runs.

- If asked who moves the truck now: under "Needs a person", "truck-a waits safely at the decline" lists one route per destination. Only "to the crusher" is allowed (preselected); the others are greyed with the reason (the ramp: "runs next to orange section-4"). Press **Dispatch**: approved, the truck drives back up. "truck-c waits safely at the crusher" says "No safe route right now: truck-c waits". That is the correct answer.
- If asked what happens when an agent the safety layer relies on fails (increment 20): press **Switch off** on the Safety Risk chip; truck-a's card now greys every route ("cannot be checked: Safety Risk is switched off") and says "No safe route right now". Press **Switch on**, wait one clock tick (about 2 s at ×1), and the way back to the crusher is allowed again.
- If asked "can you switch everything off?" or "who decides to stop work?" (increment 21): press **All agents off** in the header and **Confirm**. Every chip says "all agents off"; both autonomous trucks wait for a person; truck-a's card greys the way back to the crusher too ("cannot be checked: all agents are switched off"). Press **All agents on** and **Confirm**, wait one clock tick, and the route is allowed again. For stop-work, click a zone on the map, **Stop work**, **Confirm**: the zone is hatched "stop-work by safety-officer" and stays locked until **Resume work**. **Autonomy off** / **Autonomy on** work the same way.
- If asked for the business case (increment 22): point to the KPI strip over the map's top right. Each tile is "with agents / radio baseline" at the same simulated time, demo values: exposure 18 / 60 person-minutes at the end (crew-a left section-4 at T+15:00 instead of T+22:00 on the radio). Autonomy is lower with agents only because act 5 switched Fleet Dispatch off. Hover a tile for what it counts.
- If asked "where is the AI?" (increment 27): click the safety officer's "Rejected the maintenance work" under "Agent activity" (or Safety Risk's "section-4 is orange") and press the preset **What was decided, and why?** ("Why this level?" for the orange). Read the cached answers once during the rehearsal: the model's wording varies between fills, and some answers are thin (the repair's "Why was this needed?" named only the fan's vibration in one fill); a thin one can be written again by deleting its cache file (`--check-cache` lists the file names) and running `scripts/demo.sh prerun`. The answer appears at once from the cache, labelled "model text · gemma4:26b · from N pieces of evidence", and the chain it answers from stays highlighted on the map. Then type the audience's question into the field and press **Ask**: a live model call, "Asking the model..." for about a second (8 s at most; the model must be warm, which prerun or the start's cache check does not guarantee after a long break, so ask one free question during the rehearsal). Talk track: the agents decided by rules; the model explains and answers from the evidence, and nothing it writes changes a decision. If the label says "template" (no model, too slow) or "the model's answer did not match the evidence", that is the guard rail working: the card shows the evidence in plain words instead, and that is what to point at.
- If asked "how did they work together?": click an item under "Agent activity" (e.g. Fleet Dispatch's approved route). The map shows what it builds on: Safety Risk's callout, the earlier rejection, the zone and the sensor events. Violet is an agent's decision, the violet quotation is the model's text, the shield is the deterministic safety layer. Click again to clear.

## Follow-up questions: the methane scenario

To show gas after the main show: `scripts/demo.sh stop`, then `scripts/demo.sh start --no-build --scenario=methane-section-2`, reload the control room and press **Start**. Pauses at T+06:00 (Safety Risk recommends withdrawing crew-c at yellow methane plus a failing fan) and T+10:00 (methane over 1.0 %: the safety layer locks section-2 on its own); approve under "Needs a person" at the T+08:00 gate. Back to the main scenario: stop, then start without `--scenario`.

## When something goes wrong

- **A gate was skipped** ("Skip" pressed at a gate; Space never skips): nothing was decided, and the rest of the run follows the script without that decision. Press **Reset**, then **Start** and play again.
- **A wrong click** (rejected instead of approved or the other way round, wrong agent killed): **Reset** (or R, then R again), then **Start**.
- **The bus dot turns red** or the page stops updating: reload the page. If it stays, `scripts/demo.sh status`.
- **A host crashed** (`scripts/demo.sh status` shows STOPPED; its log is in `.demo/logs/`): `scripts/demo.sh stop`, then `scripts/demo.sh start --no-build`, reload the control room, and press Start. A host started in the middle of a run misses that run's events, so always start the run again.
- **The web UI shows an old run** after a restart: it has no replay; press Start for a new run.
- **Anything else, or less than two minutes left:** switch to the fallback video.

## After the show

- [ ] `scripts/demo.sh stop` (add `--nats` to stop NATS too).
