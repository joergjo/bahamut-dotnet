# 0021 · Worker data: retention and who sees a worker's hours

Status: accepted · Date: 2026-11-25 (increment 31)

## Context

Improvement item 31. The capstone asks for "POPIA for worker data; union consultation on monitoring". Before this increment, Q&A's "What about worker data?" had only a talk-track answer:

- One JetStream stream (`BAHAMUT`, `bahamut.>`) kept everything, with no age limit: crew positions and shift rosters with hours worked as long as the audit trail.
- Every signed-in person saw a worker's projected hours ("crew-a's fitter ⚠ 10 h 35 min") on the person chip, the figure on the map, the card's flag, the map callout and in the log.

Two duties pull in opposite directions. The Mine Health and Safety Act asks for an accountability record kept for years: what happened, who decided, on what evidence. POPIA asks to keep personal information no longer than its purpose needs, and to show it only to those who need it.

Decided with the user (2026-11-25):

- **Hours by role:** only the safety officer sees the number; the controller and the presenter see that a person is over the limit, not by how much. The show runs signed in as the safety officer, so the stage is unchanged.
- **Two streams:** worker data in its own stream with a short retention; the rest of the audit trail in a stream with a long one.
- **Model text stays:** rationales and Ask's answers keep the hours. They are behind "Why?" and Ask, the safety officer's detail; no prompt bump, no cache refill.

## Decision

- **Two streams** (`AuditStreams` in `Bahamut.Contracts.Messaging`), split by the subject's first token:
  - `BAHAMUT`, the audit trail: everything but worker data. That includes people's decisions and commands with the person's name, because they are the accountability record (decision 0020). Demo value: three years.
  - `BAHAMUT_PEOPLE`, worker data: `bahamut.crew.>` (where a crew is, who is in it, hours worked at the start) and `bahamut.shift.>` (rosters with projected hours and flags). Demo value: 30 days.
  - Every subject is in exactly one stream. A test checks every subject `Subjects` names and every subject in both golden logs. A new first token must go into one of them.
  - JetStream drops older messages on its own (`MaxAge`). Nobody may delete or purge either stream (`BusPermissions.StreamSetup`, decision 0020), so age is the only way a message leaves.
  - Every host sets up both streams on connect, `BAHAMUT` first. A stream from before this increment (all of `bahamut.>`) gives up the worker subjects before `BAHAMUT_PEOPLE` takes them. Worker data it already holds stays in it until its three years are up; `scripts/demo.sh stop --nats` and removing the `nats-data` volume clear it.
- **Who sees a worker's hours** (`WorkerData` in `Bahamut.Presentation`):
  - The safety officer, who decides on the fatigue rule, sees the number.
  - Everyone else, and a viewer nobody signed in, sees "⚠ over 10 h" on the chip and the figure. The card's flag reads "Fitter would work over 10 h", the callout "flag: fitter would work over 10 h", and the roster's violation in the log and on `/inbox` "would work more than 10 h per shift by T+08:00:00".
  - The Razor components apply it when they render (`PersonChipView`, `MineMapView`, `InboxItemCard`, `Log`), because the models are shared by everyone connected.
  - Payloads, the stream and the model's text keep the number.
- **Governance note:** `docs/governance.md` covers purpose limitation, what is monitored and why, retention, visibility, and where union consultation comes in.

## Consequences

- **Stage:** unchanged. Signed in as Thandi Mokoena, the act 4 chip still reads "crew-a's fitter ⚠ 10 h 35 min". In Q&A, Switch to Pieter Botha (controller) shows the same chip as "⚠ over 10 h".
- **Golden logs, rationale cache, Ask presets:** unchanged. No event changes.
- **NATS:** `deploy/nats/nats.conf` allows the new stream's setup calls, so a NATS container started before this increment refuses them. `scripts/demo.sh start` now refuses a compose NATS that started before `nats.conf` last changed ("NATS runs an older deploy/nats/nats.conf"): `scripts/demo.sh stop --nats`, then `start` again. NATS reads its config only at start, and the JetStream data stays.
- **Tests:**
  - `WorkerDataTests`: each subject in exactly one stream, both retentions, the setup permissions, and the text without hours in each of its forms. It also checks that nobody but the safety officer sees a worker's hours anywhere on screen after any event of either golden log.
  - `NatsPermissionTests`: a stream from before this increment hands worker data to the new stream, against NATS in a container.
- **Known limitations:**
  - The rationale and Ask's answers still carry the number for every role (decided above).
  - The roles live in the web host (decision 0020): everyone reads all of `bahamut.>` on the bus, so a process could read hours from a roster.
  - Retention is per stream, not per person: there is no erasure on request, and nothing pseudonymises the stream after a shift.
  - The retention periods are demo values, not legal advice.
