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
- Agent and safety hosts keep their state across scenario runs (observed in the live check: a second run produced no agent output). Restart them before playing the scenario again, until simulator control (increment 13) adds a reset.
- Static assets (CSS) are served from the project only in the Development environment; `dotnet run --project src/Bahamut.Web` uses the launch profile, which sets it. A published build (increment 14) serves them from `wwwroot` in any environment.
- Bus traffic is a few dozen events per run, so every page re-renders on every event; a busier scenario (methane, sensor noise) may need throttling.
