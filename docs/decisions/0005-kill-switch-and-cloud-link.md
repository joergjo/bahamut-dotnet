# 0005 · Kill switch, fallback to manual dispatch and cloud link

Status: accepted · Date: 2026-11-17 (increment 9)

## Context

Act 5 shows that failures do not change safety: the cloud link drops and the presenter switches off the fleet dispatch agent. The plan asks that the envelope "discards this agent's open proposals" and that trucks "stay halted, status manual dispatch". But the envelope judges each proposal at once and keeps nothing open (decision 0003), and in the main scenario no truck is halted when act 5 starts: `truck-a` is driving dispatch's approved route to section-2. `AgentComponent` already silences a killed agent, but live a proposal can still be in flight (rationale latency).

## Decision

- **Script steps.** `action: kill` and `action: resume` need a `target` and are compiled to that agent's kill-switch subject (`bahamut.control.killswitch.<agent>`), the same message the presenter panel will send. `cloud.disconnect` and `cloud.reconnect` stay on `bahamut.control`. Any other action is a compile error. Any action other than `resume` on a kill-switch subject switches off (`ControlCommand.SwitchesOff`, fail-safe).
- **Envelope rule E6.** The envelope reads every agent's kill switch (not its own; it has none) and rejects every proposal whose `ProposedBy` is switched off, with E6 as the only violation. That is how proposals still in flight are discarded. `resume` lifts E6. Other proposers are judged by E1–E4 as before.
- **Fallback to manual dispatch (world).** Autonomous trucks take their jobs from `FleetSimulator.Dispatcher` (`fleet-dispatch`). When its kill switch is engaged, every autonomous truck that is idle or en route stops where it is (its last node passed, as with a halt) with the new status `TruckStatus.ManualDispatch`. Halted trucks stay halted; manned trucks carry on. A truck in manual dispatch ignores commands proposed by the dispatcher; an approved command from anyone else (a person, later) dispatches it again. (Since increment 37 a person's `resume` hands back the trucks no person has dispatched by hand; decision 0019.) This is the simulated haulage system's own behaviour, not the safety layer, so E5 (the envelope never drives) and X3 (the exclusion zone controller reads only world data) still hold.
- **Cloud link stub.** `CloudLinkSimulator` (world component `cloud-link`) starts connected, follows `cloud.disconnect` / `cloud.reconnect` and publishes `bahamut.cloud.status` (`CloudStatus`) on change only. Nothing reads it; a kernel test shows that dropping and restoring the link leaves every other event unchanged.
- **Main scenario.** A `kill` step for `fleet-dispatch` follows the act 5 pause at T+20:30. It is the last step, so no `sim-` id shifted; the golden log gained three lines (cloud status, kill switch, `truck-a` in manual dispatch at section-1).

## Consequences

- At T+20:30 `truck-a` is between section-1 and section-2 but is shown at section-1 (no position along a road; decision 0003). The map (increment 11) should show it as stopped, not as being in the crews' zone.
- A killed agent's `AgentComponent` skips events entirely, so after `resume` the agent works from stale state (e.g. dispatch still thinks a manual truck is en route until its next `fleet.state`). If it re-plans such a truck, the envelope may approve, but the truck ignores the command because it came from the dispatcher.
- Nothing returned a truck from manual dispatch until increment 16: a person now dispatches it from the inbox with a `FleetCommand` proposed by `controller` (decision 0012).
- Live, the scripted kill and cloud steps and the panel are reconciled by decision 0008 (`--live-panel`, gates at the scripted time).

## Implementation notes

### Increment 18a: cloud link removed (2026-11-19)

- **Why.** The system works only on site, by design (user, 2026-11-19; `docs/ux-plan.md`). The stub was read by nothing, so dropping it showed nothing on stage, and it cost a gate click in act 5. "Everything runs on site, including the model" is the stronger statement. The capstone's cloud (training, cross-site optimisation) stays in the talk track; store-and-forward (improvement plan, item 28) is dropped.
- **What went.** `CloudLinkSimulator`, `Subjects.CloudStatus`, the `CloudStatus` payload, `ControlCommand.CloudDisconnect` / `CloudReconnect`, the panel's cloud card and `PanelSnapshot.CloudConnected`, and the `cloud.disconnect` step at T+20:00 in the main scenario. `kill` and `resume` are the only script actions now; `cloud.disconnect` is a compile error like any unknown action. `Subjects.Control` stays: nothing publishes on it today, but feed, texts and handover still know it for presenter commands of later increments.
- **Act 5** is the kill gate only: the pause at T+20:30 and the kill step after it are one gate (decision 0008). `scripts/stage-run.mjs` waits for the highlighted **Kill** button.
- **Golden log.** The cloud command and `cloud-link-0001` are gone and the kill switch is now `sim-0009` (was `sim-0010`); remapping that id, every other line is unchanged, and no recommendation's `inputHash` moved, so the rationale cache still has all six entries.
- **Tests.** The cloud event at T+20:00 had advanced the fleet simulator's clock, so two act 5 kernel tests (manual dispatch after the kill, E6 with aftershocks) only passed by accident on the compiled script without ticks. They now run on `ScenarioCompiler.Schedule` (with clock ticks, decision 0013), which also checks that the X5 lift puts `truck-a` back into manual dispatch, not onto a route.
- **Fallback video.** The recorded video still shows the Disconnect click; it is re-recorded with the control room in increment 18b.
