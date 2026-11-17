using Bahamut.Bus.Nats;
using Bahamut.Scenario;
using Bahamut.Simulator;

// Usage: dotnet run --project src/Bahamut.Simulator -- [scenario.yaml] [--fast] [--no-pause]
//   --fast      publish everything without waiting (for tests and pre-generating rationale text)
//   --no-pause  ignore presenter pauses
var path = args.FirstOrDefault(a => !a.StartsWith("--")) ?? "scenarios/seismic-after-blast.yaml";
var fast = args.Contains("--fast");
var noPause = args.Contains("--no-pause") || fast;
var natsUrl = Environment.GetEnvironmentVariable("NATS_URL") ?? "nats://localhost:4222";

var scenario = ScenarioLoader.Load(path);
var items = ScenarioCompiler.Compile(scenario);
Console.WriteLine($"Scenario '{scenario.Scenario}' (seed {scenario.Seed}, x{scenario.TimeScale}): {items.Count} steps");

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

await using var bus = await NatsEventBus.ConnectAsync(natsUrl, "bahamut-simulator", cts.Token);

// The world (fleet, crews, cloud link stub) sees the script in-process (no race with the bus
// subscription) and approved commands, halts, recommendations, decisions and kill switches from the bus.
var world = new LiveWorld([new FleetSimulator(), new CrewSimulator(), new CloudLinkSimulator()], bus, Console.Out);
using var listenCts = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
var listening = world.ListenAsync(listenCts.Token);

var runner = new SimulationRunner(
    bus,
    Console.Out,
    noPause ? null : _ =>
    {
        Console.Write("     paused - press Enter to continue ");
        Console.ReadLine();
        return Task.CompletedTask;
    },
    world.FeedAsync);

try
{
    await runner.RunAsync(items, scenario.TimeScale, fast, cts.Token);
    Console.WriteLine("Scenario finished.");
}
catch (OperationCanceledException)
{
    Console.WriteLine("Stopped.");
}
finally
{
    await listenCts.CancelAsync();
    try
    {
        await listening;
    }
    catch (OperationCanceledException)
    {
        // Listener stops with the scenario.
    }
}
