using Bahamut.Agents.Core;
using Bahamut.Agents.SafetyRisk;
using Bahamut.Bus.Nats;

// Configuration via environment variables; "--no-llm" uses template text only.
var natsUrl = Environment.GetEnvironmentVariable("NATS_URL") ?? "nats://localhost:4222";
var ollamaUrl = Environment.GetEnvironmentVariable("OLLAMA_URL") ?? "http://localhost:11434/";
var model = Environment.GetEnvironmentVariable("BAHAMUT_MODEL") ?? "gemma4:26b";
var cacheDir = Environment.GetEnvironmentVariable("BAHAMUT_RATIONALE_CACHE") ?? "rationale-cache";
var useLlm = !args.Contains("--no-llm");

var template = new TemplateRationaleProvider();
IRationaleProvider rationale = useLlm
    ? new CachedRationaleProvider(
        cacheDir,
        model,
        new OllamaRationaleProvider(new HttpClient { BaseAddress = new Uri(ollamaUrl), Timeout = TimeSpan.FromMinutes(2) }, model),
        template,
        Console.Out)
    : template;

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
