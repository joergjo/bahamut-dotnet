# Bahamut storyboard

As of: 2026-11-19 · Main scenario `seismic-after-blast`, management cut (about 10 minutes)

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
| truck-a (autonomous) | The machine the agents may move | World |
| truck-b (manned) | Background: normal production going on; no beat of its own, drawn quietly (every manned truck is drawn subdued) | World, subdued |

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
  1. fan-4b vibrates. The Maintenance agent sees a maintenance job: "service fan-4b at the next shift change" (a quiet callout at the fan, not an inbox item, because nothing needs deciding now).
  2. A small seismic event near section-4 (M1.8). The safety layer reacts by reflex: section-4 is closed to autonomous trucks.
  3. Safety Risk combines blast, fan and seismic event: section-4 turns orange, with dashed lines from the three pieces of evidence. Recommendation: withdraw crew-a. It waits for a person.
- **Presenter:** the simulator pauses. Explain the fusion while the chain is shown step by step (one step every 1.5 s, increment 18e). The reveal runs on into act 3's routes and verdicts, which share the time; press Continue when it has finished.

### Act 3 · Machines and people · T+12:00, a second pause at the same time

- **Key sentence:** "An agent may move trucks, within the guard rails. Only a person moves people."
- **The audience sees:** Fleet Dispatch tries to send truck-a around section-4. The safety envelope rejects each route (red, with the rule at the route). The agent hands the truck to a person, and truck-a waits safely at the decline. The recommendation for crew-a is still waiting for the safety officer.
- **Mechanics, after increment 19:** E3 (ramp next to an orange zone), E7 (section-1 has people), E1/E2 (locked and orange zones); "Manual dispatch" at T+12:00. Before 19 the envelope approves the route via section-1; that contradiction is what 19 removes.
- **Presenter:** press Continue. (The act has a pause of its own at T+12:00, so its caption shows: a caption cannot change in the middle of a pause.)

### Act 4 · People decide, agents follow up · T+15:00 and T+16:00, two gates

- **Key sentence:** "The agents bring the information. The person makes the better decision."
- **The audience sees:**
  1. **Gate 1 (T+15:00):** the safety officer approves the withdrawal in "Needs a person". crew-a walks to section-1.
  2. Two agents follow up on the same decision, at once:
     - Shift Planning re-rosters crew-a for the rest of the shift and flags the fitter: he would work 10.6 h.
     - Maintenance sees that section-4 is now empty and proposes repairing fan-4b now. The job needs a fitter, and the item shows Shift Planning's flag on that fitter next to it.
  3. **Gate 2 (T+16:00):** the safety officer rejects the repair: section-4 is orange, and the only fitter would exceed the 10-hour limit. The fan callout shows "repair rejected by the safety officer".
- **Presenter:** approve at gate 1, reject at gate 2. At each gate the button the script expects pulses, and at gate 2 the comment field already holds the prepared comment (from the scripted step, via `sim.status`).

### Act 5 · AI off, safety stays on · T+20:30, gate (target after increment 21)

- **Key sentence:** "Without agents, and even against a person's mistake, the safety layer protects."
- **The audience sees:**
  1. The presenter switches **all agents off** in the header (with a confirmation). The agent chips turn grey; locks and halts stay; nothing unsafe happens.
  2. truck-a is still waiting for a person. The controller dispatches it by hand and picks the short route to section-2 over the ramp: the envelope rejects it (E3), exactly as it rejected the agent.
  3. The controller sends truck-a back to the crusher instead: approved, the truck drives.
- **Until increment 21:** the presenter kills Fleet Dispatch only (today's act 5); steps 2 and 3 are the same. Until then the caption and the end card use the short form "Without agents, the safety layer protects": the person's mistake (step 2) needs increment 19. Increment 19 must confirm which route by hand is legal at T+20:30 (section-3 is locked until T+30:00, section-1 has people, section-4 is orange; the route back to the crusher is expected to be the only legal one).

### End card

- At T+23:00, about 5 s after the act 5 kill switch: the five key sentences, one line each, over the map (an `endCard:` step; a click hides it). The simulated clock may run on behind it (decision 0013), but the show ends here; the lock and halt lifted later are not part of the story.

## Rules for every change

- Every event in the main scenario either drives the guiding question or is shown quietly (subdued, no callout, no inbox item). If it does neither, remove it.
- Every agent output that is on screen has a visible consequence or a decision by a person.
- One act, one key sentence, at most one presenter action per gate.
- Things that happen at the same simulated time are revealed in order, one step at a time, when they are the point of an act.
