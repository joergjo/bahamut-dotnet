using Bahamut.Agents.Core;
using Bahamut.Contracts;
using Bahamut.Demo.Kernel;
using Bahamut.Llm;
using Bahamut.Scenario;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

namespace Bahamut.Tests;

/// <summary>Decision 0007: the model never delays a decision; it fills the rationale cache in the background.</summary>
public class RationaleTimingTests
{
    private const string Model = "gemma4:26b";

    private static readonly RationaleRequest Request =
        new("sha256:abc", "Explain why section-4 is at orange.", "Template text for section-4.", "test/v1");

    [Fact]
    public async Task Kernel_run_with_a_slow_model_publishes_every_decision_before_the_model_answers_then_fills_the_cache()
    {
        var ct = TestContext.Current.CancellationToken;
        await WithCacheDirectory(async dir =>
        {
            var client = new SlowChatClient("From the model.");
            using var rationale = Background(dir, client);

            // The model is blocked: the run still completes, identical to the golden log (template text).
            var first = await new DemoKernel(DemoComponents.Create(rationale))
                .RunAsync(ScenarioCompiler.Schedule(BuiltInScenarios.SeismicAfterBlast()), ct);
            var golden = await File.ReadAllTextAsync(Path.Combine(TestPaths.RepositoryRoot(), "tests", "golden", "seismic-after-blast.jsonl"), ct);
            Assert.Equal(golden, EventLog.ToJsonLines(first));
            Assert.Equal(19, rationale.Pending); // 14, the advice to truck-d (increment 26b), act 6's three routes and truck-d's second advice (increment 37)
            Assert.False(Directory.Exists(dir) && Directory.EnumerateFiles(dir).Any());

            client.Release();
            Assert.Empty(await rationale.DrainAsync(TimeSpan.FromSeconds(10)));
            Assert.Equal(19, Directory.EnumerateFiles(dir).Count());
            Assert.Empty(Rationales((await RationaleCacheCheck.RunAsync(BuiltInScenarios.SeismicAfterBlast(), dir, Model, ct)).Missing));

            // The next run (the show) plays the model's text from the cache; decisions are unchanged.
            var callsBefore = client.Calls;
            using var replay = Background(dir, client);
            var second = await new DemoKernel(DemoComponents.Create(replay))
                .RunAsync(ScenarioCompiler.Schedule(BuiltInScenarios.SeismicAfterBlast()), ct);
            Assert.Equal(callsBefore, client.Calls);
            Assert.Equal(first.Select(e => (e.Id, e.Subject)), second.Select(e => (e.Id, e.Subject)));
            var texts = second.Where(e => e.Payload.TryGetProperty("rationale", out var r) && r.ValueKind == System.Text.Json.JsonValueKind.Object)
                .Select(e => e.Payload.GetProperty("rationale").GetProperty("text").GetString())
                .ToList();
            Assert.Equal(24, texts.Count); // nineteen rationales (with act 6, increment 37); the envelope copies four onto fleet.cmd.approved (the stops in acts 3 and 5, act 6's two approved routes) and one onto maint.window.booked (act 2, increment 23)
            Assert.All(texts, t => Assert.Equal("From the model.", t));
        });
    }

    [Fact]
    public async Task Cache_miss_returns_the_template_at_once_and_starts_one_model_call_per_key()
    {
        await WithCacheDirectory(async dir =>
        {
            var client = new SlowChatClient("From the model.");
            using var rationale = Background(dir, client);

            var first = await rationale.GetAsync(Request, TestContext.Current.CancellationToken);
            var again = await rationale.GetAsync(Request, TestContext.Current.CancellationToken);

            Assert.Equal(("template", Request.FallbackText), (first.Model, first.Text));
            Assert.Equal(first, again);
            Assert.Equal(1, rationale.Pending);

            client.Release();
            Assert.Empty(await rationale.DrainAsync(TimeSpan.FromSeconds(10)));
            Assert.Equal(1, client.Calls);
            var cached = await rationale.GetAsync(Request, TestContext.Current.CancellationToken);
            Assert.Equal((Model, "From the model."), (cached.Model, cached.Text));
        });
    }

    [Fact]
    public async Task Shutdown_waits_for_a_pending_model_call()
    {
        await WithCacheDirectory(async dir =>
        {
            var client = new SlowChatClient("From the model.");
            using var rationale = Background(dir, client);
            await rationale.GetAsync(Request, TestContext.Current.CancellationToken);

            var draining = rationale.DrainAsync(TimeSpan.FromSeconds(30));
            await Task.Delay(50, TestContext.Current.CancellationToken);
            Assert.False(draining.IsCompleted);

            client.Release();
            Assert.Empty(await draining);
            Assert.Single(Directory.EnumerateFiles(dir));
        });
    }

    [Fact]
    public async Task Shutdown_timeout_cancels_the_call_and_reports_what_was_not_written()
    {
        await WithCacheDirectory(async dir =>
        {
            var client = new SlowChatClient("never");
            var log = new StringWriter();
            using var rationale = Background(dir, client, log);
            await rationale.GetAsync(Request, TestContext.Current.CancellationToken);

            var missing = await rationale.DrainAsync(TimeSpan.FromMilliseconds(50));

            var file = Assert.Single(missing);
            Assert.EndsWith(".json", file, StringComparison.Ordinal);
            Assert.Contains($"not written: {file}", log.ToString(), StringComparison.Ordinal);
            Assert.True(client.Cancelled);
            Assert.False(File.Exists(file));
            Assert.Equal(0, rationale.Pending);

            // After shutdown began, misses get the template and start no new call.
            await rationale.GetAsync(Request with { InputHash = "sha256:def" }, TestContext.Current.CancellationToken);
            Assert.Equal(0, rationale.Pending);
        });
    }

    [Fact]
    public async Task A_failed_or_truncated_background_answer_is_never_cached()
    {
        await WithCacheDirectory(async dir =>
        {
            foreach (var client in new[] { new SlowChatClient("   "), new SlowChatClient("Section-4 is at", ChatFinishReason.Length), new SlowChatClient(new HttpRequestException("refused")) })
            {
                var log = new StringWriter();
                using var rationale = Background(dir, client, log);
                Assert.Equal("template", (await rationale.GetAsync(Request, TestContext.Current.CancellationToken)).Model);
                client.Release();

                // The call may already have failed before the drain looks; either way nothing is written.
                await rationale.DrainAsync(TimeSpan.FromSeconds(10));
                Assert.Equal(0, rationale.Pending);
                Assert.Contains("nothing cached", log.ToString(), StringComparison.Ordinal);
            }

            Assert.False(Directory.Exists(dir) && Directory.EnumerateFiles(dir).Any());
        });
    }

    // ---- Cache check -----------------------------------------------------------------------------

    [Fact]
    public async Task Cache_check_derives_the_expected_rationales_from_a_kernel_run()
    {
        await WithCacheDirectory(async dir =>
        {
            var report = await RationaleCacheCheck.RunAsync(BuiltInScenarios.SeismicAfterBlast(), dir, Model, TestContext.Current.CancellationToken);

            Assert.False(report.Complete);
            Assert.Equal(19, Rationales(report.Missing).Count);
            Assert.Equal(
                [("fleet-advice", 2), ("fleet-dispatch", 13), ("maintenance", 2), ("safety-risk", 1), ("shift-planning", 1)],
                Rationales(report.Entries).GroupBy(e => e.PromptVersion.Split('/', '_', '@')[0]).Select(g => (g.Key, g.Count())).OrderBy(g => g.Key, StringComparer.Ordinal));
            Assert.All(report.Entries, e => Assert.StartsWith(Path.Combine(dir, "gemma4_26b-"), e.File, StringComparison.Ordinal));
        });
    }

    [Fact]
    public async Task Cache_check_counts_unreadable_or_empty_entries_as_missing()
    {
        var ct = TestContext.Current.CancellationToken;
        await WithCacheDirectory(async dir =>
        {
            var entries = Rationales((await RationaleCacheCheck.RunAsync(BuiltInScenarios.SeismicAfterBlast(), dir, Model, ct)).Entries);
            Directory.CreateDirectory(dir);
            foreach (var entry in entries)
            {
                await File.WriteAllTextAsync(entry.File, """{"text":"Cached.","model":"gemma4:26b","promptHash":"sha256:x"}""", ct);
            }

            Assert.Empty(Rationales((await RationaleCacheCheck.RunAsync(BuiltInScenarios.SeismicAfterBlast(), dir, Model, ct)).Missing));
            Assert.NotEmpty(Rationales((await RationaleCacheCheck.RunAsync(BuiltInScenarios.SeismicAfterBlast(), dir, "llama3.2", ct)).Missing));

            await File.WriteAllTextAsync(entries[0].File, "not json", ct);
            await File.WriteAllTextAsync(entries[1].File, """{"text":" ","model":"gemma4:26b","promptHash":"sha256:x"}""", ct);
            var report = await RationaleCacheCheck.RunAsync(BuiltInScenarios.SeismicAfterBlast(), dir, Model, ct);
            Assert.Equal([entries[0].File, entries[1].File], Rationales(report.Missing).Select(e => e.File));
        });
    }

    [Fact]
    public void Shutdown_timeout_is_read_from_the_Llm_section()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Llm:ShutdownTimeoutSeconds"] = "15" })
            .Build();

        Assert.Equal(TimeSpan.FromSeconds(15), LlmOptions.FromConfiguration(configuration).ShutdownTimeout);
        Assert.Equal(TimeSpan.FromMinutes(2), new LlmOptions().ShutdownTimeout);
    }

    // ---- Helpers ---------------------------------------------------------------------------------

    // The agents' rationales; since increment 27 the check also lists the preset answers (AskTests).
    private static List<RationaleCacheEntry> Rationales(IEnumerable<RationaleCacheEntry> entries) => [.. entries.Where(e => !e.IsAnswer)];

    private static BackgroundRationaleProvider Background(string dir, IChatClient client, TextWriter? log = null)
    {
        var template = new TemplateRationaleProvider();
        var cache = new CachedRationaleProvider(dir, Model, new AgentFrameworkRationaleProvider(client, Model, seed: 42), template, log);
        return new BackgroundRationaleProvider(cache, template, log);
    }

    private static async Task WithCacheDirectory(Func<string, Task> test)
    {
        var dir = Path.Combine(Path.GetTempPath(), "bahamut-timing-cache-" + Guid.NewGuid().ToString("N"));
        try
        {
            await test(dir);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    /// <summary>A model that answers only after <see cref="Release"/> and honours cancellation.</summary>
    private sealed class SlowChatClient : IChatClient
    {
        private readonly TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly string? answer;
        private readonly ChatFinishReason finishReason = ChatFinishReason.Stop;
        private readonly Exception? failure;
        private int calls;

        public SlowChatClient(string answer, ChatFinishReason? finishReason = null)
        {
            this.answer = answer;
            this.finishReason = finishReason ?? ChatFinishReason.Stop;
        }

        public SlowChatClient(Exception failure) => this.failure = failure;

        public int Calls => Volatile.Read(ref calls);

        public bool Cancelled { get; private set; }

        public void Release() => gate.TrySetResult();

        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref calls);
            try
            {
                await gate.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Cancelled = true;
                throw;
            }

            if (failure is not null)
            {
                throw failure;
            }

            return new ChatResponse(new ChatMessage(ChatRole.Assistant, answer)) { FinishReason = finishReason };
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Rationales are not streamed.");

        public object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

        public void Dispose()
        {
        }
    }
}
