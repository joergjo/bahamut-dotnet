using Bahamut.Agents.Core;
using Bahamut.Contracts;
using Bahamut.Llm;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

namespace Bahamut.Tests;

public class LlmRationaleTests
{
    private static readonly RationaleRequest Request =
        new("sha256:abc", "Explain why section-4 is at orange.", "Template text for section-4.", "test/v1");

    [Fact]
    public async Task Provider_sends_temperature_zero_seed_and_prompt_and_returns_text_with_model_tag()
    {
        var client = new FakeChatClient("  Section-4 combines a recent blast with a seismic event.  ");
        var provider = new AgentFrameworkRationaleProvider(client, "gemma4:26b", seed: 4711);

        var rationale = await provider.GetAsync(Request, TestContext.Current.CancellationToken);

        Assert.Equal("Section-4 combines a recent blast with a seismic event.", rationale.Text);
        Assert.Equal("gemma4:26b", rationale.Model);
        Assert.Equal(Hashing.Sha256(Request.Prompt), rationale.PromptHash);

        var call = Assert.Single(client.Calls);
        Assert.Equal(0f, call.Options?.Temperature);
        Assert.Equal(4711L, call.Options?.Seed);
        Assert.Equal(AgentFrameworkRationaleProvider.MaxOutputTokens, call.Options?.MaxOutputTokens);
        Assert.Equal(ReasoningEffort.None, call.Options?.Reasoning?.Effort);
        Assert.True(call.Options?.Tools is null || call.Options.Tools.Count == 0);
        var user = Assert.Single(call.Messages, m => m.Role == ChatRole.User);
        Assert.Equal(Request.Prompt, user.Text);
        Assert.True(
            call.Options?.Instructions == AgentFrameworkRationaleProvider.Instructions ||
            call.Messages.Any(m => m.Role == ChatRole.System && m.Text == AgentFrameworkRationaleProvider.Instructions),
            "The fixed instructions must be sent with every call.");
    }

    [Fact]
    public async Task Provider_is_stateless_between_calls()
    {
        var client = new FakeChatClient("text");
        var provider = new AgentFrameworkRationaleProvider(client, "gemma4:26b", seed: 42);
        var second = Request with { InputHash = "sha256:def", Prompt = "Explain why section-1 is green." };

        await provider.GetAsync(Request, TestContext.Current.CancellationToken);
        await provider.GetAsync(second, TestContext.Current.CancellationToken);

        Assert.Equal(2, client.Calls.Count);
        var secondCall = client.Calls[1];
        Assert.DoesNotContain(secondCall.Messages, m => m.Text.Contains(Request.Prompt, StringComparison.Ordinal));
        Assert.DoesNotContain(secondCall.Messages, m => m.Role == ChatRole.Assistant);
        Assert.Equal(second.Prompt, Assert.Single(secondCall.Messages, m => m.Role == ChatRole.User).Text);
    }

    [Fact]
    public async Task Failing_model_falls_back_to_template_and_is_not_cached()
    {
        await WithCacheDirectory(async dir =>
        {
            var failures = new Exception[]
            {
                new HttpRequestException("connection refused"),
                new TaskCanceledException("HttpClient timeout"),
                new InvalidOperationException("model not found"),
            };

            foreach (var failure in failures)
            {
                var provider = new CachedRationaleProvider(
                    dir,
                    "gemma4:26b",
                    new AgentFrameworkRationaleProvider(new FakeChatClient(failure), "gemma4:26b", seed: 42),
                    new TemplateRationaleProvider());

                var rationale = await provider.GetAsync(Request, TestContext.Current.CancellationToken);

                Assert.Equal(Request.FallbackText, rationale.Text);
                Assert.Equal("template", rationale.Model);
            }

            Assert.False(Directory.Exists(dir) && Directory.EnumerateFiles(dir).Any());
        });
    }

    [Fact]
    public async Task Empty_model_answer_falls_back_to_template_and_is_not_cached()
    {
        await WithCacheDirectory(async dir =>
        {
            var provider = new CachedRationaleProvider(
                dir,
                "gemma4:26b",
                new AgentFrameworkRationaleProvider(new FakeChatClient("   "), "gemma4:26b", seed: 42),
                new TemplateRationaleProvider());

            var rationale = await provider.GetAsync(Request, TestContext.Current.CancellationToken);

            Assert.Equal(Request.FallbackText, rationale.Text);
            Assert.False(Directory.Exists(dir) && Directory.EnumerateFiles(dir).Any());
        });
    }

    [Fact]
    public async Task Truncated_model_answer_falls_back_to_template_and_is_not_cached()
    {
        await WithCacheDirectory(async dir =>
        {
            var provider = new CachedRationaleProvider(
                dir,
                "gemma4:26b",
                new AgentFrameworkRationaleProvider(new FakeChatClient("Section-4 is at orange because", ChatFinishReason.Length), "gemma4:26b", seed: 42),
                new TemplateRationaleProvider());

            var rationale = await provider.GetAsync(Request, TestContext.Current.CancellationToken);

            Assert.Equal(Request.FallbackText, rationale.Text);
            Assert.False(Directory.Exists(dir) && Directory.EnumerateFiles(dir).Any());
        });
    }

    [Fact]
    public async Task Model_answer_is_cached_and_replayed_without_calling_the_model_again()
    {
        await WithCacheDirectory(async dir =>
        {
            var client = new FakeChatClient("From the model.");
            var provider = new CachedRationaleProvider(
                dir,
                "gemma4:26b",
                new AgentFrameworkRationaleProvider(client, "gemma4:26b", seed: 42),
                new TemplateRationaleProvider());

            var first = await provider.GetAsync(Request, TestContext.Current.CancellationToken);
            var second = await provider.GetAsync(Request, TestContext.Current.CancellationToken);

            Assert.Equal(first, second);
            Assert.Equal("gemma4:26b", second.Model);
            Assert.Single(client.Calls);
        });
    }

    [Fact]
    public async Task Caller_cancellation_is_not_swallowed_by_the_fallback()
    {
        await WithCacheDirectory(async dir =>
        {
            using var cts = new CancellationTokenSource();
            await cts.CancelAsync();
            var provider = new CachedRationaleProvider(
                dir,
                "gemma4:26b",
                new AgentFrameworkRationaleProvider(new FakeChatClient("text"), "gemma4:26b", seed: 42),
                new TemplateRationaleProvider());

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.GetAsync(Request, cts.Token));
        });
    }

    [Fact]
    public void Options_are_read_from_the_Llm_configuration_section()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Llm:Provider"] = "ollama",
                ["Llm:Model"] = "llama3.2",
                ["Llm:Endpoint"] = "http://gpu-box:11434/",
                ["Llm:Seed"] = "7",
                ["Llm:TimeoutSeconds"] = "30",
            })
            .Build();

        var options = LlmOptions.FromConfiguration(configuration);

        Assert.Equal(new LlmOptions
        {
            Provider = "ollama",
            Model = "llama3.2",
            Endpoint = new Uri("http://gpu-box:11434/"),
            Seed = 7,
            Timeout = TimeSpan.FromSeconds(30),
        }, options);
        Assert.Equal(new LlmOptions(), LlmOptions.FromConfiguration(new ConfigurationBuilder().Build()));
    }

    [Fact]
    public void Factory_creates_an_ollama_chat_client_from_options_without_calling_the_model()
    {
        var options = new LlmOptions { Model = "gemma4:26b", Endpoint = new Uri("http://localhost:11434/") };

        using var client = ChatClientFactory.Create(options);

        var metadata = client.GetService<ChatClientMetadata>();
        Assert.NotNull(metadata);
        Assert.Equal("gemma4:26b", metadata.DefaultModelId);
        Assert.Equal(options.Endpoint, metadata.ProviderUri);
    }

    [Fact]
    public void Factory_rejects_unknown_providers()
    {
        // Microsoft Foundry (the cloud service) is not a provider yet; Foundry Local is (decision 0023).
        var ex = Assert.Throws<NotSupportedException>(() => ChatClientFactory.Create(new LlmOptions { Provider = "foundry" }));
        Assert.Contains("'foundry'", ex.Message, StringComparison.Ordinal);
        Assert.Contains(ChatClientFactory.Ollama, ex.Message, StringComparison.Ordinal);
        Assert.Contains(ChatClientFactory.FoundryLocal, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_the_factory_references_provider_specific_types()
    {
        string[] providerMarkers = ["OllamaSharp", "OllamaApiClient", "Microsoft.AI.Foundry.Local", "Azure.AI.", "Azure.Identity", "Microsoft.Agents.AI.Foundry", "Microsoft.Agents.AI.OpenAI"];
        var root = TestPaths.RepositoryRoot();
        var llm = Path.Combine(root, "src", "Bahamut.Llm");
        var factory = Path.Combine(llm, "ChatClientFactory.cs");

        // The factory, and the adapter files of a provider without its own IChatClient (Foundry Local, decision 0023).
        bool IsProviderFile(string f) => f == factory || (Path.GetDirectoryName(f) == llm && Path.GetFileName(f).StartsWith("FoundryLocal", StringComparison.Ordinal));
        var offenders = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !IsBuildOutput(f) && !IsProviderFile(f))
            .Where(f => providerMarkers.Any(File.ReadAllText(f).Contains))
            .Select(f => Path.GetRelativePath(root, f))
            .ToList();
        Assert.Empty(offenders);
        Assert.Contains("OllamaSharp", File.ReadAllText(factory), StringComparison.Ordinal);

        // Provider packages may only be referenced by the project that holds the factory.
        var projectsWithProviderPackages = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.csproj", SearchOption.AllDirectories)
            .Where(f => providerMarkers.Any(File.ReadAllText(f).Contains))
            .Select(Path.GetFileName)
            .ToList();
        Assert.Equal(["Bahamut.Llm.csproj"], projectsWithProviderPackages);
    }

    private static bool IsBuildOutput(string path) =>
        path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
        path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal);

    private static async Task WithCacheDirectory(Func<string, Task> test)
    {
        var dir = Path.Combine(Path.GetTempPath(), "bahamut-llm-cache-" + Guid.NewGuid().ToString("N"));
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

    private sealed record ChatCall(IReadOnlyList<ChatMessage> Messages, ChatOptions? Options);

    /// <summary>Records every request and answers with fixed text, or throws a fixed exception.</summary>
    private sealed class FakeChatClient : IChatClient
    {
        private readonly string? answer;
        private readonly ChatFinishReason finishReason;
        private readonly Exception? failure;

        public FakeChatClient(string answer, ChatFinishReason? finishReason = null)
        {
            this.answer = answer;
            this.finishReason = finishReason ?? ChatFinishReason.Stop;
        }

        public FakeChatClient(Exception failure) => this.failure = failure;

        public List<ChatCall> Calls { get; } = [];

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls.Add(new ChatCall(messages.ToList(), options?.Clone()));
            if (failure is not null)
            {
                throw failure;
            }

            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, answer)) { FinishReason = finishReason });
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
