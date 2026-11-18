# 0010 · Stage operation

Status: accepted · Date: 2026-11-18 (increment 14)

## Context

Increment 14 makes the demo something a presenter can run from one command on the MacBook, offline, with the model's rationale texts. The plan left open whether to use a script or .NET Aspire. Seven processes (safety host, four agents, web UI, simulator) plus NATS must start in the right order: the web UI has no replay, so it must be up before the simulator's first event, and agents must be subscribed before the first start. A rehearsal also needs a way to play the whole show without a person and to record it as a fallback video.

## Decision

- **A shell script, not Aspire.** `scripts/demo.sh` (bash 3.2, the macOS default) runs `start`, `stop`, `status`, `prerun` and `check`. Aspire would add an AppHost project, packages and a dashboard the show does not need; the script needs nothing beyond Docker, the .NET SDK and, for the pre-run, Ollama.
- **Start order with readiness checks.** NATS (`docker compose up -d --wait` unless it already answers on :8222), build (`--no-build` skips it), the rationale cache check, then each host in turn, waiting for its "listening" log line: safety host, four agents, web UI (waits for HTTP and for "Feed listening on"), simulator with `--live-panel --live-inbox` last. The script runs the built executables directly from the repository root (no `dotnet run`), so each pid is the real process; the web UI gets `--environment Development` and its project as content root, so its CSS is served from the build output (decision 0006).
- **Only our own processes.** The script records the pids it started in `.demo/pids` and stops only those, simulator and web UI first. It refuses to start while its own demo, any other `Bahamut.*` process, or something on port 5080 runs, because another stack would join the same bus (increment 13b).
- **Graceful stop.** `stop` sends SIGINT, so agents run their Ctrl+C shutdown and wait for pending model calls (`Llm:ShutdownTimeoutSeconds`, decision 0007). The script uses job control (`set -m`): without it, bash starts background processes with SIGINT ignored, .NET keeps that, and the hosts never see the signal.
- **Cache check on start, pre-run as a command.** `start` runs `--check-cache` and warns (it does not refuse) when entries are missing, naming `prerun`. `prerun` starts the backend with the model, plays one scripted run at normal pace (`--no-pause`, not `--fast`), stops the agents (which wait for their model calls) and runs the check. It needs Ollama with the model; the show does not.
- **Browser-driven stage run.** `scripts/stage-run.mjs` (Node 24, no npm packages, headless Chrome over the DevTools protocol) plays acts 2–5 the way the presenter does: start in the panel, continue after act 3, approve at the inbox gate, disconnect and kill at the act 5 gates. It fails unless the feed shows at least six rationales from four prompts and none is template text. `--record=file.mp4` records the tab as the fallback video: screencast frames are drawn into a canvas in a second window, whose stream Chrome's `MediaRecorder` encodes (H.264 MP4 when available, else WebM); each tab needs its own window, or the hidden one stops rendering. `--hold=s` sets the time on each page at the pauses (default 8 s when recording).

## Consequences

- Cold start to "demo ready" takes about 8 s on the MacBook, including a full build from an empty `bin`/`obj` (packages from the local NuGet cache) and starting NATS. The run is offline: all processes connect only to localhost, the UI loads nothing from the internet, and Ollama is not called when the cache is complete. The `nats:2.11` image must already be pulled.
- A rehearsal is `scripts/demo.sh start`, `node scripts/stage-run.mjs`, and the checklist in `docs/rehearsal-checklist.md`. The same script records the fallback video in about three minutes; it shows the pages but has no narration.
- Logs of every process are in `.demo/logs/` (ignored by git), which is where to look when a host died.

## Implementation notes (increment 14)

- **Second run after a finished run:** the presenter panel's model (`LiveControl`) kept the latest simulated time of the previous run when a new run started without a reset. The panel's first "continue" then carried T+20:30, the simulator's world advanced its clock to it, and the inbox decision, the withdrawal, the maintenance window and the roster all moved to T+20:30, so two rationales missed the cache (a stray cache file came from it). `LiveControl` now forgets the latest time when a run starts, like the feed, map and inbox. The fully live test plays two runs in a row and compares both with the kernel.
