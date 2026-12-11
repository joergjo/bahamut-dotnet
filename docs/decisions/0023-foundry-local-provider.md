# 0023 · Foundry Local as a second LLM provider

Status: accepted · Date: 2026-12-11 (branch `foundrylocal`)

## Context

Decision 0001 asks for an LLM provider that can be swapped "with one new factory branch and configuration". Ollama was the only provider. Microsoft Foundry Local runs models on the device like Ollama, but in-process through an SDK (`Microsoft.AI.Foundry.Local`, 2.5.0) rather than over HTTP. The SDK chooses a hardware variant of each model, downloads it to a local cache and runs it with ONNX Runtime (WebGPU on a Mac). The SDK has no `IChatClient`; it brings its own `ChatSession`, `Request` and `Response` types over a native library.

The demo has five processes that call the model: four agent hosts (background rationale calls, decision 0007) and the web UI (Ask, increment 27). Ollama serves them all from one server process. An in-process runtime would load the model five times.

## Decision

- **Provider key `foundry-local`** in `ChatClientFactory`. Ollama stays the default; Foundry Local is chosen with `Llm__Provider=foundry-local` (and `scripts/demo.sh --provider=foundry-local`, which also sets the default model `qwen2.5-14b`; see the implementation notes for why not `gpt-oss-20b`).
- **An adapter, not a second transport:** `FoundryLocalChatClient` implements `IChatClient` over the SDK's native `ChatSession`. The SDK's optional OpenAI-compatible web service was not used: it would add the OpenAI packages, a port and a question of which of five processes owns the service.
- **One shared native host:** the SDK's `UseSharedHost` mode routes execution through one `foundry-local-host` process that the first caller starts and later ones join; the model is loaded once. Disposing a client releases only that client; the host exits a few seconds after its last client. `scripts/demo.sh` does not count the host as a foreign Bahamut process.
- **Stateless calls as before (0001):** a fresh `ChatSession` per call; instructions as the system message; temperature 0 with sampling off (greedy), the seed and the output limit from `ChatOptions`. Tools, tool results and non-text content are rejected. Only the answer's text items are returned, never reasoning items. The SDK's finish reason maps to `ChatFinishReason`, so a truncated answer is still a failure and never cached.
- **Reasoning:** reasoning models cannot always switch reasoning off. For `ReasoningEffort.None` the adapter asks for `reasoning_effort: low` (an untyped request option), so hidden reasoning leaves room for the answer within the output limit; a model without reasoning ignores it.
- **Variant choice:** a downloaded variant first (WebGPU before CPU). Otherwise, on Windows the SDK's own choice; elsewhere WebGPU, then CPU. The catalog's default variant on a Mac was CUDA, NPU or TensorRT for most models (`gpt-oss-20b`: CUDA; `qwen2.5-14b`: TensorRT), which cannot run there.
- **One model call at a time on the machine:** the adapter holds an exclusive lock on `~/.bahamut/model-call.lock` (and a semaphore inside the process) for the duration of each request; waiting for it counts against the call's timeout. See the implementation notes for why.
- **Download only before the show:** the hosts never download. A model that is not downloaded fails the call, and the template text shows (as with Ollama not running). `Bahamut.Web --prepare-model` downloads the model, loads it and asks one question the way a rationale call does; `--check-only` only reports whether it is downloaded. `scripts/demo.sh prerun --provider=foundry-local` runs it first.
- **Where provider types may appear:** 0001 allowed provider-specific types only in `ChatClientFactory`. They may now also appear in the provider's adapter files next to it in `Bahamut.Llm` (`FoundryLocal*.cs`); the test that guards the boundary says so. Callers still see only `IChatClient`; `FoundryLocalModel.PrepareAsync` turns SDK errors into `InvalidOperationException`.

## Consequences

- The cache key's model tag is the model alias, so `qwen2.5-14b` texts sit next to the `gemma4:26b` ones; each model needs its own `prerun`, and `check` and `start` must use the same provider.
- The SDK brings a native runtime (`Microsoft.AI.Foundry.Local.Runtime`, with the host executable per platform) into every host's build output.
- The first call after the host starts loads the model. Agents call in the background, so only Ask can notice: with an empty cache, a typed question right after `start` may exceed Ask's 8 s and show the template answer, as with a cold Ollama.

## Implementation notes (2026-12-11)

- **gpt-oss-20b does not load.** It was the first choice. Its WebGPU variant (`gpt-oss-20b-generic-gpu:1`, 12 GB) downloaded, but runtime 2.5.0 failed in `LoadAsync` with "Invalid Harmony control-token or EOS configuration" (`genai_model_instance.cc`), with and without the shared host and before any request: the runtime or the catalog entry, not the adapter. It was removed from the cache. Try again with a later SDK.
- **qwen2.5-14b works.** WebGPU variant `qwen2.5-14b-instruct-generic-gpu:4`, 8.8 GB on disk. `--prepare-model` on an M4 Max: the test question answered in 21.4 s including loading the model, finish reason stop, 75 tokens in and 51 out, well inside the 400-token limit. The `reasoning_effort` option is accepted.
- The SDK's `Configuration.ModelCacheDir` is init-only; the default with `AppName = "bahamut"` is `~/.bahamut/cache/models`. `RemoveFromCacheAsync` leaves an empty variant directory behind.
- The shared host (`foundry-local-host`) runs from the first caller's build output (`runtimes/osx-arm64/native/`), so its command line contains `Bahamut.Web` or `Bahamut.Agents.*`; `scripts/demo.sh` leaves it out of its check for foreign Bahamut processes and shows it in `status`.
- **Parallel calls are pathologically slow.** On the M4 Max (WebGPU), one request takes 1.4 to 2.4 s after loading (about 22 s), but four at once took 50 to 57 s each, with or without the shared host. The first `prerun` therefore lost 16 of 19 rationales to the 120 s timeout (`OperationCanceledException`): Fleet Dispatch alone sends about ten at once. With the call lock, four processes at once finish in 25 to 31 s including the load, and `prerun` caches 19 of 19 rationales without a failure.
- **Preset answers:** 68 of 70 pass the grounding check with `qwen2.5-14b`. Two fail every time, because greedy decoding repeats the same answer: "Withdraw everyone from section-4 · Why was this needed?" quotes the score 0.90, and "No safe route for truck-c · What is this based on?" says "three routes", which the evidence does not count. Both show the template answer on stage; the rehearsal checklist already says to pick another preset then.
- One shared host served all four agents in `prerun` (5.3 GB resident, started from Fleet Dispatch's build output). `start` with a complete cache starts no host, because nobody calls the model.
