using Bahamut.Agents.Core;
using Bahamut.Agents.SafetyRisk;
using Bahamut.Bus.Nats;
using Bahamut.Llm;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

// LLM settings come from appsettings.json, overridable by environment variables
// (e.g. Llm__Model, Llm__Endpoint). "--no-llm" uses template text only.
var configuration = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: true)
    .AddEnvironmentVariables()
    .Build();

var natsUrl = Environment.GetEnvironmentVariable("NATS_URL") ?? "nats://localhost:4222";
var cacheDir = Environment.GetEnvironmentVariable("BAHAMUT_RATIONALE_CACHE") ?? "rationale-cache";
var useLlm = !args.Contains("--no-llm");
var llm = LlmOptions.FromConfiguration(configuration);

var template = new TemplateRationaleProvider();
using IChatClient? chatClient = useLlm ? ChatClientFactory.Create(llm) : null;
IRationaleProvider rationale = chatClient is not null
    ? new CachedRationaleProvider(
        cacheDir,
        llm.Model,
        new AgentFrameworkRationaleProvider(chatClient, llm.Model, llm.Seed),
        template,
        Console.Out)
    : template;
Console.WriteLine(useLlm
    ? $"[rationale] {llm.Provider} model {llm.Model} at {llm.Endpoint} (seed {llm.Seed}), cache {cacheDir}"
    : "[rationale] template text only (--no-llm)");

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

await using var bus = await NatsEventBus.ConnectAsync(natsUrl, "bahamut-safety-risk", cts.Token);
var host = new AgentHost<SafetyRiskState>(new SafetyRiskAgent(), bus, rationale, Console.Out);

try
{
    await host.RunAsync(cts.Token);
}
catch (OperationCanceledException)
{
    // Ctrl+C
}
