# Bahamut – Agentic Mine Safety Demo

[![CI](https://github.com/joergjo/bahamut-dotnet/actions/workflows/ci.yml/badge.svg)](https://github.com/joergjo/bahamut-dotnet/actions/workflows/ci.yml)

Scaffold for the demo "Agentic AI in a platinum mine" (management cut, acts 2–6).
.NET 10, NATS JetStream as the bus, a local LLM (gemma4:26b via Ollama, or gemma-4-e2b-it via Foundry Local) used only for rationale text.

## In short

- **Agents decide deterministically:** pure functions on simulated time, no system clock, no randomness, no I/O.
- **The LLM explains, it never decides:** it writes rationale text (cached, with a template fallback) and read-only answers in Q&A.
- **The safety layer has the last word:** agents propose; the exclusion zone controller and the safety envelope, neither of them an agent, can only restrict.
- **People keep the decisions about people:** withdrawals, evacuation and stop-work are a person's decision, and every action records who took it.
- **One bus, one audit trail:** everything runs over NATS JetStream and can be read back as an incident report, or replayed in the kernel to show the live run did what the rules say.

The full list is in [Guiding principles](docs/principles.md).

## Getting started

For the stage, one command starts everything (NATS, safety layer, agents, web UI, simulator in panel mode) and checks the rationale cache; see [Stage operation](docs/stage-operation.md):

```bash
scripts/demo.sh start --open   # then run the show from the control room, http://localhost:5080; scripts/demo.sh stop ends it
```

Step by step, for development:

```bash
dotnet build
dotnet test

# Whole scenario in one process, no NATS, no model: prints every event as a table
dotnet run --project src/Bahamut.Demo.Kernel                  # or: -- --jsonl
dotnet run --project src/Bahamut.Demo.Kernel -- methane-section-2   # the reserve scenario
dotnet run --project src/Bahamut.Demo.Kernel -- --baseline    # the radio baseline: no agents, people on the radio
dotnet run --project src/Bahamut.Demo.Kernel -- --check-cache # is every rationale cached for the show?
dotnet run --project src/Bahamut.Demo.Kernel -- --nats-config > deploy/nats/nats.conf  # after a change to BusPermissions
dotnet run --project src/Bahamut.Demo.Kernel -- --replay      # after a live run: does the kernel reproduce it? (docs/development.md)

docker compose up -d          # NATS with JetStream on :4222, monitoring on :8222, one user per process (deploy/nats/nats.conf)
ollama pull gemma4:26b        # optional; without a model: --no-llm (Foundry Local instead: docs/rationales.md)

# Terminal 1: deterministic safety layer
dotnet run --project src/Bahamut.Safety.Host

# Terminals 2 and 3: agents
dotnet run --project src/Bahamut.Agents.SafetyRisk            # or: -- --no-llm
dotnet run --project src/Bahamut.Agents.FleetDispatch         # or: -- --no-llm
dotnet run --project src/Bahamut.Agents.Maintenance           # or: -- --no-llm
dotnet run --project src/Bahamut.Agents.ShiftPlanning         # or: -- --no-llm

# Terminal 4: web UI, then open http://localhost:5080 (control room) or /log (full event log); sign in as a person first
dotnet run --project src/Bahamut.Web

# Terminal 5: scenario (press Enter at the pauses; avoid --fast, it outruns the agents and turns the heartbeat fail-safe off)
dotnet run --project src/Bahamut.Simulator -- scenarios/seismic-after-blast.yaml
# or let the safety officer decide in the inbox (the simulator waits at T+15:00 and T+16:00; Enter skips):
dotnet run --project src/Bahamut.Simulator -- scenarios/seismic-after-blast.yaml --live-inbox
# or run the whole show from the browser: start, pauses, decisions and act 5 in the control room, http://localhost:5080
dotnet run --project src/Bahamut.Simulator -- scenarios/seismic-after-blast.yaml --live-panel --live-inbox
```

To watch the bus without the UI (with the `nats` CLI): `nats sub "bahamut.>"`. Agent and safety hosts start every scenario run from scratch (decision 0009), so the scenario can be played again without restarting them.

## Documentation

| Topic | Contents |
| --- | --- |
| [Executive briefing](docs/briefing.md) | Executive overview: the problem, value at stake, approach, target architecture, governance, what the demonstration shows |
| [Guiding principles](docs/principles.md) | The rules the code follows: determinism, the LLM's role, guard rails, audit trail, access, kill switches, fail-safe |
| [Projects](docs/projects.md) | What each project in `src/` and `tests/` contains |
| [Development](docs/development.md) | Demo kernel, golden logs, replaying a recorded run, continuous integration |
| [Rationales and the model](docs/rationales.md) | Pre-generating the rationale cache, LLM settings, versioned prompts, rubric, Ask's grounding check |
| [Stage operation](docs/stage-operation.md) | `scripts/demo.sh`, NATS users, `scripts/stage-run.mjs` and the fallback video |
| [Control room](docs/control-room.md) | The web UI: sign-in, show and Q&A mode, log, mine map, captions, inbox, presenter controls |
| [Mine, agents and safety layer](docs/agents-and-safety.md) | Mine layout and fleet, safety envelope rules, human decisions, the four agents, kill switches and resilience |
| [Scenarios](docs/scenarios.md) | Expected flow of the main scenario and the methane scenario |
| [Success measures](docs/success-measures.md) | The KPIs and the radio baseline, with pinned numbers per scenario |
| [Known limitations](docs/known-limitations.md) | What the demo simplifies or leaves out |
| [Status and next steps](docs/roadmap.md) | Increments done so far and what comes next |

Further reading: the story the demo tells in [docs/storyboard.md](docs/storyboard.md), the [implementation plan](docs/implementation-plan.md), the [decision records](docs/decisions/), the [rehearsal checklist](docs/rehearsal-checklist.md) and [worker data governance](docs/governance.md).
