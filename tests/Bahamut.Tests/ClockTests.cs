using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Demo.Kernel;
using Bahamut.Presentation;
using Bahamut.Scenario;
using Bahamut.Simulator;

namespace Bahamut.Tests;

/// <summary>Increment 18: the simulated clock (decision 0013).</summary>
public class ClockTests
{
    private static ScheduledItem Step(string id, string at) =>
        new(SimClock.Parse(at), BusEvent.Create(id, Subjects.BlastFired, SimClock.Parse(at), ScenarioRun.Source, new BlastFired("section-3")), null);

    private static ScheduledItem Pause(string at) => new(SimClock.Parse(at), null, "pause", StepActor.Presenter);

    private static string Describe(ScheduledItem item) =>
        $"{(ClockTicks.IsTick(item) ? "tick" : item.IsPause ? "pause" : item.Event!.Id)}@{SimClock.Format(item.SimTimeMs)}";

    // ---- Schedule ------------------------------------------------------------------------------------

    [Fact]
    public void Ticks_fall_on_every_whole_minute_without_a_step_of_its_own_and_run_on_after_the_script()
    {
        var items = ClockTicks.Insert([Step("sim-0001", "T-02:30"), Step("sim-0002", "T+00:00"), Pause("T+00:00"), Step("sim-0003", "T+01:30")], afterEnd: SimClock.Minutes(2));

        Assert.Equal(
            [
                "sim-0001@T-00:02:30", "tick@T-00:02:00", "tick@T-00:01:00",
                "sim-0002@T+00:00:00", "pause@T+00:00:00",   // no tick where a step is
                "tick@T+00:01:00", "sim-0003@T+00:01:30",
                "tick@T+00:02:00", "tick@T+00:03:00",        // two minutes after the last step
            ],
            items.Select(Describe));
        Assert.Equal("tick-T+00:01:00", items[5].Event!.Id);
        Assert.Equal((Subjects.SimTick, ScenarioRun.Source), (items[5].Event!.Subject, items[5].Event!.Source));
    }

    [Fact]
    public void Ticks_shift_no_scripted_id_and_the_default_runs_an_hour_past_the_end()
    {
        var compiled = ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast());
        var scheduled = ScenarioCompiler.Schedule(BuiltInScenarios.SeismicAfterBlast());

        Assert.Equal(compiled.Select(Describe), scheduled.Where(i => !ClockTicks.IsTick(i)).Select(Describe));
        Assert.Equal(SimClock.Parse("T+90:00"), scheduled[^1].SimTimeMs); // the last whole minute within an hour of T+30:30 (act 6, increment 37)
        Assert.Equal(compiled.Count, ScenarioCompiler.Schedule(BuiltInScenarios.SeismicAfterBlast(), afterEnd: 0).Count(i => !ClockTicks.IsTick(i)));
        Assert.True(ScenarioCompiler.Schedule(BuiltInScenarios.SeismicAfterBlast(), afterEnd: 0)[^1].SimTimeMs == compiled[^1].SimTimeMs);
    }

    // ---- Kernel ----------------------------------------------------------------------------------------

    [Fact]
    public async Task The_kernel_feeds_ticks_but_logs_only_what_they_cause()
    {
        var log = await new DemoKernel(DemoComponents.Create())
            .RunAsync(ScenarioCompiler.Schedule(BuiltInScenarios.SeismicAfterBlast()), TestContext.Current.CancellationToken);

        Assert.DoesNotContain(log, e => e.Subject == Subjects.SimTick);

        // truck-a reaches the decline at T+10:00 (3,000 m at 200 m/min from T-05:00), reported then, not at the next step.
        var arrival = log.First(e => e.Subject == Subjects.FleetState && e.Read<FleetState>() is { TruckId: "truck-a", Node: MineLayout.Decline });
        Assert.Equal(SimClock.Parse("T+10:00"), arrival.SimTimeMs);
    }

    // ---- Simulator -------------------------------------------------------------------------------------

    [Fact]
    public async Task The_runner_reports_the_script_end_then_ticks_on_and_reports_the_clock_stopping()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var bus = new InMemoryEventBus();
        var runner = new SimulationRunner(bus, TextWriter.Null);
        var items = ClockTicks.Insert([Step("sim-0001", "T+00:00"), Step("sim-0002", "T+00:30")], afterEnd: SimClock.Minutes(2));

        Assert.False(runner.ScriptEnded.IsCompleted);
        await runner.RunAsync(items, 30, fast: true, ct);

        Assert.True(runner.ScriptEnded.IsCompleted);
        Assert.Equal(
            ["sim-0001", "sim-0002", "finished@T+00:00:30", "tick-T+00:01:00", "tick-T+00:02:00", $"finished@T+00:02:00:{SimulationRunner.ClockStopped}"],
            bus.Log.Select(e => e.Subject == Subjects.SimStatus ? $"finished@{e.SimTime}{(e.Read<SimStatus>().Note is SimulationRunner.ClockStopped ? $":{SimulationRunner.ClockStopped}" : "")}" : e.Id));
        Assert.StartsWith("script ended; the clock runs on until T+00:02:00", bus.Log[2].Read<SimStatus>().Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_ticks_after_the_script_the_runner_reports_finished_once_as_before()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var bus = new InMemoryEventBus();

        await new SimulationRunner(bus, TextWriter.Null).RunAsync([Step("sim-0001", "T+00:00"), Step("sim-0002", "T+00:30")], 30, fast: true, ct);

        var status = Assert.Single(bus.Log, e => e.Subject == Subjects.SimStatus).Read<SimStatus>();
        Assert.Equal((SimState.Finished, null), (status.State, status.Note));
    }

    [Fact]
    public async Task Start_after_the_script_ended_replaces_the_run_while_its_clock_still_runs()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var bus = new InMemoryEventBus();
        var items = ClockTicks.Insert([Step("sim-0001", "T+00:00"), Step("sim-0002", "T+00:30")]); // an hour of ticks after the end
        var director = new ScenarioDirector(bus, items, 60, () => [new FleetSimulator()], [], new PresenterSignal(), new SimPace(), TextWriter.Null);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var directing = director.RunAsync(cts.Token);
        await WaitUntil(() => bus.SubscriberCount >= 1, ct);

        await bus.PublishAsync(BusEvent.Create("p-1", Subjects.SimControl, 0, LiveControl.Source, new SimControl(SimControl.Start)), ct);
        await WaitUntil(() => bus.Log.Any(e => e.Id == "tick-T+00:01:00"), ct); // the script has ended; the clock runs (1 s per minute)

        await bus.PublishAsync(BusEvent.Create("p-2", Subjects.SimControl, 0, LiveControl.Source, new SimControl(SimControl.Start)), ct);
        await WaitUntil(() => director.Runs == 2 && bus.Log.Count(e => e.Id == ScenarioRun.FirstEventId) == 2, ct);
        var restartedAt = bus.Log.ToList().FindLastIndex(e => e.Id == ScenarioRun.FirstEventId);
        Assert.DoesNotContain(bus.Log.Skip(restartedAt), e => e.Id == "tick-T+00:03:00"); // the first run's clock was stopped

        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => directing);
    }

    // ---- Presentation ----------------------------------------------------------------------------------

    [Fact]
    public void A_tick_moves_the_clock_shown_but_is_no_feed_row()
    {
        var tick = ClockTicks.Tick(SimClock.Parse("T+10:00")).Event!;
        var feed = new Feed();
        var map = new MineMap();

        Assert.Null(feed.Add(tick));
        Assert.Equal((SimClock.Parse("T+10:00"), 0), (feed.Snapshot.LatestSimTimeMs, feed.Snapshot.Entries.Count));
        Assert.True(map.Add(tick));
        Assert.Equal(SimClock.Parse("T+10:00"), map.Snapshot.LatestSimTimeMs);
        Assert.False(map.Add(tick)); // the same tick twice changes nothing
    }

    private static async Task WaitUntil(Func<bool> condition, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        while (!condition())
        {
            await Task.Delay(20, timeout.Token);
        }
    }
}
