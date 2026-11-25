# Worker data and monitoring

As of: 2026-11-25 (increment 31, decision 0021). Demo values throughout; this note is a starting point for the mine's own POPIA assessment and union consultation, not legal advice.

The capstone (`docs/capstone.md`) asks for "POPIA for worker data; union consultation on monitoring". This note covers what the demo keeps about workers, why, for how long and who sees it.

## What is monitored, and why

| Data | Where | Purpose | Not used for |
| --- | --- | --- | --- |
| Where a crew is (zone, headcount) | `crew.position` | Keep people out of a truck's path (E7, X6), withdraw them from danger (Safety Risk), count exposure | Productivity of a crew or a person |
| Who is in a crew (pseudonymous id, qualification, hours worked at the shift's start) | `crew.position` | The fatigue rule (10 h per shift) and the skills rules (a supervisor per section, a fitter for a failing fan) | Rating, ranking or disciplining a person |
| A roster with projected hours and flags | `shift.roster.proposed` | A person decides where a withdrawn crew works for the rest of the shift | Anything after that shift |
| A near miss (truck, zone, distance) | `sensor.proximity` | Stop the truck (X6) and raise the zone's risk | Identifying the person (the alert names no one) |
| Who decided or commanded (name and role) | `human.decision`, `human.command` | Accountability under the Mine Health and Safety Act: who approved what, on what evidence | Monitoring the decision-maker's performance |

The agents see worker data only as rules see it. Shift Planning compares hours with the limit, and the LLM writes the rationale from those facts (decision 0001). No model ranks or profiles a person.

## How long it is kept

Two JetStream streams, split by subject (`AuditStreams`):

- **`BAHAMUT_PEOPLE`, worker data** (`crew.*`, `shift.*`): 30 days (demo value). Long enough to review a shift and an incident's roster, and short enough that the stream is not a record of a person's movements.
- **`BAHAMUT`, the audit trail** (everything else): three years (demo value). It keeps evidence, scores, proposals, the safety layer's verdicts, locks and halts, and people's decisions and commands. These are the accountability record. A decision names the person who made it, not the workers it affects.

Nobody can delete or purge either stream, so only age removes a message.

## Who sees what

- **On screen:** only the safety officer, who decides on the fatigue rule, sees how long a person would work ("⚠ 10 h 35 min"). The controller and the presenter see that the person is over the limit ("⚠ over 10 h"). People are shown as roles in a crew ("crew-a's fitter"), never by their id or name.
- **On the bus:** every process can read everything (decision 0020). In production, read permissions per process would limit worker data to the processes that use it: Shift Planning, Safety Risk, the safety layer and the control room.
- **Model text:** the rationale and Ask's answers can repeat the hours. They are behind "Why?" and Ask, the safety officer's detail.

## Union consultation

The demo cannot consult anyone. What a mine would put to its unions before going live:

- The table above: what is monitored, for which rule, and what it is not used for.
- The retention periods, and who may see a person's hours.
- That evacuation and stop-work stay with people. The safety officer stops work in a zone (X7), and no agent can lift it.
- That fatigue flags protect the worker: a flag goes to the safety officer, the person decides, and the flag is never a mark against the worker.
- How a worker sees what is kept about them, and how a dispute is raised.

## Not in the demo

- Erasure or correction on request, and pseudonymising a stream after a shift.
- Read permissions per process on the bus.
- Real identities: crews and people are demo ids, and the control room's names are fictional (decision 0020).
