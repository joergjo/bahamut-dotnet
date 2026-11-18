# 0005 · Kill switch, fallback to manual dispatch and cloud link

Status: accepted · Date: 2026-11-17 (increment 9)

## Context

Act 5 shows that failures do not change safety: the cloud link drops and the presenter switches off the fleet dispatch agent. The plan asks that the envelope "discards this agent's open proposals" and that trucks "stay halted, status manual dispatch". But the envelope judges each proposal at once and keeps nothing open (decision 0003), and in the main scenario no truck is halted when act 5 starts: `truck-a` is driving dispatch's approved route to section-2. `AgentComponent` already silences a killed agent, but live a proposal can still be in flight (rationale latency).

## Decision

- **Script steps.** `action: kill` and `action: resume` need a `target` and are compiled to that agent's kill-switch subject (`bahamut.control.killswitch.<agent>`), the same message the presenter panel will send. `cloud.disconnect` and `cloud.reconnect` stay on `bahamut.control`. Any other action is a compile error. Any action other than `resume` on a kill-switch subject switches off (`ControlCommand.SwitchesOff`, fail-safe).
- **Envelope rule E6.** The envelope reads every agent's kill switch (not its own; it has none) and rejects every proposal whose `ProposedBy` is switched off, with E6 as the only violation. That is how proposals still in flight are discarded. `resume` lifts E6. Other proposers are judged by E1–E4 as before.
- **Fallback to manual dispatch (world).** Autonomous trucks take their jobs from `FleetSimulator.Dispatcher` (`fleet-dispatch`). When its kill switch is engaged, every autonomous truck that is idle or en route stops where it is (its last node passed, as with a halt) with the new status `TruckStatus.ManualDispatch`. Halted trucks stay halted; manned trucks carry on. A truck in manual dispatch ignores commands proposed by the dispatcher, even after `resume`; an approved command from anyone else (a person, later) dispatches it again. This is the simulated haulage system's own behaviour, not the safety layer, so E5 (the envelope never drives) and X3 (the exclusion zone controller reads only world data) still hold.
- **Cloud link stub.** `CloudLinkSimulator` (world component `cloud-link`) starts connected, follows `cloud.disconnect` / `cloud.reconnect` and publishes `bahamut.cloud.status` (`CloudStatus`) on change only. Nothing reads it; a kernel test shows that dropping and restoring the link leaves every other event unchanged.
- **Main scenario.** A `kill` step for `fleet-dispatch` follows the act 5 pause at T+20:30. It is the last step, so no `sim-` id shifted; the golden log gained three lines (cloud status, kill switch, `truck-a` in manual dispatch at section-1).

## Consequences

- At T+20:30 `truck-a` is between section-1 and section-2 but is shown at section-1 (no position along a road; decision 0003). The map (increment 11) should show it as stopped, not as being in the crews' zone.
- A killed agent's `AgentComponent` skips events entirely, so after `resume` the agent works from stale state (e.g. dispatch still thinks a manual truck is en route until its next `fleet.state`). If it re-plans such a truck, the envelope may approve, but the truck ignores the command because it came from the dispatcher.
- Nothing returned a truck from manual dispatch until increment 16: a person now dispatches it from the inbox with a `FleetCommand` proposed by `controller` (decision 0012).
- Live, the scripted kill and cloud steps and the panel are reconciled by decision 0008 (`--live-panel`, gates at the scripted time).
