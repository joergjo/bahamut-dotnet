# Case Study 23

## Agentic Mine Safety and Autonomous Haulage Orchestration for a South African Mining Group

| # | Category | Details |
|---|---|---|
| 1 | Industry | Mining & Metals |
| 2 | Headquarters | South Africa |
| 3 | Operating Region | South Africa, Namibia, and Zambia operations |
| 4 | Regulatory Context | Mine Health and Safety Act, POPIA, ICMM safety standards, King IV governance, Carbon tax |

## Business Challenge

A Johannesburg-headquartered platinum and copper miner operates deep-level and open-pit sites where safety incidents, dispatch inefficiency and equipment downtime cost lives and margins. Fleet management, ventilation, seismic monitoring and shift planning run on separate systems. Autonomous haul trucks and drill rigs are being introduced, but coordination with manned equipment and safety officers is manual and radio-based.

## Transformation Objective

Implement site-level agents that fuse safety telemetry and seismic data, orchestrate autonomous and manned fleet dispatch, enforce exclusion zones, plan shifts within safety rules, and support safety officers with real-time risk assessment, with humans controlling all evacuation and stop-work decisions.

## Agentic Architecture Brief

| # | Agent | Owns end-to-end | Autonomy level |
|---|---|---|---|
| 1 | Safety Risk Agent | Fuses gas, seismic, ventilation and proximity data; scores zones | L2 – recommend, alarms human-triggered |
| 2 | Fleet Dispatch Agent | Assigns autonomous and manned trucks to loads; sequences routes | L3 – acts within safety envelope |
| 3 | Exclusion Zone Agent | Geofences autonomous equipment around people and blasting | L4 – autonomous enforcement |
| 4 | Maintenance Trigger Agent | Predicts failures; books maintenance windows | L3 – acts |
| 5 | Shift Planning Agent | Builds rosters within fatigue and skills rules | L2 – recommend |

**Orchestration:** Edge-hosted orchestrator at each mine with intermittent connectivity; safety controls run deterministically; cloud used for model training and cross-site optimisation.

**Governance, safety and evaluation:** Safety-critical logic outside LLM; Mine Health and Safety Act accountability preserved; POPIA for worker data; union consultation on monitoring; kill-switches at every level.

## Expected Outcomes

Lost-time injury frequency reduced, haulage productivity up 12%, unplanned downtime down 25%, and safe integration of autonomous fleets.

## Why Now (2026–2028)

Autonomous haulage is being deployed at South African open-pit and platinum operations while Mine Health and Safety Act enforcement and insurer scrutiny of incident rates tighten; POPIA is fully enforced.

## Business Case

A single fatality halts production for days and triggers regulatory action; safety orchestration is the precondition for autonomous fleet ROI.

**Value at stake:** a fatality halts production for days and invites regulatory action; haulage productivity up 12% and downtime down 25% across three countries is worth USD 150 million a year, and autonomous fleets only deliver ROI when safely integrated.

**Cost of inaction:** incident rates remain above industry benchmarks, insurers are raising premiums, and autonomous equipment vendors cannot integrate with manual dispatch.

**Executive sponsor:** Chief Operating Officer, with the Group Head of Safety.

**Success measures:** lost-time injury frequency, tonnes per truck-hour, unplanned downtime, and autonomous fleet utilization.