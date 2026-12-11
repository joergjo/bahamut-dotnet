# Rationales and the model

## Pre-generating rationales (for the stage)

Agents never wait for the model (decision 0007): on a cache miss they publish at once with the template text, and the model writes its text into `rationale-cache/` in the background. The show then plays the model's texts from the cache, with no latency and byte-identical. To fill the cache, `scripts/demo.sh prerun` starts the hosts with the model, plays the scenario once at normal pace with the hour after it (`--run-on`, as in the cache check's kernel run; increment 25), lets the agents finish their model calls, writes the preset answers of Ask (see below) and runs the check (about three minutes with gemma4:26b). By hand: start all hosts from the repository root without `--no-llm`, play the scenario once at normal pace with `--run-on` (press Enter at the pauses right away; no waiting needed), then check:

```bash
dotnet run --project src/Bahamut.Simulator -- scenarios/seismic-after-blast.yaml
dotnet run --project src/Bahamut.Demo.Kernel -- --check-cache   # exit code 0: complete, 2: entries missing
```

The check runs the kernel to find every rationale the scenario needs (fifteen for the main scenario: `safety-risk/v2` ×1, `fleet-dispatch/v1` ×10, `fleet-advice/v1` ×1, `maintenance/v4` ×2, `shift-planning/v1` ×1) and lists the missing cache files. It reads `BAHAMUT_RATIONALE_CACHE` and `Llm__Model` (or `--cache=dir`, `--model=tag`; defaults `rationale-cache` and `gemma4:26b`; `scripts/demo.sh check --provider=foundry-local` checks `qwen2.5-14b`). If entries are missing, let the hosts finish (on Ctrl+C a host waits for pending model calls, up to `Llm__ShutdownTimeoutSeconds`, and logs what it could not write) and play once more. Any change to the scenario or a prompt version invalidates cached texts; the check notices that.

The check also lists the **preset answers** of Ask (increment 27, prompt `ask/v1`; 50 for the main scenario, 34 for the methane scenario): every preset question on every line the activity column offers at the end of the run. An answer's key covers the question and the evidence text, including the agents' rationale texts, so the kernel plays with the texts the cache holds and the answers come second: `dotnet run --project src/Bahamut.Web -- --fill-answers [--scenario=name]` writes the missing ones with the model (about 15 s; exit code 2 if an answer failed the grounding check and is not cached). `scripts/demo.sh prerun` does both. Free questions are cached when asked, never required. Ask's timeout is `Ask__TimeoutSeconds` (default 8) in the web host, which reads the same `Llm` settings (`src/Bahamut.Web/appsettings.json`).

Configuration via environment variables: `NATS_URL`, `BAHAMUT_RATIONALE_CACHE`.

LLM settings live in the `Llm` section of `src/Bahamut.Agents.SafetyRisk/appsettings.json` and can be overridden with environment variables:

| Setting | Environment variable | Default |
| --- | --- | --- |
| Provider | `Llm__Provider` | `ollama`; or `foundry-local` (decision 0023) |
| Model (also the cache's model tag) | `Llm__Model` | `gemma4:26b`; `scripts/demo.sh --provider=foundry-local` uses `gemma-4-e2b-it` |
| Endpoint (Ollama only) | `Llm__Endpoint` | `http://localhost:11434/` |
| Model download directory (Foundry Local only) | `Llm__ModelCacheDir` | the SDK default, `~/.bahamut/cache/models` |
| Seed | `Llm__Seed` | `42` |
| Request timeout | `Llm__TimeoutSeconds` | `120` |
| Wait for pending model calls on shutdown | `Llm__ShutdownTimeoutSeconds` | `120` |

If the model is unreachable, times out, or returns an empty or truncated answer, nothing is cached and the next run shows the template text again.

### Foundry Local (decision 0023)

With `Llm__Provider=foundry-local` the hosts run the model in-process through the Foundry Local SDK (`Microsoft.AI.Foundry.Local`), behind an `IChatClient` adapter in `Bahamut.Llm` (the SDK has none of its own). The SDK's shared-host mode lets the four agent hosts and the web UI use one native host (`foundry-local-host`), so the model is loaded once; it exits a few seconds after its last client. The hosts never download: a model that is not downloaded fails the call and the template text shows. `scripts/demo.sh prerun --provider=foundry-local` downloads it first (`Bahamut.Web --prepare-model`: the WebGPU variant on a Mac, about 7 GB for `gemma-4-e2b-it`, then one test question); `--prepare-model --check-only` only reports whether it is downloaded. Each model has its own cache entries (the model tag is part of the key), so a new model needs its own `prerun`. The live evaluation runs against it with `BAHAMUT_LIVE_LLM=1 Llm__Provider=foundry-local Llm__Model=qwen2.5-14b`.

## Rationale prompts and quality

- **Versioned prompts:** each agent's rationale prompt lives in a template file, e.g. `src/Bahamut.Agents/Prompts/safety-risk.prompt.txt` (embedded in the assembly). Its header carries `name` and `version`; bump the version whenever the text changes. A test pins the hash of each released prompt text, so an edit without a version bump fails CI.
- **Cache key:** `rationale-cache/{model}-{promptVersion}-{inputHash}.json`. A new prompt version never serves text written for an older prompt; after a bump, play the scenario once and run `--check-cache`.
- **Rubric** (`RationaleRubric`, deterministic): at most three sentences and 90 words; no numbers, times or identifiers that are not in the facts; no safety actions beyond the recommendation; no directive wording ("should", "must"); names at least two signals and links them with an interaction cue.
- **Ask (increment 27):** `src/Bahamut.Presentation/Prompts/ask.prompt.txt` (`ask/v1`, pinned like the others) over the selected output, its own explanation (an agent's rationale, or a safety-layer rule in words), what a person's decision on it does, and its evidence chain in the control room's plain words, oldest first (same-time events ordered by text, so a live run asks what the kernel derived). The answer must pass a deterministic grounding check (`AnswerGrounding`, run through `LocalEvaluator`) before it is shown or cached: at most four sentences and 110 words; every number, time and name (zone, node, truck, crew, fan, agent) in the evidence; no directive wording or imperatives ("you should approve", "Approve the repair."); no codes, ids or scores. A failed check shows the template answer, labelled "the model's answer did not match the evidence", and caches nothing.
- **Evaluation set:** the main scenario's recommendation plus two variants (strong seismic event without blast; all signals at TARP red). In CI, recorded gemma4:26b reference rationales run through the rubric via Agent Framework's `LocalEvaluator`. Against the live model (opt-in):

```bash
BAHAMUT_LIVE_LLM=1 dotnet test -- --filter-method "*Live_model*" --report-xunit-trx
```

Temperature 0 and a fixed seed keep the wording close but not always byte-identical across runs (observed with gemma4:26b on Ollama's MLX runner). The rationale cache is what makes stage runs byte-identical, so pre-generate it before a show.
