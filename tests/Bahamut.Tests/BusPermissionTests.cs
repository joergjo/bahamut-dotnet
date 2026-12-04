using Bahamut.Bus.Nats;
using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Demo.Kernel;
using Bahamut.Presentation;
using Bahamut.Scenario;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;

namespace Bahamut.Tests;

/// <summary>
/// Increment 29, accountability and access: only the safety host publishes approvals and halts, only people's processes publish
/// people's decisions. One table (<see cref="BusPermissions"/>) for both runs: NATS enforces it live, the kernel in tests.
/// </summary>
public class BusPermissionTests
{
    // ---- The table and the NATS config ------------------------------------------------------------------

    [Fact]
    public void The_checked_in_nats_config_is_the_one_the_table_renders()
    {
        var file = File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot(), "deploy", "nats", "nats.conf")).ReplaceLineEndings("\n");
        Assert.Equal(BusPermissions.NatsConfig(), file);
    }

    [Fact]
    public void Every_component_of_both_runs_belongs_to_one_process()
    {
        var names = DemoComponents.Create().Concat(RadioBaseline.Components()).Select(c => c.Name).Distinct();
        Assert.All(names, name => Assert.NotNull(BusPermissions.ForSource(name)));
        Assert.All(BusPermissions.Principals.SelectMany(p => p.Sources).GroupBy(s => s), g => Assert.Single(g));
    }

    [Fact]
    public void Only_the_safety_host_publishes_approvals_bookings_locks_and_halts()
    {
        string[] safetyOnly =
        [
            Subjects.FleetCommandApproved, Subjects.EnvelopeVerdict, Subjects.MaintenanceWindowBooked, Subjects.MaintenanceWindowWithdrawn,
            Subjects.MaintenanceVerdict, Subjects.FleetHalt, Subjects.FleetHaltLifted, Subjects.ZoneLock,
        ];
        foreach (var subject in safetyOnly)
        {
            Assert.Equal([BusPermissions.Safety], BusPermissions.Live.Where(p => p.MayPublish(subject)).Select(p => p.User));
        }

        // People's decisions and commands: the control room, and the simulator for a scenario's scripted people.
        foreach (var subject in new[] { Subjects.HumanDecision, Subjects.HumanCommand })
        {
            Assert.Equal([BusPermissions.Simulator, BusPermissions.Web], BusPermissions.Live.Where(p => p.MayPublish(subject)).Select(p => p.User));
        }
    }

    [Fact]
    public void Only_the_web_and_the_kernels_replay_read_the_record_and_the_replay_publishes_nothing()
    {
        // Increments 30a and 30b: the incident report and the replay read the streams back; no component does.
        Assert.Equal([BusPermissions.Web, BusPermissions.Replay], BusPermissions.Live.Where(p => p.ReadsRecord).Select(p => p.User));
        var replay = BusPermissions.For(BusPermissions.Replay);
        Assert.Empty(replay.Publish);
        Assert.Empty(replay.Sources);
    }

    [Fact]
    public async Task Both_shows_and_the_radio_baseline_stay_within_the_table()
    {
        // The kernel throws on an output outside its process's subjects, so every golden-log run passes through the table; here
        // the whole hour after each script, and the radio baseline.
        var ct = TestContext.Current.CancellationToken;
        foreach (var name in BuiltInScenarios.Names)
        {
            var scenario = BuiltInScenarios.ByName(name);
            var log = await new DemoKernel(DemoComponents.Create()).RunAsync(ScenarioCompiler.Compile(scenario), ct);
            Assert.All(log, e => Assert.True(BusPermissions.ForSource(e.Source)?.MayPublish(e.Subject), $"{e.Source} on {e.Subject}"));
            Assert.NotEmpty(await new DemoKernel(RadioBaseline.Components()).RunAsync(RadioBaseline.Schedule(scenario), ct));
        }
    }

    [Fact]
    public async Task The_kernel_refuses_an_agent_that_publishes_an_approval_itself()
    {
        var kernel = new DemoKernel([new Forger()]);
        var tick = BusEvent.Create("sim-0001", Subjects.SimTick, 0, ScenarioRun.Source, new SimTick());

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => kernel.RunAsync([new ScheduledItem(0, tick, null, StepActor.World)], TestContext.Current.CancellationToken));
        Assert.Contains("bahamut.fleet.cmd.approved", refused.Message, StringComparison.Ordinal);
        Assert.Contains("Bahamut.Agents.FleetDispatch", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>Calls itself Fleet Dispatch and answers every event with an approval of its own.</summary>
    private sealed class Forger : IEventComponent
    {
        public string Name => BusPermissions.FleetDispatch;

        public Task<IReadOnlyList<BusEvent>> HandleAsync(BusEvent evt, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<BusEvent>>(
                [BusEvent.Create("fleet-dispatch-0001", Subjects.FleetCommandApproved, evt.SimTimeMs, "safety-envelope", Approval())]);
    }

    internal static FleetCommand Approval() => new("fd-cmd-0001", "truck-a", ["decline", "section-3"], BusPermissions.FleetDispatch, "forged", []);
}

/// <summary>
/// The same table enforced by a real NATS server, started from the checked-in <c>deploy/nats/nats.conf</c> in a container
/// (Testcontainers). Skipped locally without Docker; in CI (<c>CI</c> set) a missing Docker fails the test.
/// </summary>
public sealed class NatsPermissionTests : IAsyncLifetime
{
    private IContainer? nats;
    private string url = "";

    public async ValueTask InitializeAsync()
    {
        var config = await File.ReadAllBytesAsync(Path.Combine(TestPaths.RepositoryRoot(), "deploy", "nats", "nats.conf"), TestContext.Current.CancellationToken);
        try
        {
            nats = new ContainerBuilder("nats:2.11")
                .WithResourceMapping(config, FilePath.Of("/etc/nats/nats.conf"))
                .WithCommand("-c", "/etc/nats/nats.conf")
                .WithPortBinding(4222, assignRandomHostPort: true)
                .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Server is ready"))
                .Build();
            await nats.StartAsync(TestContext.Current.CancellationToken);
            url = $"nats://{nats.Hostname}:{nats.GetMappedPublicPort(4222)}";
        }
        catch (Exception ex) when (ex is not OperationCanceledException && Environment.GetEnvironmentVariable("CI") is null)
        {
            nats = null;
            Console.WriteLine($"NATS container did not start ({ex.GetType().Name}: {ex.Message}); NATS permission tests are skipped.");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (nats is not null)
        {
            await nats.DisposeAsync();
        }
    }

    private Task<NatsEventBus> Connect(string user)
    {
        if (nats is null)
        {
            Assert.Skip("Docker is not available: the NATS permission tests need a container.");
        }

        return NatsEventBus.ConnectAsync(url, user, TestContext.Current.CancellationToken);
    }

    /// <summary>Publishes <paramref name="evt"/> as <paramref name="user"/>; true if the server took it.</summary>
    private async Task<bool> TryPublish(string user, BusEvent evt)
    {
        await using var bus = await Connect(user);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            await bus.PublishAsync(evt, timeout.Token);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !TestContext.Current.CancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private static BusEvent Event(string id, string subject, string source, object payload) => BusEvent.Create(id, subject, 0, source, payload);

    [Fact]
    public async Task The_bus_refuses_an_approval_from_an_agent_and_takes_it_from_the_safety_host()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var listener = await Connect(BusPermissions.Web);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var received = new List<BusEvent>();
        var listening = Task.Run(async () =>
        {
            await foreach (var evt in listener.SubscribeAsync(Subjects.All, stop.Token))
            {
                received.Add(evt);
                if (evt.Subject == Subjects.FleetCommandApproved)
                {
                    break;
                }
            }
        }, ct);
        await Task.Delay(200, ct); // the subscription reaches the server

        // Fleet Dispatch forges the envelope's approval, source and all: refused.
        var forged = Event("safety-envelope-0001", Subjects.FleetCommandApproved, "safety-envelope", BusPermissionTests.Approval());
        Assert.False(await TryPublish(BusPermissions.FleetDispatch, forged));

        // The safety host's own approval goes through, and it is the first and only approval anyone sees.
        var real = Event("safety-envelope-0002", Subjects.FleetCommandApproved, "safety-envelope", BusPermissionTests.Approval());
        Assert.True(await TryPublish(BusPermissions.Safety, real));
        await listening.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Equal("safety-envelope-0002", Assert.Single(received, e => e.Subject == Subjects.FleetCommandApproved).Id);
    }

    [Fact]
    public async Task An_agent_cannot_halt_the_fleet_decide_for_a_person_or_delete_the_audit_trail()
    {
        var halt = Event("exclusion-zone-0001", Subjects.FleetHalt, "exclusion-zone", new FleetHalt("section-3", "forged"));
        Assert.False(await TryPublish(BusPermissions.SafetyRisk, halt));

        var decision = Event("inbox-0001", Subjects.HumanDecision, Inbox.Source, new HumanDecision("rec-0001", DecisionOutcome.Approved, Inbox.Role));
        Assert.False(await TryPublish(BusPermissions.Maintenance, decision));
        Assert.True(await TryPublish(BusPermissions.Web, decision));

        // The JetStream API: an agent may set up the stream, never delete or purge it.
        var ct = TestContext.Current.CancellationToken;
        Assert.NotNull(nats);
        await using var raw = new NATS.Client.Core.NatsConnection(new NATS.Client.Core.NatsOpts
        {
            Url = url,
            AuthOpts = new NATS.Client.Core.NatsAuthOpts { Username = BusPermissions.ShiftPlanning, Password = BusPermissions.DemoPassword(BusPermissions.ShiftPlanning) },
        });
        var js = new NATS.Client.JetStream.NatsJSContext(raw);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        await Assert.ThrowsAnyAsync<Exception>(async () => await js.DeleteStreamAsync(NatsEventBus.StreamName, timeout.Token));
        Assert.Equal(NatsEventBus.StreamName, (await js.GetStreamAsync(NatsEventBus.StreamName, cancellationToken: ct)).Info.Config.Name);
    }

    [Fact]
    public async Task The_web_reads_the_latest_run_back_from_both_streams_and_an_agent_cannot()
    {
        // Increment 30a: the incident report reads the run from the record, not from the screen. The streams keep every run,
        // with ids that repeat, so only the latest run counts, worker data included.
        var ct = TestContext.Current.CancellationToken;
        await using (var simulator = await Connect(BusPermissions.Simulator))
        {
            await simulator.PublishAsync(Event("sim-0001", Subjects.BlastFired, ScenarioRun.Source, new SimTick()), ct);
            await simulator.PublishAsync(Event("crew-sim-0001", Subjects.CrewPosition, "crew-sim", new CrewPosition("crew-a", "section-4", 6)), ct);
            await Task.Delay(20, ct); // a later stored time for the next run
            await simulator.PublishAsync(Event("sim-0001", Subjects.BlastFired, ScenarioRun.Source, new SimTick()), ct);
            await simulator.PublishAsync(Event("sim-0002", Subjects.HumanDecision, ScenarioRun.Source, new HumanDecision("rec-1", DecisionOutcome.Approved, Inbox.Role)), ct);
            await simulator.PublishAsync(Event("crew-sim-0001", Subjects.CrewPosition, "crew-sim", new CrewPosition("crew-a", "section-1", 6)) with { Cause = "sim-0002" }, ct);
        }

        // The same time for both: the web reads the run well within it. The server drops a request it does not permit, so an
        // agent's attempt to read never gets an answer and runs out of time.
        await using var web = await Connect(BusPermissions.Web);
        using (var webTime = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            webTime.CancelAfter(TimeSpan.FromSeconds(5));
            var run = await RunRecord.ReadLatestAsync(web, webTime.Token);
            Assert.Equal(["sim-0001", "sim-0002", "crew-sim-0001"], run.Events.Select(e => e.Id));
            Assert.Equal(("section-1", "sim-0002"), (run.Events[2].Read<CrewPosition>().Zone, run.Events[2].Cause));
        }

        // The kernel's replay (increment 30b) reads the same run, and may publish nothing.
        await using (var replay = await Connect(BusPermissions.Replay))
        {
            using var replayTime = CancellationTokenSource.CreateLinkedTokenSource(ct);
            replayTime.CancelAfter(TimeSpan.FromSeconds(5));
            Assert.Equal(["sim-0001", "sim-0002", "crew-sim-0001"], (await RunRecord.ReadLatestAsync(replay, replayTime.Token)).Events.Select(e => e.Id));
        }

        Assert.False(await TryPublish(BusPermissions.Replay, Event("sim-0003", Subjects.HumanDecision, ScenarioRun.Source, new HumanDecision("rec-1", DecisionOutcome.Rejected, Inbox.Role))));

        await using var agent = await Connect(BusPermissions.Maintenance);
        using var agentTime = CancellationTokenSource.CreateLinkedTokenSource(ct);
        agentTime.CancelAfter(TimeSpan.FromSeconds(5));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await agent.ReadAsync(AuditStreams.Operations, agentTime.Token));
    }

    [Fact]
    public async Task A_stream_from_before_increment_31_hands_worker_data_to_its_own_stream()
    {
        // Before increment 31 one stream kept all of bahamut.> without an age limit. A host connecting now narrows it and
        // sets up the worker-data stream next to it (increment 31, decision 0021).
        var ct = TestContext.Current.CancellationToken;
        Assert.NotNull(nats);
        await using var raw = new NATS.Client.Core.NatsConnection(new NATS.Client.Core.NatsOpts
        {
            Url = url,
            AuthOpts = new NATS.Client.Core.NatsAuthOpts { Username = BusPermissions.Simulator, Password = BusPermissions.DemoPassword(BusPermissions.Simulator) },
        });
        var js = new NATS.Client.JetStream.NatsJSContext(raw);
        await js.CreateStreamAsync(new NATS.Client.JetStream.Models.StreamConfig(NatsEventBus.StreamName, [Subjects.All]), ct);

        await using (var bus = await Connect(BusPermissions.Simulator))
        {
            await bus.PublishAsync(Event("crew-sim-0001", Subjects.CrewPosition, "crew-sim", new CrewPosition("crew-a", "section-4", 6)), ct);
            await bus.PublishAsync(Event("sim-0001", Subjects.BlastFired, ScenarioRun.Source, new SimTick()), ct);
        }

        var operations = (await js.GetStreamAsync(NatsEventBus.StreamName, cancellationToken: ct)).Info;
        var workers = (await js.GetStreamAsync(NatsEventBus.WorkerDataStreamName, cancellationToken: ct)).Info;
        Assert.Equal(AuditStreams.Operations.Subjects, operations.Config.Subjects);
        Assert.Equal((AuditStreams.Operations.MaxAge, 1L), (operations.Config.MaxAge, operations.State.Messages));
        Assert.Equal((AuditStreams.WorkerData.MaxAge, 1L), (workers.Config.MaxAge, workers.State.Messages));
    }

    [Fact]
    public async Task Every_process_connects_with_its_demo_password_and_publishes_its_own_subjects()
    {
        foreach (var principal in BusPermissions.Live.Where(p => p.Publish.Count > 0))
        {
            var own = principal.Publish.First(s => !s.Contains('*', StringComparison.Ordinal) && !s.Contains('>', StringComparison.Ordinal));
            Assert.True(await TryPublish(principal.User, Event($"{principal.User}-0001", own, principal.Sources[0], new SimTick())), $"{principal.User} on {own}");
        }

        var wrong = new NATS.Client.Core.NatsConnection(new NATS.Client.Core.NatsOpts
        {
            Url = url,
            AuthOpts = new NATS.Client.Core.NatsAuthOpts { Username = BusPermissions.Safety, Password = "wrong" },
            MaxReconnectRetry = 0,
        });
        await Assert.ThrowsAnyAsync<Exception>(async () => await wrong.ConnectAsync());
        await wrong.DisposeAsync();
    }
}
