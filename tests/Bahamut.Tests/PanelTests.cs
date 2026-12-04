using System.Text.Json;
using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Demo.Kernel;
using Bahamut.Presentation;
using Bahamut.Scenario;
using Bahamut.Simulator;

namespace Bahamut.Tests;

/// <summary>Increment 13: presenter panel, simulator control and run reset (decision 0009).</summary>
public class PanelTests
{
    private const string Recommendation = "rec-section-4-orange-sim-0007";

    private const string Repair = "maint-fan-4b-crew-sim-0001";

    /// <summary>The scripted steps people take over in a fully live run: two decisions, the kill switch and switching back on (act 6).</summary>
    private static readonly string[] PeoplesSteps = ["sim-0008", "sim-0009", "sim-0011", "sim-0012"];

    /// <summary>The simulated world (fleet, crews) comes first in <see cref="DemoComponents"/>; the rest run as hosts.</summary>
    private const int WorldComponents = 2;

    private static readonly Lazy<IReadOnlyList<BusEvent>> Golden = new(() =>
        [.. File.ReadAllLines(Path.Combine(TestPaths.RepositoryRoot(), "tests", "golden", "seismic-after-blast.jsonl"))
            .Where(l => l.Length > 0)
            .Select(l => JsonSerializer.Deserialize<BusEvent>(l, BahamutJson.Options)!)]);

    private static IReadOnlyList<ScheduledItem> MainScript() => ScenarioCompiler.Schedule(BuiltInScenarios.SeismicAfterBlast());

    // The stage script as the live simulator plays it: from the YAML file, with the act captions (increment 18d).
    private static IReadOnlyList<ScheduledItem> StageScript() =>
        ScenarioCompiler.Schedule(ScenarioLoader.Load(Path.Combine(AppContext.BaseDirectory, "scenarios", "seismic-after-blast.yaml")), captions: true);

    private static IReadOnlyList<IEventComponent> World() => [.. DemoComponents.Create().Take(WorldComponents)];

    /// <summary>The world without its heartbeat fail-safe (increment 20), for director tests that run no safety layer.</summary>
    private static IReadOnlyList<IEventComponent> WorldWithoutSafetyLayer() => [new FleetSimulator(watchSafetyLayer: false), new CrewSimulator()];

    /// <summary>Everything after the world in <see cref="DemoComponents"/>: safety layer, its heartbeat and the agents.</summary>
    private static readonly int HostedComponents = DemoComponents.Create().Count - WorldComponents;

    // ---- Host reset ----------------------------------------------------------------------------------

    [Fact]
    public async Task A_host_with_a_factory_starts_every_run_with_a_fresh_component()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var bus = new InMemoryEventBus();
        var created = 0;
        var host = new ComponentHost(() => new Counter(++created), bus, TextWriter.Null);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var hosting = host.RunAsync(cts.Token);
        await WaitUntil(() => bus.SubscriberCount == 1, ct);

        foreach (var id in (string[])["sim-0001", "sim-0002", "sim-0001", "sim-0002"])
        {
            await bus.PublishAsync(BusEvent.Create(id, Subjects.BlastFired, 0, ScenarioRun.Source, new BlastFired("section-3")), ct);
        }

        await WaitUntil(() => bus.Log.Count(e => e.Subject == Subjects.Control) == 4, ct);
        Assert.Equal(["1:1", "1:2", "2:1", "2:2"], bus.Log.Where(e => e.Subject == Subjects.Control).Select(e => e.Read<ControlCommand>().Action));
        Assert.Equal((2, 2), (created, host.Runs));
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => hosting);
    }

    // ---- Presenter signal and pace -------------------------------------------------------------------

    [Fact]
    public async Task A_press_continues_only_what_waits_now()
    {
        var ct = TestContext.Current.CancellationToken;
        var presenter = new PresenterSignal();

        Assert.False(presenter.Press()); // nothing waits: dropped
        var waiting = presenter.WaitAsync(ct);
        Assert.False(waiting.IsCompleted);
        Assert.True(presenter.IsWaiting);
        Assert.True(presenter.Press());
        await waiting;
        Assert.False(presenter.WaitAsync(ct).IsCompleted); // the earlier stray press was not kept

        Assert.Equal(SimPace.Max, new SimPace { Multiplier = 100 }.Multiplier);
        Assert.Equal(SimPace.Min, new SimPace { Multiplier = 0 }.Multiplier);
    }

    // ---- Panel model ---------------------------------------------------------------------------------

    [Fact]
    public void The_panels_events_are_the_scripts_messages_stamped_with_the_simulators_time()
    {
        var panel = new LiveControl();
        Assert.Null(panel.Snapshot.State);
        Assert.True(panel.Snapshot.CanStart);

        panel.Add(Golden.Value[0]);
        panel.Add(Status("s-1", "T+20:30", new SimStatus(SimState.Waiting, "x", LiveControl.PresenterRole, "kill fleet-dispatch")));
        var snapshot = panel.Snapshot;
        Assert.Equal((SimState.Waiting, false, true, "kill fleet-dispatch"), (snapshot.State, snapshot.CanStart, snapshot.CanContinue, snapshot.ExpectedPresenterAction));

        var kill = panel.KillSwitch("fleet-dispatch", off: true);
        var start = panel.Command(SimControl.Start);
        Assert.Equal(["presenter-panel-0001", "presenter-panel-0002"], [kill.Id, start.Id]);
        Assert.All([kill, start], e => Assert.Equal((SimClock.Parse("T+20:30"), LiveControl.Source), (e.SimTimeMs, e.Source)));

        // It opens the gate of the scripted step it replaces, and the gate names it the same way.
        var step = MainScript().Single(i => i.Event?.Id == "sim-0011");
        Assert.Equal(ScenarioHandover.KeyOf(step.Event!), ScenarioHandover.KeyOf(kill));
        Assert.Equal(ScenarioHandover.Describe(step).What, LiveControl.Describe(kill.Read<ControlCommand>()));

        Assert.Null(panel.Command(SimControl.Start).Read<SimControl>().Speed);
        Assert.Equal(2.0, panel.Command(SimControl.SetSpeed, 2).Read<SimControl>().Speed);
    }

    [Fact]
    public void Panel_follows_the_speed_and_a_reset()
    {
        var panel = new LiveControl();
        foreach (var evt in Golden.Value)
        {
            panel.Add(evt);
        }

        Assert.Equal(1, panel.Snapshot.Run);
        panel.Add(BusEvent.Create("p-1", Subjects.SimControl, 0, LiveControl.Source, new SimControl(SimControl.SetSpeed, 4)));
        panel.Add(Status("sim-ready-0002", "T-05:00", new SimStatus(SimState.Ready)));
        var snapshot = panel.Snapshot;
        Assert.Equal((4.0, SimState.Ready, true, false, (long?)null), (snapshot.Speed, snapshot.State, snapshot.CanStart, snapshot.CanContinue, snapshot.LatestSimTimeMs));

        // The new run's first event: the simulator runs again, so the header says so and Start is off.
        panel.Add(Golden.Value[0]);
        Assert.Equal((2, SimState.Running, false, true), (panel.Snapshot.Run, panel.Snapshot.State, panel.Snapshot.CanStart, panel.Snapshot.CanReset));
    }

    [Fact]
    public void Feed_shows_the_presenters_commands_as_control()
    {
        var entry = Feed.ToEntry(1, BusEvent.Create("p-1", Subjects.SimControl, 0, LiveControl.Source, new SimControl(SimControl.SetSpeed, 2)));

        Assert.Equal((FeedCategory.Control, false, "presenter: speed x2"), (entry.Category, entry.IsSensorNoise, entry.Text));
    }

    // ---- Director ------------------------------------------------------------------------------------

    [Fact]
    public async Task The_director_plays_a_run_on_start_stops_at_gates_and_aborts_on_reset()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var bus = new InMemoryEventBus();
        var panel = new LiveControl();
        var presenter = new PresenterSignal();
        var director = new ScenarioDirector(bus, MainScript(), 6000, WorldWithoutSafetyLayer, [StepActor.Presenter], presenter, new SimPace(), TextWriter.Null);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var directing = director.RunAsync(cts.Token);
        await WaitFor(bus, e => e.Subject == Subjects.SimStatus && e.Read<SimStatus>().State == SimState.Ready, ct);
        await WaitUntil(() => bus.SubscriberCount == 1, ct);

        await Send(bus, panel, p => p.Command(SimControl.Start), ct);
        await WaitFor(bus, e => e.Subject == Subjects.SimStatus && e.Read<SimStatus>().State == SimState.Paused, ct);
        await Send(bus, panel, p => p.Command(SimControl.Start), ct); // ignored: a run is in progress
        await Send(bus, panel, p => p.Command(SimControl.Continue), ct); // one pause at T+12:00 (act 3 is a chapter of it, increment 18g)

        // The presenter's scripted kill switch is a gate; the scripted decision is played (no inbox here).
        var killGate = await WaitFor(bus, e => e.Subject == Subjects.SimStatus && e.Read<SimStatus>() is { State: SimState.Waiting, WaitingFor: "kill fleet-dispatch" }, ct);
        Assert.Equal(SimClock.Parse("T+20:30"), killGate.SimTimeMs);
        Assert.Contains(bus.Log, e => e.Id == "sim-0008");
        await Send(bus, panel, p => p.KillSwitch("fleet-dispatch", off: true), ct);

        // Act 6 (increment 37): switching Fleet Dispatch back on is the presenter's gate too.
        var resumeGate = await WaitFor(bus, e => e.Subject == Subjects.SimStatus && e.Read<SimStatus>() is { State: SimState.Waiting, WaitingFor: "resume fleet-dispatch" }, ct);
        Assert.Equal(SimClock.Parse("T+30:30"), resumeGate.SimTimeMs);
        await Send(bus, panel, p => p.KillSwitch("fleet-dispatch", off: false), ct);
        await WaitFor(bus, e => e.Subject == Subjects.SimStatus && e.Read<SimStatus>().State == SimState.Finished, ct);

        // The world reacted to the panel: truck-a in manual dispatch, then handed back.
        await WaitFor(bus, e => e.Subject == Subjects.FleetState && e.Read<FleetState>().Status == TruckStatus.ManualDispatch, ct);
        Assert.DoesNotContain(bus.Log, e => e.Id is "sim-0011" or "sim-0012");
        Assert.Equal(1, bus.Log.Count(e => e.Id == ScenarioRun.FirstEventId));

        // A second run, aborted by reset at its first pause; a third start plays again from the beginning.
        await Send(bus, panel, p => p.Command(SimControl.Start), ct);
        await WaitUntil(() => bus.Log.Count(e => e.Subject == Subjects.SimStatus && e.Read<SimStatus>().State == SimState.Paused) == 2, ct);
        await Send(bus, panel, p => p.Command(SimControl.Reset), ct);
        await WaitUntil(() => bus.Log.Count(e => e.Subject == Subjects.SimStatus && e.Read<SimStatus>().State == SimState.Ready) == 2, ct);
        var afterReset = bus.Log.Count;
        await Task.Delay(200, ct);
        Assert.Equal(afterReset, bus.Log.Count); // the aborted run publishes nothing more

        await Send(bus, panel, p => p.Command(SimControl.Start), ct);
        await WaitUntil(() => bus.Log.Count(e => e.Id == ScenarioRun.FirstEventId) == 3, ct);
        Assert.Equal(3, director.Runs);
        var statusIds = bus.Log.Where(e => e.Subject == Subjects.SimStatus).Select(e => e.Id).ToList();
        Assert.Equal(statusIds.Count, statusIds.Distinct().Count()); // unique across runs, so the feed keeps them all

        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => directing);
    }

    // ---- Acceptance: a whole live run driven by people ----------------------------------------------

    [Fact]
    public async Task Two_live_runs_in_a_row_with_the_inbox_and_the_panel_at_the_gates_match_the_kernel()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var bus = new InMemoryEventBus();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(90));

        // Safety layer and agents as separate hosts (fresh per run), the simulator in panel mode.
        var hosts = Enumerable.Range(WorldComponents, HostedComponents)
            .Select(i => new ComponentHost(() => DemoComponents.Create()[i], bus, TextWriter.Null).RunAsync(cts.Token))
            .ToList();
        var presenter = new PresenterSignal();
        var director = new ScenarioDirector(bus, StageScript(), 600, World, [StepActor.SafetyOfficer, StepActor.Presenter], presenter, new SimPace(), TextWriter.Null);
        var directing = director.RunAsync(cts.Token);
        await WaitUntil(() => bus.SubscriberCount == HostedComponents + 1, cts.Token);

        // One web UI for both runs, as on stage: the second run starts after the first finished, without a reset
        // (a stale latest time in the panel once moved the second run's world clock forward, increment 14).
        var web = new WebModels(bus);
        var first = await PlayAsync(bus, web, cts.Token);
        var second = await PlayAsync(bus, web, cts.Token);
        Assert.Equal(2, web.Panel.Snapshot.Run);

        AssertMatchesTheKernel(first, panelIds: ["presenter-panel-0003", "presenter-panel-0004"]);
        AssertMatchesTheKernel(second, panelIds: ["presenter-panel-0007", "presenter-panel-0008"]);

        // The kernel's replay of each recorded run (increment 30b) finds nothing the live hosts did differently.
        Assert.Empty((await RunReplay.RunAsync(RunReplay.LatestRun(first), ct)).Differences);
        Assert.Empty((await RunReplay.RunAsync(RunReplay.LatestRun(second), ct)).Differences);

        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.WhenAll([directing, .. hosts]));
    }

    [Fact]
    public async Task A_live_run_where_the_safety_officer_goes_against_the_script_replays_in_the_kernel_without_a_difference()
    {
        // Increment 30b: the safety officer rejects the withdrawal the script approves, so the crew stays and no repair comes up;
        // the presenter skips its gate. The run is not the golden log's, but the kernel, fed the person's decision as recorded,
        // publishes what the live hosts published.
        var ct = TestContext.Current.CancellationToken;
        await using var bus = new InMemoryEventBus();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(90));
        var hosts = Enumerable.Range(WorldComponents, HostedComponents)
            .Select(i => new ComponentHost(() => DemoComponents.Create()[i], bus, TextWriter.Null).RunAsync(cts.Token))
            .ToList();
        var director = new ScenarioDirector(bus, StageScript(), 600, World, [StepActor.SafetyOfficer, StepActor.Presenter], new PresenterSignal(), new SimPace(), TextWriter.Null);
        var directing = director.RunAsync(cts.Token);
        await WaitUntil(() => bus.SubscriberCount == HostedComponents + 1, cts.Token);

        var web = new WebModels(bus);
        var token = cts.Token;
        await web.SendAsync(p => p.Command(SimControl.Start), token);
        await WaitFor(bus, e => e.Subject == Subjects.SimStatus && e.Read<SimStatus>().State == SimState.Paused, token);
        await WaitFor(bus, e => e.Id == "fleet-sim-0005", token);
        await web.SendAsync(p => p.Command(SimControl.Continue), token);
        await WaitFor(bus, e => e.Subject == Subjects.SimStatus && e.Read<SimStatus>() is { State: SimState.Waiting, WaitingFor: Recommendation }, token);
        web.CatchUp();
        var rejection = web.Inbox.Decide(SignedIn.SafetyOfficer, Recommendation, DecisionOutcome.Rejected, "Keep crew-a working for now")!;
        await bus.PublishAsync(rejection, token);
        await WaitFor(bus, e => e.Subject == Subjects.SimStatus && e.Read<SimStatus>() is { State: SimState.Waiting, WaitingFor: Repair }, token);
        await web.SendAsync(p => p.Command(SimControl.Continue), token); // no repair to decide: the presenter skips the gate
        await WaitFor(bus, e => e.Subject == Subjects.SimStatus && e.Read<SimStatus>() is { State: SimState.Waiting, WaitingFor: "kill fleet-dispatch" }, token);
        await web.SendAsync(p => p.KillSwitch("fleet-dispatch", off: true), token);
        await WaitFor(bus, e => e.Subject == Subjects.SimStatus && e.Read<SimStatus>() is { State: SimState.Waiting, WaitingFor: "resume fleet-dispatch" }, token);
        await web.SendAsync(p => p.KillSwitch("fleet-dispatch", off: false), token);
        await WaitFor(bus, e => e.Subject == Subjects.SimStatus && e.Read<SimStatus>().Note == SimulationRunner.ClockStopped, token);
        await Task.Delay(200, token); // let late output (if any) arrive
        var run = bus.Log;

        // Unlike the script, nobody moved the crew.
        Assert.Contains(Golden.Value, e => e.Subject == Subjects.CrewPosition && e.Cause is not null);
        Assert.DoesNotContain(run, e => e.Subject == Subjects.CrewPosition && e.Cause is not null);

        var report = await RunReplay.RunAsync(RunReplay.LatestRun(run), ct);
        Assert.Empty(report.Differences);
        Assert.Contains(report.PeoplesSteps, e => e.Id == rejection.Id);
        Assert.True(report.Finished);

        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.WhenAll([directing, .. hosts]));
    }

    /// <summary>One run as on stage: start, continue after act 3, approve at the inbox gate, then the act 5 and act 6 gates. Returns its events.</summary>
    private static async Task<IReadOnlyList<BusEvent>> PlayAsync(InMemoryEventBus bus, WebModels web, CancellationToken ct)
    {
        var from = bus.Log.Count;
        await web.SendAsync(p => p.Command(SimControl.Start), ct);

        // The pause at T+12:00: the presenter waits until act 3 has played out, then continues (the control room's first
        // Continue only reveals act 3 and sends nothing, increment 18g).
        await WaitFor(bus, e => e.Subject == Subjects.SimStatus && e.Read<SimStatus>().State == SimState.Paused, ct, from);
        await WaitFor(bus, e => e.Id == "fleet-sim-0005", ct, from);
        await web.SendAsync(p => p.Command(SimControl.Continue), ct);

        // Act 4: the safety officer approves in the inbox at the gate, then rejects the repair at the second gate.
        await WaitFor(bus, e => e.Subject == Subjects.SimStatus && e.Read<SimStatus>() is { State: SimState.Waiting, WaitingFor: Recommendation }, ct, from);
        web.CatchUp();
        await bus.PublishAsync(web.Inbox.Decide(SignedIn.SafetyOfficer, Recommendation, DecisionOutcome.Approved, "Withdraw crew-a as recommended")!, ct);
        await WaitFor(bus, e => e.Subject == Subjects.SimStatus && e.Read<SimStatus>() is { State: SimState.Waiting, WaitingFor: Repair }, ct, from);
        await WaitFor(bus, e => e.Id == "maintenance-0002", ct, from);
        web.CatchUp();
        await bus.PublishAsync(web.Inbox.Decide(SignedIn.SafetyOfficer, Repair, DecisionOutcome.Rejected, "Section-4 is orange and the fitter would exceed the 10-hour limit")!, ct);

        // Act 5: the presenter kills fleet dispatch at its gate.
        await WaitFor(bus, e => e.Subject == Subjects.SimStatus && e.Read<SimStatus>() is { State: SimState.Waiting, WaitingFor: "kill fleet-dispatch" }, ct, from);
        await web.SendAsync(p => p.KillSwitch("fleet-dispatch", off: true), ct);

        // Act 6 (increment 37): the presenter switches it back on at its gate.
        await WaitFor(bus, e => e.Subject == Subjects.SimStatus && e.Read<SimStatus>() is { State: SimState.Waiting, WaitingFor: "resume fleet-dispatch" }, ct, from);
        await web.SendAsync(p => p.KillSwitch("fleet-dispatch", off: false), ct);
        await WaitFor(bus, e => e.Subject == Subjects.SimStatus && e.Read<SimStatus>().State == SimState.Finished, ct, from);
        await WaitFor(bus, e => e.Id == "fleet-sim-0012", ct, from); // truck-c to manual dispatch (truck-b's haul cycle comes first, increment 26a)

        // The clock runs on for an hour after the script (decision 0013): the section-3 release and the halt lift follow.
        await WaitFor(bus, e => e.Subject == Subjects.SimStatus && e.Read<SimStatus>().Note == SimulationRunner.ClockStopped, ct, from);
        await Task.Delay(200, ct); // let late output (if any) arrive
        web.CatchUp();
        return [.. bus.Log.Skip(from)];
    }

    private static void AssertMatchesTheKernel(IReadOnlyList<BusEvent> run, string[] panelIds)
    {
        // Every event of the kernel's run, except the three steps people took, is on the bus unchanged; what a person's decision
        // caused names the inbox's decision instead of the scripted one (increment 30a).
        var live = run.ToDictionary(e => e.Id);
        var decisions = new Dictionary<string, string>
        {
            ["sim-0008"] = $"inbox-{Recommendation}",
            ["sim-0009"] = $"inbox-{Repair}",
        };
        foreach (var scripted in Golden.Value.Where(e => !PeoplesSteps.Contains(e.Id)))
        {
            var expected = scripted.Cause is { } cause ? scripted with { Cause = decisions[cause] } : scripted;
            Assert.True(live.TryGetValue(expected.Id, out var actual), $"missing {expected.Id}");
            Assert.Equal(EventLog.ToJsonLines([expected]), EventLog.ToJsonLines([actual]));
        }

        // Nothing else happened, apart from the people's events, the simulator's status and the act captions, which
        // changed nothing (increment 18d).
        string[] extraSources = [Presentation.Inbox.Source, LiveControl.Source];
        var others = run.Where(e => e.Subject is not (Subjects.SimStatus or Subjects.SimTick or Subjects.SimCaption) && !Subjects.IsHeartbeat(e.Subject) && !extraSources.Contains(e.Source))
            .Select(e => e.Id).Order(StringComparer.Ordinal);
        Assert.Equal(StageScript().Count(i => i.IsCaption), run.Count(e => e.Subject == Subjects.SimCaption));
        Assert.Equal(Golden.Value.Select(e => e.Id).Except(PeoplesSteps).Order(StringComparer.Ordinal), others);
        Assert.Equal(
            [$"inbox-{Recommendation}", $"inbox-{Repair}", .. panelIds],
            run.Where(e => extraSources.Contains(e.Source) && e.Subject != Subjects.SimControl).Select(e => e.Id));
        Assert.All(run.Where(e => extraSources.Contains(e.Source) && e.Subject != Subjects.SimControl),
            e => Assert.Equal(Golden.Value.Single(g => ScenarioHandover.KeyOf(g) == ScenarioHandover.KeyOf(e)).SimTimeMs, e.SimTimeMs));

        // The panel's commands carry this run's time, never the previous run's end (the world's clock follows them).
        var start = run.Single(e => e.Subject == Subjects.SimControl && e.Read<SimControl>().Action == SimControl.Start);
        Assert.All(run.Where(e => e.Subject == Subjects.SimControl && e != start), e => Assert.InRange(e.SimTimeMs, 0, SimClock.Parse("T+12:00")));
    }

    // ---- Helpers -------------------------------------------------------------------------------------

    private static BusEvent Status(string id, string at, SimStatus status) =>
        BusEvent.Create(id, Subjects.SimStatus, SimClock.Parse(at), ScenarioRun.Source, status);

    /// <summary>The panel sees the bus up to now (as the web listener keeps it), then builds and sends a command.</summary>
    private static async Task Send(InMemoryEventBus bus, LiveControl panel, Func<LiveControl, BusEvent> command, CancellationToken ct)
    {
        foreach (var evt in bus.Log)
        {
            panel.Add(evt);
        }

        await bus.PublishAsync(command(panel), ct);
    }

    private static void FillInbox(Inbox inbox, InMemoryEventBus bus)
    {
        foreach (var evt in bus.Log)
        {
            inbox.Add(evt);
        }
    }

    /// <summary>The web UI's panel and inbox, fed from the bus in order exactly once, as the web listener does.</summary>
    private sealed class WebModels(InMemoryEventBus bus)
    {
        private int seen;

        public LiveControl Panel { get; } = new();

        public Inbox Inbox { get; } = new();

        public void CatchUp()
        {
            var log = bus.Log;
            for (; seen < log.Count; seen++)
            {
                Panel.Add(log[seen]);
                Inbox.Add(log[seen]);
            }
        }

        public async Task SendAsync(Func<LiveControl, BusEvent> command, CancellationToken ct)
        {
            CatchUp();
            await bus.PublishAsync(command(Panel), ct);
        }
    }

    private static async Task<BusEvent> WaitFor(InMemoryEventBus bus, Func<BusEvent, bool> match, CancellationToken ct, int from = 0)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        while (true)
        {
            if (bus.Log.Skip(from).FirstOrDefault(match) is { } found)
            {
                return found;
            }

            await Task.Delay(10, timeout.Token);
        }
    }

    private static async Task WaitUntil(Func<bool> condition, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        while (!condition())
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    /// <summary>Answers every event with a control message "run:count", so tests can see its state.</summary>
    private sealed class Counter(int number) : IEventComponent
    {
        private int seen;

        public string Name => "counter";

        public Task<IReadOnlyList<BusEvent>> HandleAsync(BusEvent evt, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<BusEvent>>(evt.Subject == Subjects.Control
                ? []
                : [BusEvent.Create($"counter-{number}-{++seen}", Subjects.Control, 0, Name, new ControlCommand($"{number}:{seen}"))]);
    }
}
