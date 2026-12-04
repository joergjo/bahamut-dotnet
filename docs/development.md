# Development

## Demo kernel and golden log

`Bahamut.Demo.Kernel` runs a built-in scenario (`BuiltInScenarios`, kept identical to `scenarios/*.yaml` by a test) with all components in one process. Each scenario event goes to every component in registration order (safety layer first, from increment 2, then agents); their outputs join a FIFO queue that is drained before the next scenario event. Agents run through the same `AgentComponent` as the live `AgentHost`, with template rationales.

The full event log of each built-in scenario is pinned in `tests/golden/<scenario>.jsonl` (JSON Lines, LF): `seismic-after-blast.jsonl` for the main scenario, `methane-section-2.jsonl` for the reserve scenario. The golden-log test fails on any change to decisions, ids, order or payloads. After an intended change (weights, thresholds, timings, new components), regenerate it, review the diff and mention it in the commit message:

```bash
BAHAMUT_UPDATE_GOLDEN=1 dotnet test -- --filter-method "*golden_log"
```

## Continuous integration

`.github/workflows/ci.yml` restores, builds (Release) and runs `dotnet test` on Microsoft Testing Platform v2 for every push and pull request to `main`, using the SDK pinned in `global.json`. xUnit's TRX report is uploaded as the `test-results` artifact.

Package versions live only in `Directory.Packages.props`; `dotnet outdated` should report nothing to update.
