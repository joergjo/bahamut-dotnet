using Bahamut.Bus.Nats;
using Bahamut.Contracts.Messaging;
using Bahamut.Scenario;
using Bahamut.Simulator;

// Usage: dotnet run --project src/Bahamut.Simulator -- [scenario.yaml] [--fast] [--no-pause] [--run-on] [--live-inbox] [--live-panel]
//   --fast        publish everything without waiting (outruns the agents; not for live runs; no heartbeat fail-safe)
//   --no-pause    ignore presenter pauses
//   --run-on      let the clock run for an hour after the script, as in panel mode and in the kernel (demo.sh prerun:
//                 outputs after the script's last step, such as a truck sent on after a lifted halt, get their rationales)
//   --live-inbox  the safety officer decides in the web inbox: scripted decision steps are not published
//                 but become gates the simulator waits at (Enter skips a gate; decision 0008)
//   --live-panel  the presenter panel drives the simulator: it stays up, plays a run on the panel's start,
//                 continues on the panel's continue (or Enter), and the presenter's scripted actions
//                 (kill switch) become gates (decision 0009). Ctrl+C ends it.
var path = args.FirstOrDefault(a => !a.StartsWith("--")) ?? "scenarios/seismic-after-blast.yaml";
var fast = args.Contains("--fast");
var noPause = args.Contains("--no-pause") || fast;
var livePanel = args.Contains("--live-panel");
var runOn = args.Contains("--run-on") || livePanel;
StepActor[] handedOver =
[
    .. args.Contains("--live-inbox") ? [StepActor.SafetyOfficer] : Array.Empty<StepActor>(),
    .. livePanel ? [StepActor.Presenter] : Array.Empty<StepActor>(),
];
var natsUrl = Environment.GetEnvironmentVariable("NATS_URL") ?? "nats://localhost:4222";

var scenario = ScenarioLoader.Load(path);
// The simulated clock ticks every minute (decision 0013). In panel mode it runs on for an hour after the script, so a
// truck dispatched by hand arrives and locks are released; a scripted run stops with its script and exits, unless --run-on.
var items = ScenarioCompiler.Schedule(scenario, afterEnd: runOn ? null : 0, captions: true);
Console.WriteLine($"Scenario '{scenario.Scenario}' (seed {scenario.Seed}, x{scenario.TimeScale}): {items.Count(i => !ClockTicks.IsTick(i) && !i.IsCaption)} steps, clock ticks every minute");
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

await using var bus = await NatsEventBus.ConnectAsync(natsUrl, BusPermissions.Simulator, cts.Token);

// The world (fleet, crews) sees the script in-process (no race with the bus
// subscription) and approved commands, halts, recommendations, decisions and kill switches from the bus.
// --fast publishes ticks faster than the safety layer can answer, so it turns the heartbeat fail-safe off (increment 20).
IReadOnlyList<IEventComponent> CreateWorld() => [new FleetSimulator(watchSafetyLayer: !fast), new CrewSimulator()];

// Enter at the console continues at pauses (and skips gates); without an interactive console (input
// redirected, e.g. started by a script) nobody presses it.
var presenter = new PresenterSignal();
var interactive = !Console.IsInputRedirected;
if (interactive)
{
    presenter.ReadConsole(Console.In);
}

if (livePanel)
{
    var director = new ScenarioDirector(bus, items, scenario.TimeScale, CreateWorld, handedOver, presenter, new SimPace(), Console.Out);
    Console.WriteLine("Panel mode: waiting for the presenter panel (bahamut.sim.control start). Ctrl+C ends.");
    try
    {
        await director.RunAsync(cts.Token);
    }
    catch (OperationCanceledException)
    {
        Console.WriteLine("Stopped.");
    }

    return;
}

var world = new LiveWorld(CreateWorld(), bus, Console.Out);
using var listenCts = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
var listening = world.ListenAsync(listenCts.Token);

// People's events (inbox decisions) open the gates; they may arrive before the gate is reached.
var handover = handedOver.Length > 0 ? new ScenarioHandover(handedOver) : null;
var handoverListening = handover is null ? Task.CompletedTask : ListenForPeopleAsync(handover, listenCts.Token);

var runner = new SimulationRunner(
    bus,
    Console.Out,
    noPause || !interactive ? null : async ct =>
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
