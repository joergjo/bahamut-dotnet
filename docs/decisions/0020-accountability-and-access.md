# 0020 · Accountability and access: named people, roles and bus permissions

Status: accepted · Date: 2026-11-25 (increment 29)

## Context

Improvement item 29. Two questions in Q&A had only a talk-track answer: "Who may approve?" (the demo had roles, not people) and "Can a process forge an approval?" (the bus was open: any process could publish `fleet.cmd.approved` or a person's decision). A component ignores a person's command from an agent's source (decision 0015), but the source is what the publisher claims.

Decided with the user (2026-11-25):

- **Sign-in:** pick a person, one role each, no password; a command outside your role is shown but disabled.
- **Scripted people:** the scenarios' scripted decisions name the person too (both golden logs change).
- **The forged-approval test:** a real NATS server in a container (Testcontainers), skipped locally without Docker, never in CI.
- **The kernel:** enforces the same publish permissions as NATS, from one table.

## Decision

- **One permission table** (`BusPermissions` in `Bahamut.Contracts.Messaging`): one principal per process with its NATS user, the components and event sources it hosts, and the subjects it may publish. Everyone reads `bahamut.>`.
  - Only the safety host publishes approvals, verdicts, bookings and withdrawals, locks and halts.
  - Only the web UI and the simulator (the scripted people) publish `human.decision` and `human.command`.
  - Each agent publishes only its own proposals and its heartbeat.
  - The radio baseline's people are a kernel-only principal (they approve their own radio calls, as there is no envelope), not a NATS user.
- **NATS enforces it live.** `deploy/nats/nats.conf` is rendered from the table (`dotnet run --project src/Bahamut.Demo.Kernel -- --nats-config`; a test pins that the two agree). `compose.yaml` mounts it, and every host connects as its own user (`NatsEventBus.ConnectAsync(url, user)`). The JetStream API allows only the stream calls a host makes on connect (info, create, update of `BAHAMUT`): nobody deletes or purges the audit trail. The passwords are demo values in the repository (`<user>-demo`); production gives each process its own credentials (nkeys) from a secret store.
- **The kernel enforces it too.** `DemoKernel` stops a run when a component's output is on a subject its process may not publish, so every golden-log run passes through the table. Scheduled events are not checked: tests feed forged ones on purpose to show that components ignore the wrong sources.
- **Named people** (`Staff` in `Bahamut.Contracts`, fictional demo names):
  - Thandi Mokoena, safety officer: decides what agents recommend, gives the zone commands and cancels a booking.
  - Pieter Botha, controller: dispatches by hand and switches autonomy and all agents off or on.
  - Lerato Khumalo, presenter: runs the show (start, continue, speed, reset, an agent's kill switch) and decides nothing for the mine.

  `HumanDecision` and `HumanCommand` carry `person` (the name). It is left out of the JSON when empty, so earlier events still read. The scenarios' `decision:` steps take `person:` (default: the control room's person in the role); both scripts name Thandi Mokoena. The radio baseline's shift boss is Sipho Ndlovu.
- **Demo sign-in** (`Bahamut.Web.SignIn`):
  - A static page (`/sign-in`) lists the people; a form post sets a cookie with id, name and role.
  - A fallback policy requires a signed-in person on every page except the sign-in page and the static files.
  - The header shows who is signed in, with Switch.
  - The signed-in person cascades to the control room's components. A control outside their role is disabled with "Needs the safety officer" or "Needs the controller", and `Inbox.Decide`, `Inbox.Dispatch` and `LiveControl.PersonCommand` refuse it too.
  - A dispatch by hand names the controller in its reason ("dispatched by hand from the inbox by Pieter Botha").

## Consequences

- **The screen names people.** The activity line reads "T. Mokoena, safety officer: Approved the withdrawal"; the inbox page's "Decided by" column shows "T. Mokoena, safety officer (inbox)"; the log shows "safety-officer (Thandi Mokoena) APPROVED …". Map callouts keep the role ("by the safety officer"), and a person's stop-work lock still gives the role as its reason.
- **Golden logs:** only the three scripted decisions change (`person`). No input hash covers a decision, so the rationales stay cached. Six of Ask's preset answers changed (their evidence names the person): 4 of 70 in the main show, 2 of 61 in methane, refilled with `Bahamut.Web --fill-answers`.
- **Stage:** sign in once as Thandi Mokoena before the show (the gates are hers). Q&A's autonomy and all-agents switches and the dispatch by hand need Pieter Botha: Switch in the header. `stage-run.mjs` signs in first, and with `--qa-dispatch` switches to the controller.
- **An older NATS container:** a NATS started before this increment runs without users. `demo.sh` refuses it ("NATS runs without the bus permissions") until `scripts/demo.sh stop --nats` and a new start recreate it from `compose.yaml`. The JetStream data volume stays.
- **Tests:**
  - `BusPermissionTests`: the table, the config file, the kernel's refusal, and both shows and the baseline staying within the table.
  - `NatsPermissionTests` (NATS 2.11 in a container):
    - An agent's forged approval is refused and the safety host's goes through.
    - An agent can neither halt the fleet, decide for a person nor delete the stream.
    - Every user connects and publishes its own subjects; a wrong password is refused.
  - `AccountabilityTests`: the roster, the roles and the cookie's person.
  - Role gates in `InboxTests`, `DispatchAndHaltTests` and `PeopleCommandTests`.
- **Known limitations:**
  - The roles live in the UI and in the inbox and panel models. A component still trusts the role a person's event names, and the web UI may publish any person's decision, so the web host is trusted to sign people in.
  - The simulator may publish people's decisions, because it plays the scripted people.
  - Kill switches and the presenter's controls record no person.
  - Demo passwords and a cookie without a password are not access control; they show where it goes.
