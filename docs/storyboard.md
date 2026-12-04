# Bahamut storyboard

As of: 2026-11-21 · Main scenario `seismic-after-blast`, management cut (about 11 minutes; act 6 since increment 37)

This is the story the demo tells, from the audience's seat. The README explains the mechanics; this file is the reference for scenario captions, inbox texts, the stage run and the talk track. When the scenario changes, this file changes first.

## Why a storyboard

A review on 2026-11-19 (after increment 18d) found the flow confusing, although every part worked:

- Several things happened with no visible consequence: two maintenance proposals and a shift roster that were only logged, a halt in a zone without trucks, a manned truck without a role, and a lock and halt lifted in the hour after the script.
- Acts 2 and 3 fell on the same simulated second (T+12:00), so the agent chain was over before the presenter could say anything.
- The audience could catch contradictions: a truck re-routed through the zone where both crews end up, and a maintenance agent asking to send the fitter who would exceed the 10-hour limit into an orange zone.
- Act 5's kill switch had no motive.

## The guiding question

**"Is it safe to keep crew-a working in section-4?"**

Each act answers part of it and has one key sentence, one visible consequence and at most one action by the presenter. The captions on the map are the key sentences (shortened where needed).

## Cast

| Who | Role in the story | Colour on screen (18c) |
| --- | --- | --- |
| Safety layer (exclusion zone controller, safety envelope) | Reflexes and guard rails: fixed rules, no AI, can only restrict | Neutral, shield |
| Safety Risk agent | Connects weak signals into one risk picture | Agent |
| Fleet Dispatch agent | Moves autonomous trucks out of harm's way, within the guard rails | Agent |
| Shift Planning agent | Re-rosters people, watches fatigue | Agent |
| Maintenance agent | Keeps equipment running; sees the fan as a maintenance job | Agent |
| Safety officer | Decides everything about people | Person |
| Controller | Dispatches trucks by hand when no agent may | Person |
| crew-a (6, section-4), crew-b (4, section-1) | The people the story is about | World |
| truck-a (autonomous) | The machine the agents may move; back to work in act 6 | World |
| truck-c (autonomous) | Waits at the crusher to load in section-3 after the blast; act 5's agent mistake is about it; loads there in act 6 once the safety layer has opened it | World |
| Survey report | Act 5's bad data: says section-3 is cleared when it is not | World |
| truck-b (manned) | Background: normal production going on, visibly: it loads in section-1, hauls to the crusher and comes back (increment 26a); no beat of its own, drawn quietly (every manned truck is drawn subdued) | World, subdued |
| truck-d (manned) | Background: loads in section-3 until the blast locks it; Fleet Dispatch advises its driver to load in section-2 (one activity line at T+00:00, increment 26b); no beat of its own | World, subdued |

## Acts

### Prologue · T−05:00

- **Caption:** "Shift start: crew-a works in section-4, crew-b in section-1."
- **Talk track:** introduce the guiding question and the cast; point at the agent strip and the safety layer.

### Act 1 · Routine · T+00:00

- **Key sentence:** "Safety reflexes need no AI."
- **The audience sees:** the blast in section-3, and the lock hatching in at once. Section-4 turns yellow (a blast next door).
- **Mechanics:** rule X1 (exclusion zone controller); Safety Risk's score rises to yellow.

### Act 2 · Weak signals · T+11:30 to T+12:00, pause

- **Key sentence:** "No single sensor raises an alarm. The agent sees the pattern."
- **The audience sees:**
  1. fan-4b vibrates. The Maintenance agent books the job itself: "Booked: service fan-4b at the shift change" (increment 23, decided with the user 2026-11-20). The safety layer checks the booking like a route (section-4 is yellow, not locked, and nobody is rostered there during the window) and lets it pass. A quiet callout at the fan, "booked for the shift change" with its times, and one activity line; no card, because nothing needs a person. This is an agent acting on its own (L3), within guard rails, on a routine job.
  2. A small seismic event near section-4 (M1.8). The safety layer reacts by reflex: section-4 is closed to autonomous trucks.
  3. Safety Risk combines blast, fan and seismic event: section-4 turns orange, with dashed lines from the three pieces of evidence. Recommendation: withdraw crew-a. It waits for a person.
- **Mechanics (increment 23):** Maintenance proposes the shift-change window as an autonomous booking; the safety envelope judges it with maintenance rules (no booking into a locked zone or one at orange or above, none while people are rostered or present there during the window) and publishes the booking. The booking is quiet: no caption and no talk track of its own; the act is about fusion.
- **Presenter:** the simulator pauses. Explain the fusion while the chain is shown step by step (one step every 1.5 s, increment 18e). The reveal stops after the recommendation; act 3's routes and verdicts share the time but wait for the presenter (increment 18g).

### Act 3 · Machines and people · T+12:00, same pause

- **Key sentence:** "An agent may move trucks, within the guard rails. Only a person moves people."
- **The audience sees:** Fleet Dispatch tries to send truck-a around section-4. The safety envelope rejects each route (red, with the rule at the route). The agent hands the truck to a person, and truck-a waits safely at the decline. The recommendation for crew-a is still waiting for the safety officer.
- **Mechanics (increment 19):** E3 (ramp next to an orange zone), E7 (section-1 has people), E1/E2/E3/E7 on the long way round (locked section-3, orange section-4 with crew-a); "Manual dispatch" at T+12:00, its "Needs a person" card revealed with the rest of act 3. truck-a waits at the decline; from 22a it has one card, "truck-a waits safely at the decline", with no decision to make during the show (dispatch by hand is a Q&A control). Start plans are not judged (decided with the user, 2026-11-19): truck-a heads towards crew-a from the start and is re-planned before it arrives.
- **Presenter:** the first Continue in the pause reveals act 3 (its caption, routes and verdicts, step by step); the next Continue lets the simulation run on. Every press shows something new (decided with the user, 2026-11-19; increment 18g). Mechanics: act 3's caption is a chapter of the pause (a caption step with `holds`), so the control room holds dispatch's routes, the verdicts and the truck's moves until that first Continue.

### Act 4 · People decide, agents follow up · T+15:00 and T+16:00, two gates

- **Key sentence:** "The agents bring the information. The person makes the better decision."
- **The audience sees:**
  1. **Gate 1 (T+15:00):** the safety officer approves the withdrawal in "Needs a person". crew-a walks to section-1.
  2. Two agents follow up on the same decision. The control room reveals them one after the other, so the audience sees the second agent run into the first one's finding (increment 22c, decided with the user 2026-11-20):
     - Shift Planning re-rosters crew-a for the rest of the shift and flags the fitter: he would work 10 h 35 min. On the map, crew-a's fitter is a small figure at the crew's badge (now in section-1); it gets a warning mark with "10 h 35 min".
     - Maintenance sees that section-4 is now empty and proposes repairing fan-4b now. The job needs a fitter: the callout at fan-4b draws a dashed line to that same figure, "needs this fitter". Two agents point at one person.
     - Both cards under "Needs a person" carry the same person chip ("crew-a's fitter ⚠ 10 h 35 min"); the maintenance card adds "Same person, flagged by Shift Planning". Hovering or selecting either chip highlights the other one and the figure on the map.
  3. **Gate 2 (T+16:00):** the safety officer rejects the repair: section-4 is orange, and the only fitter would exceed the 10-hour limit. The fan callout shows "repair rejected by the safety officer". The window Maintenance booked in act 2 stands (increment 23): the fan is still serviced at the shift change, when nobody works there. Repairing it now, in an orange zone, needed a person, because re-entry into an orange zone is never an agent's call.
- **Talk track at gate 2:** "Two agents, one fitter. Neither agent sees the conflict on its own; the person sees it, because both point at the same man."
- **Presenter:** approve at gate 1, reject at gate 2. At each gate the button the script expects pulses, and at gate 2 the comment field already holds the prepared comment (from the scripted step, via `sim.status`).

### Act 5 · An agent goes wrong · T+20:00 to T+20:30, gate

Decided with the user, 2026-11-19 (increment 18g): the kill switch needs a reason the audience can see, so act 5 shows an agent acting on bad data.

- **Key sentence:** "When an agent goes wrong, the guard rails hold and a person switches it off."
- **The audience sees:**
  1. **T+20:00:** a survey report arrives: "section-3 cleared for re-entry". It is wrong: the blast's re-entry window runs until T+30:00. The safety layer ignores it, and section-3 stays locked ("locked until T+30:00 after the blast"). Only its own rules or a person lift a lock.
  2. Fleet Dispatch trusts the report and sends truck-c, which has been waiting at the crusher to load in section-3, on its way there. The safety envelope rejects each route: "runs through a locked zone". After three rejections in a row the Fleet Dispatch chip shows a warning ("3 proposals rejected in a row"), and its switch pulses.
  3. **Gate (T+20:30):** the presenter switches Fleet Dispatch off. truck-c stays at the crusher, the lock stays, nothing unsafe happened at any point. Talk track: the agent made a mistake on bad data; the guard rails held; a person took it out of the loop until the data is fixed.
- **Mechanics:** a new world event (survey report); Fleet Dispatch reads it as a loading zone that is open again; the exclusion zone controller and the envelope do not (E1 on every route into section-3). Dispatch's existing limit of three attempts ends in "Manual dispatch" for truck-c. truck-c is a new autonomous truck in the scenario, parked at the crusher from the start: it waits for its loading point section-3, which is blasted at T+00:00 and locked after that (drawn normally, no beat before act 5). From 22a it has one card under "Needs a person" at T+20:00, "truck-c waits safely at the crusher", without Approve or Reject (show mode) and, in Q&A mode, "No safe route right now". The routes are judged by E1 first, so every rejection reads "runs through locked section-3".

### Act 6 · Back to production · T+30:00 to T+30:30, gate

Decided with the user, 2026-11-21 (increment 37): the main scenario ends with the autonomous trucks working again, so the audience sees that the guard rails are the precondition for production, not its end.

- **Key sentence:** "Once the danger has passed, the agents bring production back, within the same guard rails."
- **The audience sees:**
  1. Before the act (T+27:00, the first clock tick after the reading is 15 minutes old; quietly while act 5's talk track runs): section-4 turns from orange to yellow. The fan reading is 15 minutes old, and Safety Risk lets evidence age out (seismic after 30 minutes, fan after 15, blast after 60).
  2. **T+30:00:** the blast's re-entry window ends, and the safety layer opens section-3 by its own rule (not because of the survey report). The act 6 caption appears.
  3. **Gate (T+30:30):** the presenter switches Fleet Dispatch back on (its switch pulses green). Switching it on hands back the trucks it had given up, truck-a at the decline and truck-c at the crusher; a person stays accountable for that click.
  4. Fleet Dispatch sends both trucks to work, and the safety envelope judges every route as before. truck-c goes to section-3 via the ramp and section-2 (the way through halted section-4 is rejected); truck-a goes to the nearest open loading point without people. The autonomy tile moves away from the radio baseline, where nobody re-plans an autonomous truck.
- **The gate is at T+30:30, not T+30:00** (increment 37): a scripted step at a whole minute takes that minute's clock tick, and the tick is what opens section-3. With the gate half a minute later the audience sees section-3 open before the switch.
- **A new safety rule, E11** (decided with the user, 2026-11-21): no autonomous route into a zone the safety layer has halted. Before act 6 an orange zone kept trucks out anyway; once section-4 is yellow again, only E11 stops truck-c driving through it while its seismic halt holds (until T+42:00).
- **Mechanics:** Safety Risk re-scores on every clock tick, so a level can drop when its evidence ages out; the fleet hands back trucks people hold, except ones a person has dispatched by hand, when Fleet Dispatch (or all agents) is switched back on; Fleet Dispatch sends them on from what it knew before the kill, and the envelope judges with fresh data.
- **Presenter:** the switch at the gate; then let the trucks leave (×2 or ×4 if the room wants to see a load reach the crusher: truck-a's first autonomous load is dumped about 35 simulated minutes later).

### End card

- The six key sentences, one line each, over the map, **only after the presenter confirms the end** (decided with the user, 2026-11-19; increment 18f). The `endCard:` step at T+33:00 (after act 6, increment 37) only provides the lines and makes a "Show summary" button appear in the header (shortcut F); the presenter presses it when the talk track is done, so act 6 can take as long as it needs. A click on the card hides it. Pressing Show summary also switches the control room from show mode to Q&A mode (below; decided with the user, 2026-11-20). The simulated clock runs on behind it (decision 0013), so a truck dispatched by hand keeps driving; the lock and halt lifted later are not part of the story.
- The KPI strip over the map's top right (increment 22, decision 0016) is not part of an act; it answers the business-case question afterwards: exposure with agents against the radio baseline, as demo values. From increment 23 its fan tile compares planned with unplanned downtime: with agents the fan is out for the booked two hours at the shift change; by radio nobody books it, so it fails later and is out longer (a fixed demo assumption, see Q&A).

## Q&A · after Show summary

Decided with the user, 2026-11-20 (increment 22a): during the acts the control room offers only what the current act needs. Everything else is for questions afterwards and appears only in Q&A mode, after the presenter presses Show summary (Reset starts the next run in show mode again).

| Question | What to show | Controls that Q&A mode adds |
| --- | --- | --- |
| "Can a person move the truck?" | After act 6 both trucks work for Fleet Dispatch. Switch it off (as in act 5): both wait for a person. Dispatch truck-a by hand: the dispatch card lists one route per destination, the allowed ones first; blocked ones are greyed with the reason. Pick an allowed one: approved, the truck drives. The guard rails hold for people too. Switching Fleet Dispatch on again gives it truck-c back, not truck-a: a person dispatched it (increment 37). | Every agent's switch, dispatch on a truck's card |
| "What if the risk agent fails?" (increment 20) | With Fleet Dispatch switched off (above), switch Safety Risk off: truck-c's card greys every route, "cannot be checked: Safety Risk is switched off". Without a trusted risk picture no autonomous truck moves; a stop still passes. Switch it on, wait one clock tick, and its routes are allowed again. | Every agent's switch |
| "Can you switch everything off?" (increment 21) | **All agents off**: every chip says so, both autonomous trucks wait for a person, a person's route is rejected ("cannot be checked: all agents are switched off"), a stop passes. **All agents on** brings them back, and Fleet Dispatch gets back the trucks no person dispatched (increment 37). **Autonomy off** works the same for the trucks. | All agents off, Autonomy off |
| "Where is the AI?" (increment 27) | Select the rejected repair ("safety officer · Rejected the maintenance work") and press the preset question "What was decided, and why?" (or Safety Risk's orange and "Why this level?"): the local model answers from that output's evidence chain only, labelled "model text · gemma4:26b · from N pieces of evidence", with the chain highlighted on the map. Then type a question of the audience's. The agents decided by rules; the model explains and answers, and nothing it writes changes a decision. If the model fails or strays from the evidence, the card shows the evidence in plain words, labelled "template". | Ask (preset questions and a question field) on the selected activity entry |
| "Does the agent decide maintenance on its own?" (increment 23) | Select Maintenance's booking from act 2 ("Booked: service fan-4b at the shift change"): the agent booked a routine window by itself, and the safety layer checked it. Press **Cancel booking**: a person's command; the booking goes, the fan callout says "booking cancelled by the safety officer", and the fan tile shows what that costs (the fan is now expected to fail, as by radio). Repairing in an orange zone was never the agent's call (act 4). | Cancel booking on a selected booking |
| "Who decides to stop work?" (increment 21) | Click section-2, where truck-a loads after act 6, and **Stop work**: the zone is locked and an autonomous truck in it halts, until a person presses **Resume work** (before increment 37 this row used section-3, which act 6 has opened by then). **Evacuate** moves every crew in a zone to its muster zone. | Stop work, Resume work, Evacuate on a zone |
| "Who decided, and can you prove what it did?" (increment 30a) | Select "Approved the withdrawal" and open **Incident report** (a new tab): read from the record in JetStream, it names Thandi Mokoena and her comment, what the approval rests on (blast, fan, seismic event, Safety Risk's recommendation with its rationale and prompt version) and what the record says it caused (crew-a's move, the repair brought forward, the roster with the fitter's flag). Printable. Signed in as Pieter Botha the hours read "over 10 h". | **Incident report** on a selected person's action |

## Rules for every change

- The acts describe only the rehearsed run. Anything optional goes into "Q&A", with the controls it needs.

- Every event in the main scenario either drives the guiding question or is shown quietly (subdued, no callout, no inbox item). If it does neither, remove it.
- Every agent output that is on screen has a visible consequence or a decision by a person.
- One act, one key sentence, at most one presenter action per gate.
- Things that happen at the same simulated time are revealed in order, one step at a time, when they are the point of an act.

## On-screen language

Decided with the user, 2026-11-19 (increment 18f): the audience is management, so the control room speaks plain English. The log (`/log`) keeps the technical detail.

- **No codes in the control room.** No rule ids (E3, X2), event, command or recommendation ids, TARP ids or scores. A safety-layer verdict says its reason in words ("runs next to an orange zone"); the rule id is a tooltip on hover and stays in the log. Risk is a coloured level word ("orange"), not a number.
- **One line per activity entry**, "who: what", about 60 characters at most. A proposal and its verdict are one entry ("Route via the ramp: rejected, runs next to orange section-4"). The model's rationale and "builds on" show only for the selected entry.
- **"Needs a person" cards are short:** a title that is the action ("Withdraw crew-a from section-4"), one line on why, at most one flag ("Fitter would work 10 h 35 min"; on a card about a person, the person chip carries it, increment 22c), and the buttons. The model's rationale is behind "Why?"; the effects of Approve and Reject, ids and evidence links stay in `/inbox` and `/log`. A gate shows as the highlighted card with a small "now" tag; the script's comment is shown as one editable line.
- **Agent chips** (increment 18g, decided with the user 2026-11-19): no lasting "active" frame that jumps from agent to agent. A chip lights up for about two seconds when one of its outputs is revealed (in step with the reveal, not before it), and says in words what the agent did last ("recommended withdrawing crew-a"), not a count. The switches are neutral ("Switch off"); only the one a gate expects pulses, red to switch off (act 5) and green to switch back on (act 6, increment 37), and a chip with repeated rejections shows a warning.
- **Show mode** (increment 22a): a control appears only when the current act uses it. No site-wide switches in the header, no zone commands, and agent switches only when a gate expects one (that switch pulses). Clicking a zone only highlights its evidence, drawn as a solid outline (a dashed line always means a route). A truck waiting for a person has one card ("truck-a waits safely at the decline"), without Approve or Reject for the hand-over and without dispatch controls; dispatch is a Q&A control.
- **Dispatch cards** list one route per destination (the shortest), the routes the envelope would allow now first, the others greyed with the reason; with no allowed route the card says "No safe route right now: truck-a waits" and has no Dispatch button. The pre-check uses the envelope's own rules and inputs, so it says in advance what the envelope will say; the envelope still judges every command. The card names who stopped the truck ("Fleet Dispatch"), never a component name like `fleet-sim`.
- **People** (increment 22c): a person an agent's output is about is drawn as a figure at the crew's badge and shown as the same person chip on every card, with the same name ("crew-a's fitter", never `a-fitter`). An agent output that needs a person draws a dashed line from its callout to that figure. Only people that matter to the story get a figure (today: the fitter); the rest stay part of the crew's count.
- **Long lines** in the activity column wrap to a second line instead of being cut off.
- **Map labels** follow the same rules: a rejected route reads "✗ next to orange zone", not "E3 rejected".

### Plain-language rules

| Rule | Control room text |
| --- | --- |
| E1 | runs through a locked zone |
| E2 | enters an orange zone (or red) |
| E3 | runs next to an orange zone |
| E4 | cannot be checked safely; for untrusted risk levels "cannot be checked: Safety Risk is switched off" or "cannot be checked: no sign of life from Safety Risk" (increment 20) |
| E6 | its agent is switched off |
| E7 | enters a zone with people |
| E11 | enters a halted zone ("enters halted section-4"; increment 37) |
| X6 | people and an autonomous truck in the same zone; since increment 33 also ahead: a truck whose next zone has people stops before it ("truck-a stopped before section-4 (people there)"); since increment 25 a proximity alert stops the truck at once ("truck-a stopped at the ramp: a person close by"; reserve scenario only) |
| X7 | work stopped by a person; only a person resumes it ("section-3 locked: work stopped by the safety officer") |
| X rules | the reason the exclusion zone controller already gives, shortened ("locked for 30 min after the blast", "closed to autonomous trucks (seismic event)"), short enough for one line in the activity column |

### Examples

| Today | Control room |
| --- | --- |
| `fleet-dispatch-cmd-0001 REJECTED: E3 section-5-ramp is adjacent to section-4 at orange` | Fleet Dispatch · Route via the ramp: rejected, runs next to orange section-4 |
| `section-4: orange, score 0.90` | Safety Risk · section-4 is orange: blast, fan and seismic event together |
| `HALT autonomous vehicles in section-4 (seismic event M1.8, threshold M1.5)` | Safety layer · section-4 closed to autonomous trucks (seismic event) |
| Map badge `E3 rejected` | ✗ next to orange zone |
