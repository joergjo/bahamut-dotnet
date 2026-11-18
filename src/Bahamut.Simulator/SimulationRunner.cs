using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Scenario;

namespace Bahamut.Simulator;

/// <summary>
/// Plays a compiled scenario onto the bus. Pacing is the only thing that depends on real time;
/// event content and order come entirely from the scenario.
/// <para>Live control (decision 0008): pauses wait for the presenter and steps handed over to people
/// (<see cref="ScenarioHandover"/>) become gates. Both are reported on <c>bahamut.sim.status</c>,
/// stamped with the step's simulated time, so a person's event can carry that time.</para>
/// </summary>
/// <param name="waitForPresenter">Completes when the presenter continues (Enter); null plays without pauses.</param>
/// <param name="onPublished">Called after each scenario event is published (the in-process world).</param>
/// <param name="handover">Roles whose scripted steps people take over; null plays the whole script.</param>
/// <param name="pace">The presenter's speed multiplier, read while waiting; null keeps the scenario's time scale.</param>
/// <param name="statusIdPrefix">Prefix of <c>sim.status</c> ids; the director makes it unique per run.</param>
public sealed class SimulationRunner(
    IEventBus bus,
    TextWriter log,
    Func<CancellationToken, Task>? waitForPresenter = null,
    Func<BusEvent, CancellationToken, Task>? onPublished = null,
    ScenarioHandover? handover = null,
    SimPace? pace = null,
    string statusIdPrefix = "sim-status-")
{
    /// <summary>Real-time slice in which a speed change takes effect.</summary>
    private static readonly TimeSpan Slice = TimeSpan.FromMilliseconds(100);

    private int statusSequence;

    public async Task RunAsync(IReadOnlyList<ScheduledItem> items, double timeScale, bool fast, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        long? previous = null;
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (!fast && previous is { } prev && item.SimTimeMs > prev && timeScale > 0)
            {
                await WaitSimulatedAsync(item.SimTimeMs - prev, timeScale, cancellationToken);
            }

            previous = item.SimTimeMs;

            if (item.IsPause)
            {
                log.WriteLine($"  {SimClock.Format(item.SimTimeMs)}  || {item.PauseNote}");

                // A pause right before a gate at the same time is that gate (decision 0008).
                var gateFollows = i + 1 < items.Count && items[i + 1].SimTimeMs == item.SimTimeMs && handover?.IsHandedOver(items[i + 1]) == true;
                if (waitForPresenter is not null && !gateFollows)
                {
                    await PublishStatusAsync(item.SimTimeMs, new SimStatus(SimState.Paused, item.PauseNote), cancellationToken);
                    await waitForPresenter(cancellationToken);
                    await PublishStatusAsync(item.SimTimeMs, new SimStatus(SimState.Running), cancellationToken);
                }

                continue;
            }

            var evt = item.Event!;
            if (handover?.IsHandedOver(item) == true)
            {
                await WaitAtGateAsync(item, handover, cancellationToken);
                continue;
            }

            await bus.PublishAsync(evt, cancellationToken);
            log.WriteLine($"  {evt.SimTime}  -> {evt.Subject,-34} {evt.Payload.GetRawText()}");
            if (onPublished is not null)
            {
                await onPublished(evt, cancellationToken);
            }
        }

        if (previous is { } end)
        {
            await PublishStatusAsync(end, new SimStatus(SimState.Finished), cancellationToken);
        }
    }

    /// <summary>Lets <paramref name="simulatedMs"/> pass at the time scale times the presenter's current speed.</summary>
    private async Task WaitSimulatedAsync(long simulatedMs, double timeScale, CancellationToken cancellationToken)
    {
        if (pace is null)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(simulatedMs / timeScale), cancellationToken);
            return;
        }

        double remaining = simulatedMs;
        while (remaining > 0)
        {
            var scale = timeScale * pace.Multiplier;
            var real = TimeSpan.FromMilliseconds(Math.Min(remaining / scale, Slice.TotalMilliseconds));
            await Task.Delay(real, cancellationToken);
            remaining -= real.TotalMilliseconds * scale;
        }
    }

    /// <summary>Waits until a person publishes the step's event, or the presenter skips the gate.</summary>
    private async Task WaitAtGateAsync(ScheduledItem item, ScenarioHandover handover, CancellationToken cancellationToken)
    {
        var (role, what) = ScenarioHandover.Describe(item);
        var note = $"waiting for {role}: {what}";
        log.WriteLine($"  {SimClock.Format(item.SimTimeMs)}  ?? {note}{(waitForPresenter is null ? "" : " (continue skips)")}");
        await PublishStatusAsync(item.SimTimeMs, new SimStatus(SimState.Waiting, note, role, what), cancellationToken);

        using var gateCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var person = handover.WaitAsync(item, gateCts.Token);
        var skip = waitForPresenter is null ? Task.Delay(Timeout.Infinite, gateCts.Token) : waitForPresenter(gateCts.Token);
        var first = await Task.WhenAny(person, skip);
        await gateCts.CancelAsync();
        cancellationToken.ThrowIfCancellationRequested();
        await first; // surfaces a failure of the winner

        log.WriteLine(first == person
            ? $"  {SimClock.Format(item.SimTimeMs)}  ok {role} decided {what}"
            : $"  {SimClock.Format(item.SimTimeMs)}  >> gate skipped by the presenter; nothing was decided");
        await PublishStatusAsync(item.SimTimeMs, new SimStatus(SimState.Running), cancellationToken);
    }

    private Task PublishStatusAsync(long simTimeMs, SimStatus status, CancellationToken cancellationToken) =>
        bus.PublishAsync(BusEvent.Create($"{statusIdPrefix}{++statusSequence:D4}", Subjects.SimStatus, simTimeMs, ScenarioCompiler.Source, status), cancellationToken);
}
