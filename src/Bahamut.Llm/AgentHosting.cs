using Bahamut.Agents.Core;
using Bahamut.Contracts.Messaging;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

namespace Bahamut.Llm;

/// <summary>
/// Shared setup for agent hosts: configuration (appsettings.json next to the host, overridden by
/// environment variables such as <c>Llm__Model</c>), the rationale provider chain
/// (cache, Agent Framework, template fallback) and the run loop. <c>--no-llm</c> uses template text only.
/// </summary>
public sealed class AgentHosting : IDisposable
{
    private readonly IChatClient? chatClient;

    private AgentHosting(IRationaleProvider rationale, IChatClient? chatClient, string description)
    {
        Rationale = rationale;
        this.chatClient = chatClient;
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
        var rationale = new CachedRationaleProvider(
            cacheDir,
            llm.Model,
            new AgentFrameworkRationaleProvider(chatClient, llm.Model, llm.Seed),
            template,
            log);
        return new AgentHosting(rationale, chatClient, $"{llm.Provider} model {llm.Model} at {llm.Endpoint} (seed {llm.Seed}), cache {cacheDir}");
    }

    /// <summary>Runs the agent on the bus until Ctrl+C.</summary>
    public static async Task RunAsync<TState>(IAgent<TState> agent, string[] args, Func<CancellationToken, Task<IEventBus>> connect)
    {
        ArgumentNullException.ThrowIfNull(connect);
        using var hosting = Create(args, Console.Out);
        Console.WriteLine($"[rationale] {hosting.Description}");

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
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
    }

    public void Dispose() => chatClient?.Dispose();
}
