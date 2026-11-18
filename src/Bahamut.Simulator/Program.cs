using Bahamut.Bus.Nats;
using Bahamut.Scenario;
using Bahamut.Simulator;

// Usage: dotnet run --project src/Bahamut.Simulator -- [scenario.yaml] [--fast] [--no-pause] [--live-inbox]
//   --fast        publish everything without waiting (outruns the agents; not for live runs)
//   --no-pause    ignore presenter pauses
//   --live-inbox  the safety officer decides in the web inbox: scripted decision steps are not published
//                 but become gates the simulator waits at (Enter skips a gate; decision 0008)
var path = args.FirstOrDefault(a => !a.StartsWith("--")) ?? "scenarios/seismic-after-blast.yaml";
var fast = args.Contains("--fast");
var noPause = args.Contains("--no-pause") || fast;
StepActor[] handedOver = args.Contains("--live-inbox") ? [StepActor.SafetyOfficer] : [];
var natsUrl = Environment.GetEnvironmentVariable("NATS_URL") ?? "nats://localhost:4222";

var scenario = ScenarioLoader.Load(path);
var items = ScenarioCompiler.Compile(scenario);
Console.WriteLine($"Scenario '{scenario.Scenario}' (seed {scenario.Seed}, x{scenario.TimeScale}): {items.Count} steps");
if (handedOver.Length > 0)
{
    Console.WriteLine($"Handed over to people: {string.Join(", ", handedOver)} (scripted steps become gates)");
}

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

// People's events (inbox decisions) open the gates; they may arrive before the gate is reached.
var handover = handedOver.Length > 0 ? new ScenarioHandover(handedOver) : null;
var handoverListening = handover is null ? Task.CompletedTask : ListenForPeopleAsync(handover, listenCts.Token);

// Without an interactive console (input redirected, e.g. started by a script) there is no presenter:
// pauses do not wait and gates wait for people only.
var presenter = noPause || Console.IsInputRedirected ? null : new PresenterConsole(Console.In);
var runner = new SimulationRunner(
    bus,
    Console.Out,
    presenter is null ? null : async ct =>
    {
        Console.Write("     paused - press Enter to continue ");
        await presenter.WaitAsync(ct);
    },
    world.FeedAsync,
    handover);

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
        await Task.WhenAll(listening, handoverListening);
    }
    catch (OperationCanceledException)
    {
        // Listeners stop with the scenario.
    }
}

async Task ListenForPeopleAsync(ScenarioHandover gates, CancellationToken ct)
{
    await foreach (var evt in bus.SubscribeAsync(Bahamut.Contracts.Subjects.All, ct))
    {
        gates.Observe(evt);
    }
}
