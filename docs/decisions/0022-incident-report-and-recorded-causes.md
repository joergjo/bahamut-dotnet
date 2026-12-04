# 0022 · Incident report and recorded causes

Status: accepted · Date: 2026-12-04 (increment 30a)

## Context

Improvement item 30 asked for an incident report for MHSA accountability: one incident's chain from JetStream (evidence, score, recommendation, decision, effect, with rationale and prompt version) as a printable page. It also asked for a replay of a recorded run against the kernel. Decision 0020 made every decision and command name the person; decision 0021 split the record into two streams.

Before writing code, a check showed the record could not answer "effect":

- Every agent output names its evidence, and a person's decision names the recommendation it decided, so the chain **back** from a decision was already in the record (Ask uses it, increment 27).
- Nothing pointed **forward**. After the safety officer approved the withdrawal (`sim-0008`), the crew move `crew-sim-0001` did not name the decision. Only the crew simulator knew why it moved the crew.

Decided with the user (2026-12-04):

- **Split:** 30a is the incident report; 30b, the kernel's `--replay` with a diff, is a separate increment.
- **Where:** a page of the control room, opened from a person's action in Q&A mode, printable from the browser, and built from the record in JetStream, not from the screen's memory.
- **Anchor:** a person's action (a decision, a command, a dispatch by hand).
- **Worker data:** the same rule as on screen (decision 0021); the report says when worker data has aged out.
- **Effect:** recorded, not inferred. The other options were to infer the effect by rule per kind of action, or to show a timeline of what happened nearby.

## Decision

- **The record names the cause** (`BusEvent.Cause`, `Causes` in `Bahamut.Contracts`):
  - A person's action is a `human.decision`, a person's `human.command` (`HumanCommand.FromPerson`), or a `fleet.cmd.proposed` by the controller, each from a people's source.
  - Every event that follows from one carries its id as `cause`. It is set where the kernel (`DemoKernel`, `RadioBaseline`) and the live hosts (`ComponentHost`, `LiveWorld`) hand a component's outputs on (`Causes.Stamp`), never by a component itself, so both runs stamp alike. An output inherits its trigger's cause, so the cascade carries it: the crew move, then what Safety Risk, Maintenance and Shift Planning made of it.
  - An output that only follows from time passing does not inherit it. The fleet simulator catches its haul cycle up with whatever event arrives, so trucks arriving or loading in the same minute as a decision are not its effect. A component says so with `IEventComponent.Follows`; the fleet simulator is the only one that needs it.
  - The field is not serialized when null. Five lines per golden log gained it; no other field changed, so input hashes, the rationale cache and Ask's presets stay as they were.
- **Reading the record back** (`IEventRecord`, `RunRecord` in `Bahamut.Contracts.Messaging`):
  - The NATS bus reads a stream with an ordered consumer, and the in-memory bus reads its log.
  - The streams keep every run, and ids repeat from run to run. `RunRecord.Latest` merges both streams by the time the server stored each message and takes the latest run from its first event (`ScenarioRun.Starts`). That event may be in either stream: the main scenario starts with a crew's position, which is worker data (a live check found this). Whatever was stored at the same instant as the first event belongs to the run.
  - Only the web UI may read the streams (`BusPermissions.StreamRead`: create, pull from, look up and delete an ordered consumer). The server drops anyone else's request unanswered. Reading never changes a stream.
- **The report** (`IncidentReport` in `Bahamut.Presentation`, `/incident/{id}` and `/incident` in `Bahamut.Web`):
  - **What was done:** the person, role, simulated time, comment, and what the action means (for a decision, Ask's effect line for the item decided).
  - **What it rests on:** the chain, oldest first, as `FeedFocus.ChainOf` finds it. It uses the control room's own plain and technical texts. Each agent output adds its rationale with model, prompt version, agent version and input hash.
  - **What it caused:** every event that names the action as its cause, in the order the record holds them. If there are none, it says nothing on the bus followed (a rejection; a cancelled booking only changes Maintenance's state).
  - **About this record:** both streams and their retention, ids the chain names that the record no longer holds, and a note when the run is older than worker data is kept.
  - Worker hours go through `WorkerData` for every text, rationales included: a printed page leaves the room. The safety officer's copy has the hours, and everyone else's reads "over 10 h".
  - The page renders statically (no circuit) and prints without the header. Each request reads the record again, with a 10-second limit, and says so if the bus cannot be reached.
  - In Q&A mode a person's action in the activity column links to its report, below Ask, in a new tab. `stage-run.mjs` checks that show mode never offers the link and that the approved withdrawal's report names the person, the recommendation and the crew move.

## Consequences

- **Stage:** unchanged; the link is a Q&A control.
- **NATS:** `deploy/nats/nats.conf` gives the web user the stream-read calls. A NATS container started before this increment refuses them: `scripts/demo.sh stop --nats`, then `start` again (`demo.sh` already refuses an older config, decision 0021).
- **Tests:**
  - `CauseTests` pins what each kind of action causes and that every cause in a show is a person's action in the same moment. A mutation (the fleet's catch-up inheriting the cause) fails it.
  - `IncidentReportTests` covers the chain, the effects, the hours by role, evidence the record no longer holds, and the latest run (including one that starts in the worker-data stream).
  - `NatsPermissionTests` has the web read the latest run from both streams in a container, and an agent's read go unanswered.
  - `InboxTests` and `PanelTests` map the scripted decision's id to the inbox's in the causes they compare.
- **Known limitations:**
  - An agent's kill switch carries no person (`ControlCommand`), so it is not a person's action here and has no report.
  - A report reads the whole of both streams; fine for a demo's record, not for years of a mine's.
  - Hours in model text are replaced only where they follow the forms `WorkerData` knows.
  - Only the latest run has reports; an earlier run's events are in the streams, but the page does not choose among runs.
