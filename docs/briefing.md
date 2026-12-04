# Safe Autonomy Underground: Agentic Mine Safety and Haulage Orchestration

*Pre-read for an executive meeting (CEO, CIO, CFO) · as of 3 December 2026*

Autonomous haul trucks pay off only when they work safely alongside people and manned equipment, and today that coordination runs over the radio. This pre-read sets out the problem, the value at stake and a proposed architecture: Bahamut, a system of AI agents at each mine, held inside a deterministic safety layer, with people keeping every decision about people. In the meeting, a short live demonstration of Bahamut on a simulated platinum mine makes the approach tangible.

## The problem today

Safety, fleet and maintenance decisions are made in separate systems and joined up by people on the radio. Fleet management, ventilation, seismic monitoring and shift planning each see part of the picture. Linking them depends on a controller, a shift boss and a safety officer, each reacting minutes apart to what they hear.

That worked for manned fleets. It does not scale to autonomous haul trucks and drill rigs, which need machine-readable decisions in seconds, and whose vendors cannot integrate with manual dispatch.

**Why now:** autonomous haulage is being deployed at South African open-pit and platinum operations now. At the same time, Mine Health and Safety Act enforcement and insurer scrutiny of incident rates are tightening, and POPIA is fully enforced for worker data.

## What is at stake

Safe integration is the precondition for any return on autonomous fleets. Higher haulage productivity and less downtime across the operations in South Africa, Namibia and Zambia are estimated at USD 150 million a year. A single fatality halts production for days and invites regulatory action.

**Cost of inaction:** incident rates stay above industry benchmarks, insurers keep raising premiums, and autonomous equipment cannot reach its utilization while dispatch stays manual.

| Success measure | Target |
| --- | --- |
| Lost-time injury frequency | Reduced |
| Haulage productivity (tonnes per truck-hour) | +12 % |
| Unplanned downtime | −25 % |
| Autonomous fleet utilization | Safe integration at scale |

## The approach

Each mine gets a small team of AI agents, each owning one job end to end, with an autonomy level agreed in advance. Agents coordinate through shared events, not through people relaying messages. Every evacuation and stop-work decision stays with a person.

| Agent | Owns | Autonomy |
| --- | --- | --- |
| Safety Risk | Fuses gas, seismic, ventilation and proximity data into a risk level per zone | Recommends; alarms are triggered by people |
| Fleet Dispatch | Assigns autonomous and manned trucks to loads, sequences routes | Acts within the safety envelope; advises manned drivers |
| Exclusion Zone | Keeps autonomous equipment away from people and blasting | Enforces on its own, by fixed rules |
| Maintenance | Predicts equipment failures, books maintenance windows | Acts on routine work; a person can cancel |
| Shift Planning | Builds rosters within fatigue and skills rules | Recommends; a person approves |

The exclusion zones and the safety envelope are deliberately not AI: they are deterministic rules that can only restrict what the agents do.

## Architecture

Everything that keeps people safe runs at the mine itself, so it keeps working when the link to head office drops. The cloud is for learning across sites, never for safety control.

![Target architecture per mine: existing site systems and the control room connect through an event bus with audit trail to the AI agents and the safety layer; only approved commands reach the fleet; a local language model writes text only; the cloud is optional](media/architecture.svg)

Agents never command equipment directly: each proposal passes the safety layer first, and only approved commands reach the fleet. The agents connect to the existing site systems through the event bus, so no system has to be replaced. The language model provider can be swapped by configuration, for example from a local model to Microsoft Foundry.

## Governance and regulation

The design keeps accountability with named people and keeps AI out of every safety-critical decision.

- **Safety-critical logic outside the language model.** Agents decide by rules, so the same situation always gives the same outcome and can be tested before go-live. The model only writes explanations and answers questions from the recorded evidence.
- **Mine Health and Safety Act accountability.** People sign in by name; every decision and command is recorded with the person, the evidence and the reasoning, in an audit trail that cannot be deleted.
- **Kill switches at every level:** a single agent, all agents, or autonomy for a whole fleet. If safety inputs go silent, the trucks stop.
- **POPIA and union consultation.** Worker data such as hours on shift serves the fatigue rules only. Retention, who may see it, and what is monitored are to be agreed with your data protection officer and the unions before any pilot.

## What the demonstration illustrates

In about 11 minutes, the demonstration plays one shift after a blast in a simulated platinum mine. It shows agents spotting a seismic pattern no single sensor flags, the safety layer rejecting unsafe truck routes, a safety officer deciding on a crew's withdrawal, an agent acting on a wrong report and being switched off, and production coming back within the same guard rails.

The same shift is also played without agents, with people reacting on the radio after realistic delays. The comparison is shown live:

| Measure | With agents | By radio |
| --- | --- | --- |
| People in a closed section (person-minutes) | 18 | 60 |
| Tonnes per truck-hour | 37.9 | 28.4 |
| Autonomous trucks at work (share of time) | 72 % | 9 % |
| Fan out of service (minutes) | 120, planned | 240, unplanned |

These are values from a simulated mine and a short run. They illustrate the mechanism; they are not a forecast for your sites. How they are measured: [Success measures](success-measures.md).

## For our meeting

Proposed agenda:

1. Business context and value at stake
2. Proposed approach and architecture
3. Live demonstration (about 11 minutes)
4. Governance, regulation and risk
5. Next steps: data, a pilot site, a decision timeline

Questions worth thinking about beforehand:

| Role | Question |
| --- | --- |
| CEO | Which decisions must always stay with a person at your sites, and which may an agent take within guard rails? |
| CFO | What do incidents, insurance premiums and unplanned downtime cost today, per site? Which baseline would you hold a pilot against? |
| CIO | Which fleet, ventilation, seismic and rostering systems would the agents connect to, and how reliable is connectivity underground? |
