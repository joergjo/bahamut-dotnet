using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Scenario;

namespace Bahamut.Simulator;

/// <summary>
/// The simulator in panel mode (<c>--live-panel</c>, decision 0009): it stays up and plays the scenario on the
/// presenter's commands from <c>bahamut.sim.control</c>.
/// <list type="bullet">
/// <item><c>start</c> plays a new run (ignored while one is in progress; a run whose script has ended only lets
/// its clock run on, decision 0013, and is replaced): a fresh simulated world and fresh gates.
/// Hosts and UI models start over themselves when they see the run's first event.</item>
/// <item><c>continue</c> continues at a pause or skips a gate (as Enter does); dropped if nothing waits.</item>
/// <item><c>speed</c> multiplies the scenario's time scale from the next moment on.</item>
/// <item><c>reset</c> aborts the run in progress and reports <see cref="SimState.Ready"/>.</item>
/// </list>
/// The world of the last run keeps reacting until the next start or reset, so a kill switch after the end
/// still stops the trucks.
/// </summary>
public sealed class ScenarioDirector(
    IEventBus bus,
    IReadOnlyList<ScheduledItem> items,
    double timeScale,
    Func<IReadOnlyList<IEventComponent>> createWorld,
    IReadOnlyCollection<StepActor> handedOver,
    PresenterSignal presenter,
    SimPace pace,
    TextWriter log)
{
    private readonly SemaphoreSlim commands = new(1, 1);
    private Run? current;
    private int runs;
    private int readySequence;

    /// <summary>Number of runs started so far.</summary>
    public int Runs => runs;

    /// <summary>Listens for presenter commands and people's events until cancelled.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await PublishReadyAsync(cancellationToken);
        try
        {
            await foreach (var evt in bus.SubscribeAsync(Subjects.All, cancellationToken))
            {
                if (evt.Subject == Subjects.SimControl)
                {
                    await HandleAsync(evt.Read<SimControl>(), cancellationToken);
                }
                else
                {
                    current?.Handover.Observe(evt);
                }
            }
        }
        finally
        {
            await StopAsync();
        }
    }

    private async Task HandleAsync(SimControl command, CancellationToken cancellationToken)
    {
        await commands.WaitAsync(cancellationToken);
        try
        {
            switch (command.Action)
            {
                case SimControl.Start when current?.ScriptEnded.IsCompleted == false:
                    log.WriteLine("  start ignored: a run is in progress (reset first)");
                    break;

                case SimControl.Start:
                    await StopAsync();
                    current = Start(cancellationToken);
                    break;

                case SimControl.Continue:
                    log.WriteLine(presenter.Press() ? "  continue" : "  continue ignored: nothing waits");
                    break;

                case SimControl.SetSpeed when command.Speed is { } speed:
                    pace.Multiplier = speed;
                    log.WriteLine($"  speed x{pace.Multiplier:0.##}");
                    break;

                case SimControl.Reset:
                    await StopAsync();
                    log.WriteLine("  reset: run aborted");
                    await PublishReadyAsync(cancellationToken);
                    break;

                default:
                    log.WriteLine($"  unknown sim.control '{command.Action}' ignored");
                    break;
            }
        }
        finally
        {
            commands.Release();
        }
    }

    private Run Start(CancellationToken cancellationToken)
    {
        var number = ++runs;
        log.WriteLine($"  run {number} started");
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var world = new LiveWorld(createWorld(), bus, log);
        var listening = world.ListenAsync(cts.Token);
        var handover = new ScenarioHandover(handedOver);
        var runner = new SimulationRunner(bus, log, presenter.WaitAsync, world.FeedAsync, handover, pace, $"sim-status-r{number}-");
        var playing = PlayAsync(runner, cts.Token);
        return new Run(cts, handover, listening, playing, runner.ScriptEnded);
    }

    private async Task PlayAsync(SimulationRunner runner, CancellationToken cancellationToken)
    {
        try
        {
            await runner.RunAsync(items, timeScale, fast: false, cancellationToken);
            log.WriteLine("  run finished");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Reset or shutdown.
        }
    }

    private async Task StopAsync()
    {
        if (current is not { } run)
        {
            return;
        }

        current = null;
        await run.Cancellation.CancelAsync();
        try
        {
            await Task.WhenAll(run.Playing, run.Listening);
        }
        catch (OperationCanceledException)
        {
            // Stopped.
        }

        run.Cancellation.Dispose();
    }

    private Task PublishReadyAsync(CancellationToken cancellationToken)
    {
        var at = items.Count > 0 ? items[0].SimTimeMs : 0;
        return bus.PublishAsync(
            BusEvent.Create($"sim-ready-{++readySequence:D4}", Subjects.SimStatus, at, ScenarioRun.Source, new SimStatus(SimState.Ready, "press start")),
            cancellationToken);
    }

    private sealed record Run(CancellationTokenSource Cancellation, ScenarioHandover Handover, Task Listening, Task Playing, Task ScriptEnded);
}
