# Bahamut UX plan

As of: 2026-11-19 · Basis: `main` after increment 18 and the improvement plan (`docs/improvement-plan.md`)

## Why

The improvement plan is about what the demo can do. This plan is about how it looks and feels on stage. The user's review of increments 0–18 (2026-11-19) found four problems:

1. **Too many views.** The UI has four pages of equal rank: agent feed (`/`), mine map (`/map`), inbox (`/inbox`) and presenter panel (`/panel`). The rehearsal checklist switches tabs at least five times in about ten minutes (panel → map → inbox → panel → map). Every page repeats the status bar. The map duplicates its own content in side lists for trucks, crews and rejections. The inbox's "Ask" link jumps to the feed. **Goal: at most two views (map and inbox), ideally one view with everything the demo needs.**
2. **Agent work is not visible enough.** An agent's output is a table row like any other, and a rationale only shows when a row is expanded. The audience cannot tell what the agents produced, how they built on each other, or where the deterministic safety layer and people took over. For this demo that is essential.
3. **The cloud-offline beat makes no sense.** The system works only locally, by design. The cloud link stub is read by nothing, and it costs a gate click in act 5. "Everything runs on site, including the model" is the stronger statement.
4. **The map is too small and too static.** It takes the width left over by a 22 rem side panel. Trucks jump from node to node, and events (blast, seismic, fan vibration, crew movement) show only as a change of colour or text.

## Target: one control room view

One page at `/` for the whole show:

| Area | Content | Replaces |
| --- | --- | --- |
| Header | Logo, sim time, run, simulator state, the current act's caption, presenter controls (Start, Continue or Skip at a gate, Reset, speed ×1/×2/×4), bus status as a small dot | Status bar on every page, most of `/panel` |
| Agent strip | One chip per agent: name, state (active, idle, waiting, killed) and its kill switch on the chip | `AgentStrip`, the kill switch table in `/panel` |
| Map, about 70 % of the width, the full remaining height | Zones, roads, trucks, crews, agent callouts, envelope verdicts, event animations, the act caption | `/map` without its side lists |
| Right column | **Needs a person** at the top: open inbox items with Approve, Reject or Dispatch in place, highlighted at a gate. Below it, **agent activity**: agent outputs, safety-layer verdicts and people's decisions, newest first, without sensor readings and telemetry | `/inbox`, most of `/` |

- The full agent feed moves to `/log` for audit and technical follow-up questions. It is not part of the show.
- `/panel` and `/inbox` stay reachable as fallbacks, but no step in the rehearsal checklist uses them.
- **Presenter controls** live only in the compact header and also get keyboard shortcuts (Space: Continue, R: Reset with a confirmation). Decided (user, 2026-11-19): no separate presenter window. The show runs in one browser window mirrored to the projector, so the audience sees the small controls; the shortcuts mean the presenter rarely needs the mouse.
- Large type and high contrast for a projector at 1920×1080. The page must not scroll at that size.

## Agent provenance: one visual language

Every element in the control room shows who produced it, in the same way on the map, in the activity column and on inbox items:

| Origin | Look | Examples |
| --- | --- | --- |
| Agent | Agent colour (one accent, e.g. violet) and the agent's name | Risk score, recommendation, route proposal, roster, maintenance window |
| Model text | The agent's colour, a "written by `<model>`" label and a distinct text style (e.g. a serif or italic quotation) | The `Rationale` of an agent output |
| Safety layer | Neutral with a shield mark and the rule id | Lock, halt, envelope verdict ("E3 rejected") |
| Person | Person mark and the role | Approval, rejection, dispatch by hand |
| World and sensors | Subdued | Blast, seismic event, fan vibration, crew and truck positions |

What this shows:

- **On the map, at the object.** A callout at the zone: "Safety Risk: orange 0.70, fused seismic and fan-4b", with dashed lines from the evidence (the seismic event, the fan) to the zone. That makes the fusion visible instead of a sentence about it. Fleet dispatch's proposed route is drawn in the agent colour, and the envelope's verdict sits on top of it ("E3 rejected" in red at the route, approved routes turn solid). "The agent proposes, the safety layer disposes" becomes a picture.
- **Coordination as a chain.** Each activity item shows what triggered it (its evidence) and links to the agent output it builds on, for example Safety Risk → Shift Planning → person. Hovering or selecting an item highlights its evidence on the map. This replaces the "Ask: show the evidence chain in the feed" link.
- **Honest split.** The recommendation is the agent's deterministic decision; the text explaining it is the model's. Both are labelled as such, which keeps the demo credible when someone asks "where is the AI?". A template fallback text is labelled as a template.

Ideas for later, not planned: a small counter in the header ("agents: 7 outputs, 6 model rationales"); this could become part of the KPI strip in increment 22.

## The map

- **Size:** the SVG fills the map area (`preserveAspectRatio`), without the side lists for trucks, crews and rejections; what they said goes onto the map (labels, callouts) or into the activity column.
- **Trucks move.** Their position is interpolated along the road from the route, the speed (200 m/min) and the latest simulated time; the clock ticks from increment 18 drive the updates, and a short CSS transition smooths them. Deterministic and package-free in `Bahamut.Presentation`. This removes the known limitation "trucks drawn at the last node passed".
- **Events animate once:** a ring for the blast at section-3, a ripple for a seismic event, a vibration mark at fan-4b, a gas gauge for methane; zone levels fade between colours; a crew walks to its muster zone; a halted truck shows a stop sign; locks hatch in.
- **Act caption** at the bottom edge of the map: one line saying what is happening, from the scenario's `note` fields (and new caption steps where the script has no pause, e.g. act 3).

## Removing the cloud link

Remove the cloud link as a feature, not just from the screen:

- `CloudLinkSimulator`, the subject `cloud.status` and the `CloudStatus` payload, the cloud actions in `ControlCommand` and `ScenarioCompiler`, its registration in `DemoComponents`, `BuiltInScenarios` and the simulator's world, its texts and tone in `EventText` and `Feed`, the cloud card and state in `LiveControl` and `/panel`.
- The step at T+20:00 in `scenarios/seismic-after-blast.yaml` and the cloud gate in `scripts/stage-run.mjs`. Act 5 keeps only the kill switch.
- Tests that cover the cloud link, and the golden log of the main scenario (later `sim-` ids are renumbered; check the rationale cache with `demo.sh check` and run `prerun` if entries are missing).
- Documents: decision 0005 (implementation notes: cloud link removed, why), README, `docs/rehearsal-checklist.md`, `docs/improvement-plan.md` (item 28 is dropped). The capstone's "cloud for training and cross-site optimisation" stays in the talk track only.

## Increments

Numbered 18a–18d, before increment 19, so that 19–22 build their UI (manual dispatch in act 3, people's commands, KPI strip) straight into the control room and the stage scripts are rewritten only once. Working scope is in `docs/implementation-plan.md`.

| No. | Increment | Touches the golden log |
| --- | --- | --- |
| 18a | Remove the cloud link | yes (main scenario) |
| 18b | Control room view | no |
| 18c | Agent provenance and map callouts | no |
| 18d | Living map | no |

18d may also be done after 19; people geofencing (19) is easier to follow once trucks move along the roads.

## Not planned

- A new front-end framework or JavaScript map library. The map stays SVG rendered by Blazor; animation is CSS plus a little JavaScript interop only where CSS cannot do it.
- Changing decisions, weights or timings for the sake of the UI (apart from removing the cloud step).
- Mobile layouts. The target is a laptop and a projector at 1920×1080.
