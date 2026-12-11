using Bahamut.Agents.Core;
using Bahamut.Contracts.Messaging;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

namespace Bahamut.Llm;

/// <summary>
/// Shared setup for agent hosts: configuration (appsettings.json next to the host, overridden by
/// environment variables such as <c>Llm__Model</c>), the rationale provider chain
/// (cache, template now and Agent Framework in the background, decision 0007) and the run loop.
/// <c>--no-llm</c> uses template text only.
/// </summary>
public sealed class AgentHosting : IDisposable
{
    private readonly IChatClient? chatClient;
    private readonly BackgroundRationaleProvider? background;
    private readonly TimeSpan shutdownTimeout;

    private AgentHosting(IRationaleProvider rationale, IChatClient? chatClient, string description, TimeSpan shutdownTimeout = default)
    {
        Rationale = rationale;
        this.chatClient = chatClient;
        background = rationale as BackgroundRationaleProvider;
        this.shutdownTimeout = shutdownTimeout;
        Description = description;
    }

    public IRationaleProvider Rationale { get; }

    public string Description { get; }

    public static string NatsUrl => Environment.GetEnvironmentVariable("NATS_URL") ?? "nats://localhost:4222";

    public static AgentHosting Create(string[] args, TextWriter log)
    {
        ArgumentNullException.ThrowIfNull(args);
        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true)
            .AddEnvironmentVariables()
            .Build();

        var template = new TemplateRationaleProvider();
        if (args.Contains("--no-llm"))
        {
            return new AgentHosting(template, null, "template text only (--no-llm)");
        }

        var llm = LlmOptions.FromConfiguration(configuration);
        var cacheDir = Environment.GetEnvironmentVariable("BAHAMUT_RATIONALE_CACHE") ?? "rationale-cache";
        var chatClient = ChatClientFactory.Create(llm);
        var cache = new CachedRationaleProvider(
            cacheDir,
            llm.Model,
            new AgentFrameworkRationaleProvider(chatClient, llm.Model, llm.Seed),
            template,
            log);
        var rationale = new BackgroundRationaleProvider(cache, template, log);
        return new AgentHosting(
            rationale,
            chatClient,
            $"{llm.Provider} model {llm.Model} {Where(llm)} (seed {llm.Seed}), cache {cacheDir}; cache misses publish template text and fill the cache in the background",
            llm.ShutdownTimeout);
    }

    private static string Where(LlmOptions llm) =>
        llm.Provider.Equals(ChatClientFactory.FoundryLocal, StringComparison.OrdinalIgnoreCase) ? "in the shared Foundry Local host" : $"at {llm.Endpoint}";

    /// <summary>
    /// Waits up to the configured shutdown timeout (<c>Llm:ShutdownTimeoutSeconds</c>) for model calls
    /// still filling the cache and returns the cache files that were not written.
    /// </summary>
    public Task<IReadOnlyList<string>> DrainAsync() =>
        background?.DrainAsync(shutdownTimeout) ?? Task.FromResult<IReadOnlyList<string>>([]);

    /// <summary>
    /// Runs the agent on the bus until Ctrl+C, then waits for pending background rationale calls
    /// (a second Ctrl+C ends the process at once).
    /// </summary>
    public static async Task RunAsync<TState>(IAgent<TState> agent, string[] args, Func<CancellationToken, Task<IEventBus>> connect)
    {
        ArgumentNullException.ThrowIfNull(connect);
        using var hosting = Create(args, Console.Out);
        Console.WriteLine($"[rationale] {hosting.Description}");

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            if (cts.IsCancellationRequested)
            {
                return;
            }

            e.Cancel = true;
            cts.Cancel();
        };

        await using var bus = await connect(cts.Token);
        try
        {
            await new AgentHost<TState>(agent, bus, hosting.Rationale, Console.Out).RunAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            // Ctrl+C
        }

        await hosting.DrainAsync();
    }

    public void Dispose()
    {
        background?.Dispose();
        chatClient?.Dispose();
    }
}
