# Development

## Demo kernel and golden log

`Bahamut.Demo.Kernel` runs a built-in scenario (`BuiltInScenarios`, kept identical to `scenarios/*.yaml` by a test) with all components in one process. Each scenario event goes to every component in registration order (safety layer first, from increment 2, then agents); their outputs join a FIFO queue that is drained before the next scenario event. Agents run through the same `AgentComponent` as the live `AgentHost`, with template rationales.

The full event log of each built-in scenario is pinned in `tests/golden/<scenario>.jsonl` (JSON Lines, LF): `seismic-after-blast.jsonl` for the main scenario, `methane-section-2.jsonl` for the reserve scenario. The golden-log test fails on any change to decisions, ids, order or payloads. After an intended change (weights, thresholds, timings, new components), regenerate it, review the diff and mention it in the commit message:

```bash
BAHAMUT_UPDATE_GOLDEN=1 dotnet test -- --filter-method "*golden_log"
```

## Replaying a recorded run

`--replay` (increment 30b, decision 0022) checks a live run against the kernel. It reads the latest run from JetStream (`NATS_URL`, as the bus user `replay`, which may read the streams and publish nothing), feeds the kernel what the live components were fed (the simulator's events, its clock ticks and people's steps as they were recorded, a rejection where the script approves included) and compares what the kernel publishes with what the live components published, by id:

```bash
dotnet run --project src/Bahamut.Demo.Kernel -- --replay                          # the latest run in JetStream
dotnet run --project src/Bahamut.Demo.Kernel -- --replay --save=run.jsonl         # ... and keep it as a file
dotnet run --project src/Bahamut.Demo.Kernel -- --replay=run.jsonl                # replay a kept run offline
```

It lists the people's steps it replayed and every difference: **missing** (the kernel published it, the run did not), **extra** (the other way round), **different** (same id, other content; both lines are printed) and **doubled** (the record has it twice, as with two stacks on one bus). Heartbeats, the simulator's status, captions and presenter controls are not compared, nor the rationales' text and model: the model only writes text and is not byte-reproducible; prompt hash and version are compared. Exit code 0 if the kernel reproduces the run, 3 if it does not, 1 if there is nothing to replay. Replay after the clock has stopped (about two minutes at ×1 after the end card); read earlier, it says the run had not finished and covers what was recorded by then.

## Continuous integration

`.github/workflows/ci.yml` restores, builds (Release) and runs `dotnet test` on Microsoft Testing Platform v2 for every push and pull request to `main`, using the SDK pinned in `global.json`. xUnit's TRX report is uploaded as the `test-results` artifact.

Package versions live only in `Directory.Packages.props`; `dotnet outdated` should report nothing to update.
