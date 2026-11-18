# 0006 · Web UI and agent feed

Status: accepted · Date: 2026-11-17 (increment 10)

## Context

Increments 10–13 add a browser UI: agent feed, mine map, safety officer inbox and presenter panel. All of them show the same live bus to everyone in the room. The plan asks for Blazor Server, presentation logic in package-free classes with tests, and the kernel's short event texts to be shared rather than duplicated.

## Decision

- **Project split.** `Bahamut.Presentation` (package-free) holds everything a page shows but no Blazor: `EventText` (short texts, rationale, evidence, "needs a person"; moved from the kernel's `EventLog`, which now uses it) and the feed model (`Feed`, `FeedEntry`, `FeedFilter`, `FeedSnapshot`, `AgentActivity`). The map (11) and inbox (12) models belong here too. `Bahamut.Web` is a thin Blazor host on top.
- **Render mode.** Global Interactive Server (`dotnet new blazor -int Server -ai -e`): every page is live, there is one presenter machine and a handful of viewers, and components can read server singletons directly. No HTTPS (offline stage), no authentication.
- **One feed for everyone.** `FeedListener` (hosted service) subscribes to `bahamut.>` on NATS with a core subscription and adds each event to a singleton `Feed`. Pages take snapshots and re-render on `Feed.Changed` (via `InvokeAsync`). Per-viewer settings (filters, expanded rows) stay in the page. The listener reconnects every two seconds while the bus is down and shows the connection state.
- **Runs.** The scenario's first event (`sim-0001`) starts a new run and clears the feed; an id seen twice within a run is dropped; the feed keeps the newest 2,000 entries. Events that arrive before any `sim-0001` (UI started mid-run) belong to run 0.
- **What the feed shows.** Newest entry on top. Category by source and subject (sensor, telemetry, world, safety, agent, decision, control); tone by content (alert: lock, halt, orange/red, recommendation, kill switch, cloud lost; warning: rejection, flagged roster, halted or manual truck, manual-dispatch recommendation; notice: yellow, a person's decision). "Sensor noise" means sensor readings and `fleet.state`. The active agent is the one that published last; agent chips also show outputs and kill-switch state. Rows with a rationale or evidence expand; an approved command does not repeat the proposal's rationale.

## Consequences

- The feed shows only events received since the web host started; it does not replay the JetStream stream. Start the UI before the scenario.
- Agent and safety hosts kept their state across scenario runs (observed in the live check: a second run produced no agent output). Since increment 13 they start every run with fresh components (decision 0009).
- Static assets (CSS) are served from the project only in the Development environment; `dotnet run --project src/Bahamut.Web` uses the launch profile, which sets it. A published build (increment 14) serves them from `wwwroot` in any environment.
- Bus traffic is a few dozen events per run, so every page re-renders on every event; a busier scenario (methane, sensor noise) may need throttling.

## Implementation notes (increment 11, mine map)

- **Model.** `MineMap` (`Bahamut.Presentation`) is a second singleton next to `Feed`, filled by the same `FeedListener` and built like it: thread-safe, `Snapshot` (`MapSnapshot`) plus `Changed`, cleared by `sim-0001`, duplicates ignored. It keeps zone level, score, lock and halt, the latest `fleet.state` per truck, crew positions, and every rejected route (`RejectedRoute`, route taken from the earlier `fleet.cmd.proposed`, marked `Superseded` once a command for that truck is approved).
- **Only what was reported.** Zones never reported on `risk.zone` are green (as the envelope assumes); the score is the last one published, which Safety Risk does on level change only; halts are never lifted (decision 0003); trucks sit at their last node passed, not between nodes.
- **Layout.** `MapLayout` holds fixed coordinates for every road node (a schematic plan, not to scale), zone box size and the slots for trucks (bottom-left of a zone, beside the crusher, below the decline) and crews (bottom-right, stacked). Tests check that boxes do not overlap and that two trucks and two crews fit in one zone, the end state of the main scenario.
- **Page.** `/map` renders inline SVG from a snapshot; coordinates are written with the invariant culture. A rejected route fades through a CSS animation; the `<polyline>` is keyed by command id, so the animation runs once per rejection and again only on page load. Razor treats a bare `<text>` inside `@if` as its own tag, so conditional SVG text sits in a `<g>`.
- **Header.** The Bahamut mark (a headframe in a hexagon, `Logo.razor`) is inline SVG, so it works offline.
- **Visual check.** Done at 1920×1080 with headless Chrome over the DevTools protocol against a live run (`--no-llm`, `--no-pause`): T+12:00 shows the rejected ramp route in red and the approved route via section-1; the end shows both crews and both trucks in section-1, `truck-a` marked stopped. With the time scale of 30, T+12:00 is about 35 s after the simulator starts.

## Implementation notes (increment 13b, stage polish)

- **No stale score on the map.** `ZoneView` carries the level and since when (`LevelSinceSimTimeMs`, "orange since T+00:12:00"), no score: Safety Risk publishes `risk.zone` on level change only, so the level is always current but the last score is not (after the withdrawal it would read 0.90 while the agent's score is 0.70). The feed keeps every reported score with its time.
- **Old rejections stay faded.** `MapSnapshot.IsRecent`: a rejected route animates in red only while simulated time is still at the rejection; afterwards (and when the page is opened later) it is drawn faded.
- **Routine rows muted.** Feed rows that count as noise (sensor readings, `fleet.state`, routine `sim.status`) are drawn muted even when the noise filter is off; the "waiting" status stays prominent.
- **Readable state from a distance.** A disabled primary button on the panel is grey, not a dim blue; the inbox's maintenance summary uses a dash before the agent's reason.
- **Review.** A browser-only run (decision 0009) with screenshots of feed, map, inbox and panel at acts 2, 4 and 5 and at the end found nothing else misleading. Accepted as is: at the end `truck-a` is drawn inside section-1 with the crews (last node passed, marked STOP; decision 0003).
