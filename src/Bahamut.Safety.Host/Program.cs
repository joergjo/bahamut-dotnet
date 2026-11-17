using Bahamut.Bus.Nats;
using Bahamut.Contracts.Messaging;
using Bahamut.Safety.ExclusionZone;

// The deterministic safety layer on the bus. No LLM, no kill-switch; configuration: NATS_URL.
var natsUrl = Environment.GetEnvironmentVariable("NATS_URL") ?? "nats://localhost:4222";

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

await using var bus = await NatsEventBus.ConnectAsync(natsUrl, "bahamut-safety", cts.Token);
Console.WriteLine($"[{ExclusionZoneController.ComponentName}] listening on {string.Join(", ", ExclusionZoneRules.WorldSubjects)}");

try
{
    await new ComponentHost(new ExclusionZoneController(), bus, Console.Out).RunAsync(cts.Token);
}
catch (OperationCanceledException)
{
    // Ctrl+C
}
