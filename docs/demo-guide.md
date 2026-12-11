# Demo guide

How to set up, run and present the Bahamut demo: the management cut of the main scenario `seismic-after-blast` (acts 2–6, about 11 minutes). This guide sums up four documents. Go to them for the details:

- [Stage operation](stage-operation.md): `scripts/demo.sh` and `scripts/stage-run.mjs`
- [Control room](control-room.md): the web UI
- [Rehearsal and show checklist](rehearsal-checklist.md): rehearsal, show, Q&A, troubleshooting
- [Storyboard](storyboard.md): the story, the acts and the talk track

## 1. What you need

- The presenter's Mac with Docker Desktop (NATS runs from the `nats:2.11` image), the .NET SDK and bash.
- Ollama with `gemma4:26b`, or Foundry Local with `--provider=foundry-local` on every `scripts/demo.sh` command (`prerun` downloads `gemma-4-e2b-it`, about 7 GB). You need the model only to fill the rationale cache and to answer typed Q&A questions live. With a complete cache, the show runs offline.
- Node, for `scripts/stage-run.mjs` (automated rehearsal and fallback video).

## 2. Starting and stopping

| Command | What it does |
| --- | --- |
| `scripts/demo.sh start [--no-build] [--no-llm] [--open] [--scenario=name]` | Starts NATS if needed and builds. Checks the rationale cache, then starts the safety host, the four agents, the web UI on :5080 and the simulator in panel mode. Takes about 8 s from cold. |
| `scripts/demo.sh prerun [--scenario=name]` | Fills the rationale cache with the model (about three minutes), then checks it. |
| `scripts/demo.sh check [--scenario=name]` | Checks the cache only. |
| `scripts/demo.sh status` | Shows which processes run, whether NATS and the web UI answer, and whether the model is available. |
| `scripts/demo.sh stop [--nats]` | Stops the demo processes; add `--nats` to stop NATS as well. |

- Default scenario: `seismic-after-blast`. Reserve scenario for questions about gas: `--scenario=methane-section-2`.
- `start` refuses to run while other `Bahamut.*` processes run or port 5080 is taken. Logs are in `.demo/logs/`.
- If `start` reports "NATS runs without the bus permissions", or NATS predates the current `deploy/nats/nats.conf`: run `scripts/demo.sh stop --nats`, then `start` again. The stream data is kept.

## 3. The control room

Everything happens on one page, **http://localhost:5080**. Use one browser window mirrored to the projector at 1920×1080 and zoom 100 %. The page must not scroll.

**Sign in.** Pick a person; there is no password:

| Person | Role | May |
| --- | --- | --- |
| Thandi Mokoena | Safety officer | Decide what agents recommend, stop work, evacuate, cancel a booking. Sign in as her for the show: the gates are hers. |
| Pieter Botha | Controller | Dispatch trucks by hand, switch autonomy and all agents off or on |
| Lerato Khumalo | Presenter | Run the show; decides nothing for the mine |

Controls outside your role stay visible but disabled. **Switch** in the header changes the person.

**Layout:**

- **Header:** simulated time, simulator state, one caption line, the presenter's controls (Start, Continue, Show summary, Reset, speed ×1/×2/×4) and the bus dot (green: connected).
- **Agent strip:** one chip per agent saying what it did last. A chip lights up briefly when one of its outputs appears. After three rejected route proposals in a row it turns orange. Each chip has a switch; only the one a gate expects pulses (red to switch off, green to switch on).
- **Map** (about 70 % of the width): zones in their risk colour, locks hatched, halts marked, trucks (◆ autonomous, ● manned, manned ones subdued), crews, the fitter's figure, proposed routes with the safety layer's verdict, and agent callouts. The act caption sits at the bottom edge. The **KPI strip** at the top right compares the run with the radio baseline (demo values).
- **Needs a person:** open items only a person may decide, as short cards. The item the simulator waits for comes first with a "now" tag; the button the script expects pulses.
- **Agent activity:** one plain line per output, newest first. Click a line to select it: the map then shows its evidence chain.

**Who did what** is shown the same way everywhere: an agent in violet (hexagon), the model's text as a violet quotation in serif italic, the safety layer neutral with a shield, a person in teal with their role, the world subdued.

**Keyboard:** Space continues at a pause and never skips a gate. R asks to reset, R again resets, Escape cancels. F shows or hides the summary.

**Show mode and Q&A mode.** During the acts the page offers only what the current act needs. **Show summary** switches every viewer to Q&A mode, which adds the site-wide switches, zone commands, every agent's switch, dispatch by hand, Ask, Cancel booking and the incident report. Start or Reset returns to show mode.

`/log` lists every bus event with technical detail, for follow-up questions only. `/map`, `/inbox` and `/panel` still work as fallbacks; the show does not use them.

## 4. The day before

1. `git pull` on main, then `scripts/demo.sh start` once with network access.
2. `docker image ls nats` lists `nats:2.11`.
3. The cache must report "Complete: 19 of 19 rationales and 70 of 70 preset answers cached". If not, run `scripts/demo.sh stop`, then `scripts/demo.sh prerun`. An answer marked "NOT GROUNDED" shows template text, so pick another preset for the show.
4. Reserve scenario: `scripts/demo.sh check --scenario=methane-section-2` must report 9 of 9 rationales and 61 of 61 answers; if not, run `prerun --scenario=methane-section-2`.
5. Back up the cache (it is not in git): `cp -R rationale-cache ~/bahamut-rationale-cache-$(date +%F)`.
6. Rehearse: `node scripts/stage-run.mjs` must end with "stage run passed". Run it twice; the second run must pass too.
7. Record the fallback video: `node scripts/stage-run.mjs --record=$HOME/Movies/bahamut-fallback.mp4` (about three minutes) and watch it once. Do the same for the reserve scenario with `--scenario=methane-section-2`. Re-record after any UI or scenario change.
8. Read the cached Ask answers once, and ask one typed question so the model is warm.
9. `scripts/demo.sh stop`.

## 5. Fifteen minutes before the show

1. Docker Desktop is running; Wi-Fi may be off.
2. `scripts/demo.sh start --no-build --open` says "demo ready" and reports the cache complete. If the cache is incomplete, restore the backup (`cp ~/bahamut-rationale-cache-*/* rationale-cache/`) and start again.
3. Mirror the control room to the projector, check the zoom, sign in as **Thandi Mokoena**. The header shows "READY" and a green bus dot. Do not press Start yet.
4. Open the fallback video in a player, paused at the start.

## 6. The show

The guiding question: **"Is it safe to keep crew-a working in section-4?"** Each act has one key sentence (shown as the map caption), one visible consequence and at most one action by the presenter.

| Act | Simulated time | Key sentence | What you do |
| --- | --- | --- | --- |
| Prologue | T−05:00 | Shift start: crew-a works in section-4, crew-b in section-1. | Press **Start**; introduce the question and the cast. |
| 1 · Routine | T+00:00 | Safety reflexes need no AI. | Nothing: the blast locks section-3 at once and section-4 turns yellow. |
| 2 · Weak signals | T+11:30–12:00, pause | No single sensor raises an alarm. The agent sees the pattern. | Explain the fusion while the chain appears step by step, then press **Continue**. |
| 3 · Machines and people | T+12:00, same pause | An agent may move trucks, within the guard rails. Only a person moves people. | Watch the routes get rejected, then press **Continue** again. |
| 4 · People decide | T+15:00 and T+16:00, two gates | The agents bring the information. The person makes the better decision. | **Approve** the withdrawal, then **Reject** the repair. |
| 5 · An agent goes wrong | T+20:00–20:30, gate | When an agent goes wrong, the guard rails hold and a person switches it off. | **Switch off** Fleet Dispatch. |
| 6 · Back to production | T+30:00–30:30, gate | Once the danger has passed, the agents bring production back, within the same guard rails. | **Switch on** Fleet Dispatch. |
| End card | from T+33:00 | The six key sentences | Press **Show summary** (or F) after the talk track. |

**Act by act:**

1. **Start.** The prologue and act 1 play: the blast in section-3, the lock hatching in, section-4 turning yellow.
2. **Act 2 pause.** fan-4b vibrates, and Maintenance books its service at the shift change by itself: one activity line and a callout, no card. Then a small seismic event halts autonomous trucks in section-4. Safety Risk combines blast, fan and seismic event into orange and recommends withdrawing crew-a. The reveal stops there. Explain the fusion, then press **Continue**.
3. **Act 3.** That first Continue reveals Fleet Dispatch's routes for truck-a. The safety layer rejects all three: next to an orange zone, into a zone with people, through a locked zone. truck-a waits safely at the decline, and its card has no buttons. Press **Continue** again to let the simulation run on.
4. **Act 4, gate 1 (T+15:00).** Wait until the header says the simulator waits for the safety officer and the withdrawal card pulses. Only then **Approve**: an earlier click carries an earlier time and the run diverges from the rehearsal. crew-a walks to section-1. Shift Planning flags the fitter ("⚠ 10 h 35 min"), and Maintenance proposes repairing fan-4b now, with a dashed line to the same fitter.
5. **Act 4, gate 2 (T+16:00).** Point at the two person chips and the figure. Talk track: *"Two agents, one fitter. Neither agent sees the conflict on its own; the person sees it."* **Reject** the repair. The booking from act 2 stands.
6. **Act 5.** A wrong survey report says section-3 is cleared. The safety layer ignores it. Fleet Dispatch trusts it and sends truck-c, and every route is rejected ("runs through locked section-3"). Its chip turns orange. At T+20:30 press **Switch off** on the Fleet Dispatch chip (the only red, pulsing switch).
7. **Act 6.** At T+27:00 section-4 turns yellow on its own as old evidence ages out. At T+30:00 the safety layer opens section-3 by its own rule. At T+30:30 press **Switch on** on Fleet Dispatch (green, pulsing). Both trucks go back to work. truck-c's route through halted section-4 is still rejected, and the autonomy tile turns green.
8. **End card.** "Show summary" pulses from T+33:00. Press it when you are done talking; click the card to see the map again. The clock runs on for a simulated hour behind it (about two minutes at ×1). That is intended.
9. To play again, press **Start**; no restart is needed.

## 7. Q&A after Show summary

Show summary switches to Q&A mode. Controls of the controller (Autonomy off, All agents off, dispatch by hand) need **Pieter Botha**: press **Switch**, pick him, and switch back to Thandi Mokoena for zone commands and Cancel booking.

| Question | What to show |
| --- | --- |
| Where is the AI? | Select "Rejected the maintenance work" (or Safety Risk's orange) and press the preset question. The local model answers from that entry's evidence only, labelled "model text". Then type the audience's question and press **Ask**. If the label says "template", the guard rail is working. |
| Can a person move the truck? | Switch Fleet Dispatch off, then dispatch truck-a by hand from its card. Blocked routes are greyed with the reason; the safety layer still judges the person's route. |
| What if the risk agent fails? | With Fleet Dispatch off, switch Safety Risk off: every route reads "cannot be checked". Switch it on and wait one clock tick. |
| Can you switch everything off? | **All agents off** (controller), then **All agents on**. **Autonomy off/on** works the same way for the trucks. |
| Who decides to stop work? | Click section-2, **Stop work**, **Confirm**; later **Resume work**. **Evacuate** moves the crews to their muster zone. |
| Does the agent decide maintenance on its own? | Select Maintenance's booking from act 2 and press **Cancel booking**. The fan tile shows what that costs. Press Reset before the next run. |
| Who decided, and can you prove it? | Select "Approved the withdrawal" and open **Incident report**: it is read from the JetStream record and printable. |
| Did the live system follow the rules? | After the clock stops, run `dotnet run --project src/Bahamut.Demo.Kernel -- --replay`. |
| What about worker data? | Switch to Pieter Botha: the fitter's hours read "over 10 h". Details are in [governance.md](governance.md). |
| What is the business case? | The KPI strip: each tile shows "with agents / radio baseline" (demo values). Hover a tile for what it counts. |
| How did the agents work together? | Click any activity line: the map shows what it builds on. |
| What about gas? | `scripts/demo.sh stop`, then `scripts/demo.sh start --no-build --scenario=methane-section-2`. Reload and press Start; approve at the T+08:00 gate. |

## 8. When something goes wrong

| Problem | Fix |
| --- | --- |
| A gate was skipped, or a wrong click | **Reset** (R, R), then **Start**. |
| The bus dot turns red, or the page stops updating | Reload the page. If that does not help, run `scripts/demo.sh status`. |
| A host crashed (`status` shows STOPPED) | `scripts/demo.sh stop`, then `scripts/demo.sh start --no-build`, reload and press Start. |
| The page shows an old run | Press Start; the UI has no replay. |
| Anything else, or less than two minutes left | Switch to the fallback video. |

After the show: `scripts/demo.sh stop` (add `--nats` to stop NATS too).
