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
/// <para>Clock ticks (<see cref="ClockTicks"/>) in the list are published like scripted events, but the
/// script ends with its last scripted step: <see cref="SimState.Finished"/> is reported then, and again with
/// <see cref="ClockStopped"/> as its note when the ticks after it have run out (decision 0013).</para>
/// <para>Act captions (<c>sim.caption</c>, increment 18d) are published like scripted events but never handed to the
/// in-process world.</para>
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

    /// <summary>The note of the last <see cref="SimState.Finished"/> status, when the clock stops after the script.</summary>
    public const string ClockStopped = SimStatus.ClockStopped;

    private readonly TaskCompletionSource scriptEnded = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int statusSequence;

    /// <summary>Completes when the script's last step has been played (the clock may still run on), or the run was cancelled.</summary>
    public Task ScriptEnded => scriptEnded.Task;

    public async Task RunAsync(IReadOnlyList<ScheduledItem> items, double timeScale, bool fast, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        try
        {
            await PlayAsync(items, timeScale, fast, cancellationToken);
        }
        finally
        {
            scriptEnded.TrySetResult();
        }
    }

    private async Task PlayAsync(IReadOnlyList<ScheduledItem> items, double timeScale, bool fast, CancellationToken cancellationToken)
    {
        var lastScripted = -1;
        for (var i = items.Count - 1; i >= 0; i--)
        {
            if (!ClockTicks.IsTick(items[i]))
            {
                lastScripted = i;
                break;
            }
        }

        long? previous = null;
        for (var i = 0; i < items.Count; i++)
        {
            if (i == lastScripted + 1 && i > 0)
            {
                await EndScriptAsync(items[lastScripted].SimTimeMs, items[^1].SimTimeMs, cancellationToken);
            }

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
            if (item.IsCaption)
            {
                log.WriteLine($"  {evt.SimTime}  :: {evt.Read<SimCaption>().Text}");
                continue; // for people only: the in-process world never sees it
            }

            if (!ClockTicks.IsTick(item))
            {
                log.WriteLine($"  {evt.SimTime}  -> {evt.Subject,-34} {evt.Payload.GetRawText()}");
            }

            if (onPublished is not null)
            {
                await onPublished(evt, cancellationToken);
            }
        }

        if (lastScripted == items.Count - 1 && previous is { } end)
        {
            await EndScriptAsync(end, end, cancellationToken);
        }
        else if (previous is { } stopped)
        {
            log.WriteLine($"  {SimClock.Format(stopped)}  .. {ClockStopped}");
            await PublishStatusAsync(stopped, new SimStatus(SimState.Finished, ClockStopped), cancellationToken);
        }
    }

    private async Task EndScriptAsync(long end, long clockUntil, CancellationToken cancellationToken)
    {
        var note = clockUntil > end ? $"script ended; the clock runs on until {SimClock.Format(clockUntil)}" : null;
        log.WriteLine($"  {SimClock.Format(end)}  .. script ended{(note is null ? "" : $", clock runs on until {SimClock.Format(clockUntil)}")}");
        await PublishStatusAsync(end, new SimStatus(SimState.Finished, note), cancellationToken);
        scriptEnded.TrySetResult();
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
        var scripted = item.Event!.Subject == Subjects.HumanDecision ? item.Event.Read<HumanDecision>() : null;
        await PublishStatusAsync(item.SimTimeMs, new SimStatus(SimState.Waiting, note, role, what, scripted?.Outcome, scripted?.Comment), cancellationToken);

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
