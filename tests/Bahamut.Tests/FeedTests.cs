using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Demo.Kernel;
using Bahamut.Presentation;
using Bahamut.Scenario;
using Bahamut.Web;
using Microsoft.Extensions.Logging.Abstractions;

namespace Bahamut.Tests;

/// <summary>Increment 10: the agent feed's presentation logic (package-free) and the web's bus listener.</summary>
public class FeedTests
{
    private static async Task<IReadOnlyList<BusEvent>> MainRun() =>
        await new DemoKernel(DemoComponents.Create())
            .RunAsync(ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast()), TestContext.Current.CancellationToken);

    private static async Task<(Feed Feed, IReadOnlyList<BusEvent> Log)> MainFeed()
    {
        var log = await MainRun();
        var feed = new Feed();
        foreach (var evt in log)
        {
            Assert.NotNull(feed.Add(evt));
        }

        return (feed, log);
    }

    private static FeedEntry Entry(FeedSnapshot snapshot, string id) => snapshot.Entries.Single(e => e.Id == id);

    private static BusEvent Event(string id, string subject = Subjects.BlastFired, string source = ScenarioCompiler.Source, long at = 0) =>
        BusEvent.Create(id, subject, at, source, new BlastFired("section-3"));

    // ---- The main scenario as the feed shows it ------------------------------------------------------

    [Fact]
    public async Task Every_event_of_the_main_run_becomes_one_entry_with_the_kernels_text()
    {
        var (feed, log) = await MainFeed();
        var snapshot = feed.Snapshot;

        Assert.Equal(1, snapshot.Run);
        Assert.Equal(log.Select(e => e.Id), snapshot.Entries.Select(e => e.Id));
        Assert.Equal(Enumerable.Range(1, log.Count).Select(i => (long)i), snapshot.Entries.Select(e => e.Sequence));
        Assert.Equal(log.Select(EventText.Describe), snapshot.Entries.Select(e => e.Text));
        Assert.Equal(log[^1].SimTimeMs, snapshot.LatestSimTimeMs);
        Assert.Equal("risk.recommendation", snapshot.Entries.Single(e => e.Id == "safety-risk-0003").Subject);
    }

    [Fact]
    public async Task Entries_are_grouped_by_who_published_them()
    {
        var snapshot = (await MainFeed()).Feed.Snapshot;

        Assert.Equal(FeedCategory.World, Entry(snapshot, "sim-0001").Category);          // crew position
        Assert.Equal(FeedCategory.Telemetry, Entry(snapshot, "sim-0003").Category);      // initial fleet state
        Assert.Equal(FeedCategory.Sensor, Entry(snapshot, "sim-0007").Category);         // seismic
        Assert.Equal(FeedCategory.Safety, Entry(snapshot, "exclusion-zone-0001").Category);
        Assert.Equal(FeedCategory.Safety, Entry(snapshot, "safety-envelope-0003").Category);
        Assert.Equal(FeedCategory.Agent, Entry(snapshot, "safety-risk-0003").Category);
        Assert.Equal(FeedCategory.Decision, Entry(snapshot, "sim-0008").Category);       // human.decision
        Assert.Equal(FeedCategory.World, Entry(snapshot, "crew-sim-0001").Category);
        Assert.Equal(FeedCategory.World, Entry(snapshot, "sim-0010").Category);          // survey report
        Assert.Equal(FeedCategory.Control, Entry(snapshot, "sim-0011").Category);        // kill switch
    }

    [Fact]
    public async Task Tones_mark_what_needs_attention()
    {
        var snapshot = (await MainFeed()).Feed.Snapshot;

        Assert.Equal(FeedTone.Alert, Entry(snapshot, "exclusion-zone-0001").Tone);       // section-3 locked
        Assert.Equal(FeedTone.Alert, Entry(snapshot, "exclusion-zone-0002").Tone);       // halt
        Assert.Equal(FeedTone.Notice, Entry(snapshot, "safety-risk-0001").Tone);         // yellow
        Assert.Equal(FeedTone.Alert, Entry(snapshot, "safety-risk-0002").Tone);          // orange
        Assert.Equal(FeedTone.Alert, Entry(snapshot, "safety-risk-0003").Tone);          // recommendation
        Assert.Equal(FeedTone.Warning, Entry(snapshot, "safety-envelope-0003").Tone);    // E3 rejection
        Assert.Equal(FeedTone.Normal, Entry(snapshot, "safety-envelope-0006").Tone);     // approval (the stop at the decline)
        Assert.Equal(FeedTone.Notice, Entry(snapshot, "sim-0008").Tone);                 // approved withdrawal
        Assert.Equal(FeedTone.Warning, Entry(snapshot, "shift-planning-0001").Tone);     // fatigue flagged
        Assert.Equal(FeedTone.Notice, Entry(snapshot, "sim-0010").Tone);                 // survey report
        Assert.Equal(FeedTone.Warning, Entry(snapshot, "fleet-dispatch-0011").Tone);     // manual dispatch recommended for truck-c
        Assert.Equal(FeedTone.Alert, Entry(snapshot, "sim-0011").Tone);                  // kill switch
        Assert.Equal(FeedTone.Warning, Entry(snapshot, "fleet-sim-0011").Tone);          // manual dispatch
        Assert.Equal(FeedTone.Normal, Entry(snapshot, "fleet-sim-0002").Tone);
    }

    [Fact]
    public async Task Recommendations_for_a_person_are_flagged_and_carry_rationale_and_evidence()
    {
        var (feed, log) = await MainFeed();
        var snapshot = feed.Snapshot;

        Assert.Equal(
            ["safety-risk-0003", "fleet-dispatch-0006", "maintenance-0002", "shift-planning-0001", "fleet-dispatch-0011"], // act 2's window is booked by the agent, not a person's (increment 23)
            snapshot.Entries.Where(e => e.NeedsDecision).Select(e => e.Id));

        var recommendation = Entry(snapshot, "safety-risk-0003");
        Assert.True(recommendation.HasDetails);
        Assert.Equal("template", recommendation.Rationale?.Model);
        Assert.Equal(log.Single(e => e.Id == "safety-risk-0003").Read<RiskRecommendation>().Evidence, recommendation.Evidence);

        // The approved command is a copy of the proposal: its rationale shows once, with the proposal.
        Assert.NotNull(Entry(snapshot, "fleet-dispatch-0003").Rationale);
        Assert.Null(Entry(snapshot, "safety-envelope-0007").Rationale);
        Assert.False(Entry(snapshot, "sim-0001").HasDetails);
    }

    [Fact]
    public async Task Agent_activity_follows_outputs_and_kill_switches()
    {
        var log = await MainRun();
        var feed = new Feed();
        foreach (var evt in log.TakeWhile(e => e.Id != "fleet-dispatch-0002"))
        {
            feed.Add(evt);
        }

        Assert.Equal("safety-risk", feed.Snapshot.ActiveAgent);

        foreach (var evt in log.SkipWhile(e => e.Id != "fleet-dispatch-0002"))
        {
            feed.Add(evt);
        }

        var snapshot = feed.Snapshot;
        Assert.Equal("fleet-dispatch", snapshot.ActiveAgent);
        Assert.Equal(Feed.AgentNames, snapshot.Agents.Select(a => a.Name));
        Assert.Equal([3, 11, 2, 1], snapshot.Agents.Select(a => a.Outputs)); // with the advice to truck-d (increment 26b)
        Assert.Equal([false, true, false, false], snapshot.Agents.Select(a => a.Killed));
        Assert.Equal("shift-planning-0001", snapshot.Agents[3].LastEventId);
        Assert.Equal(SimClock.Parse("T+15:00"), snapshot.Agents[3].LastSimTimeMs);

        // What each agent did last, in plain words (increment 18g).
        Assert.Equal(
            [
                "Withdraw everyone from section-4",
                "No safe route for truck-c: a person takes over",
                "Repair fan-4b now, needs a fitter",
                "crew-a to section-1 for the rest of the shift; flags the fitter",
            ],
            snapshot.Agents.Select(a => a.Last));

        feed.Add(BusEvent.Create("resume-1", Subjects.KillSwitch("fleet-dispatch"), log[^1].SimTimeMs, "presenter", new ControlCommand(ControlCommand.Resume, "fleet-dispatch")));
        Assert.False(feed.Snapshot.Agents[1].Killed);
    }

    [Fact]
    public async Task An_agent_warns_after_three_route_proposals_for_one_truck_rejected_in_a_row_while_fresh()
    {
        var log = await MainRun();
        var feed = new Feed();
        AgentActivity Dispatch() => feed.Snapshot.Agents.Single(a => a.Name == "fleet-dispatch");
        void Until(string id)
        {
            foreach (var evt in log.SkipWhile(e => feed.Snapshot.Entries.Any(x => x.Id == e.Id)).TakeWhile(e => e.Id != id))
            {
                feed.Add(evt);
            }
        }

        // Act 3: two rejections are no warning yet; the third for truck-a is (increment 19).
        Until("safety-envelope-0005");
        Assert.Equal(2, Dispatch().RejectedInARow);
        Assert.Null(Dispatch().WarningAt(SimClock.Parse("T+12:00")));
        feed.Add(log.Single(e => e.Id == "safety-envelope-0005"));
        Assert.Equal("3 proposals rejected in a row", Dispatch().WarningAt(SimClock.Parse("T+12:00")));

        // The approved stop is no route: it does not count. Five simulated minutes later the warning has faded.
        Until("sim-0010");
        Assert.Equal(3, Dispatch().RejectedInARow);
        Assert.Null(Dispatch().WarningAt(SimClock.Parse("T+17:01")));

        // Act 5: rejections for truck-c start over, so the chip warns about the three routes into locked section-3.
        Until("sim-0011");
        Assert.Equal((3, "truck-c"), (Dispatch().RejectedInARow, Dispatch().RejectedTruck));
        Assert.Equal("3 proposals rejected in a row", Dispatch().WarningAt(SimClock.Parse("T+20:30")));
        Assert.All(feed.Snapshot.Agents.Where(a => a.Name != "fleet-dispatch"), a => Assert.Null(a.WarningAt(SimClock.Parse("T+20:30"))));

        // An approval starts over.
        Assert.Null((Dispatch() with { RejectedInARow = 0 }).WarningAt(SimClock.Parse("T+20:30")));
    }

    [Fact]
    public void The_feed_knows_every_agent_and_the_first_scenario_event()
    {
        var agents = DemoComponents.Create().Select(c => c.Name).Where(n => Feed.CategoryOf(Event("x", Subjects.RiskZone, n)) == FeedCategory.Agent);
        Assert.Equal(Feed.AgentNames, agents);

        Assert.Equal(Feed.FirstScenarioEventId, ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast())[0].Event!.Id);
    }

    // ---- Filters ---------------------------------------------------------------------------------------

    [Fact]
    public async Task Hiding_sensor_noise_removes_sensor_readings_and_fleet_telemetry_only()
    {
        var (feed, log) = await MainFeed();
        var entries = feed.Snapshot.Entries;

        var quiet = new FeedFilter(HideSensorNoise: true).Apply(entries);

        var noisy = log.Where(e => e.Subject is Subjects.FleetState or Subjects.SensorSeismic or Subjects.SensorVentVibration).Select(e => e.Id).ToHashSet();
        Assert.Equal(18, noisy.Count); // 2 sensor readings, 4 initial and 12 simulated fleet states (truck-b and truck-d at work, increments 26a and 26b)
        Assert.Equal(entries.Count - noisy.Count, quiet.Count);
        Assert.DoesNotContain(quiet, e => noisy.Contains(e.Id));
    }

    [Fact]
    public async Task Filter_by_source_and_newest_first()
    {
        var entries = (await MainFeed()).Feed.Snapshot.Entries;

        var all = new FeedFilter().Apply(entries);
        Assert.Equal(entries.Reverse().Select(e => e.Id), all.Select(e => e.Id));

        var envelope = new FeedFilter(Source: "safety-envelope").Apply(entries);
        Assert.Equal(Enumerable.Range(1, 12).Reverse().Select(n => $"safety-envelope-{n:D4}"), envelope.Select(e => e.Id));
    }

    // ---- Runs, duplicates, capacity, notifications -----------------------------------------------------

    [Fact]
    public void A_new_run_clears_the_feed_and_duplicates_are_ignored()
    {
        var feed = new Feed();
        Assert.NotNull(feed.Add(Event("sim-0001")));
        Assert.NotNull(feed.Add(Event("sim-0002")));
        Assert.Null(feed.Add(Event("sim-0002")));
        Assert.Equal(2, feed.Snapshot.Entries.Count);

        // Events before the first scenario event (UI started mid-run) belong to run 0.
        var late = new Feed();
        late.Add(Event("safety-risk-0001", Subjects.RiskZone, "safety-risk"));
        Assert.Equal(0, late.Snapshot.Run);

        var again = feed.Add(Event("sim-0001", at: 5));
        Assert.Equal(1, again?.Sequence);
        Assert.Equal(2, feed.Snapshot.Run);
        Assert.Equal(["sim-0001"], feed.Snapshot.Entries.Select(e => e.Id));
        Assert.Equal(5, feed.Snapshot.LatestSimTimeMs);
    }

    [Fact]
    public void Only_the_newest_entries_up_to_the_capacity_are_kept()
    {
        var feed = new Feed(capacity: 3);
        foreach (var i in Enumerable.Range(1, 5))
        {
            feed.Add(Event($"sim-{i:D4}"));
        }

        Assert.Equal(["sim-0003", "sim-0004", "sim-0005"], feed.Snapshot.Entries.Select(e => e.Id));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Feed(capacity: 0));
    }

    [Fact]
    public void Changes_are_announced_once_each()
    {
        var feed = new Feed();
        var changes = 0;
        feed.Changed += () => changes++;

        feed.Add(Event("sim-0001"));
        feed.Add(Event("sim-0001-dup", at: 1));
        feed.Add(Event("sim-0001-dup", at: 1));
        feed.SetBusConnected(true);
        feed.SetBusConnected(true);
        feed.SetBusConnected(false);

        Assert.Equal(4, changes);
        Assert.False(feed.Snapshot.BusConnected);
    }

    // ---- Web: bus listener -------------------------------------------------------------------------------

    [Fact]
    public async Task Listener_feeds_every_bus_event_and_reconnects_after_a_failure()
    {
        var ct = TestContext.Current.CancellationToken;
        var feed = new Feed();
        var map = new MineMap();
        var inbox = new Inbox();
        var panel = new LiveControl();
        var bus = new InMemoryEventBus();
        var attempts = 0;
        Task<IEventBus> Connect(CancellationToken _) =>
            ++attempts == 1 ? throw new InvalidOperationException("no bus yet") : Task.FromResult<IEventBus>(new NonDisposingBus(bus));

        using var reveal = new RevealPump(new RevealQueue(), feed, map, TimeProvider.System);
        using var listener = new FeedListener(feed, reveal, inbox, panel, new KpiStrip(), new ShowMode(), Connect, NullLogger<FeedListener>.Instance, TimeProvider.System);
        await reveal.StartAsync(ct);
        await listener.StartAsync(ct);

        await WaitFor(() => feed.Snapshot.BusConnected && bus.SubscriberCount == 1, ct);
        Assert.Equal(2, attempts);

        await bus.PublishAsync(Event("sim-0001"), ct);
        await bus.PublishAsync(Event("safety-risk-0001", Subjects.RiskZone, "safety-risk"), ct);
        await WaitFor(() => feed.Snapshot.Entries.Count == 2, ct);
        Assert.Equal("safety-risk", feed.Snapshot.ActiveAgent);
        Assert.Equal(1, map.Snapshot.Run);
        Assert.Equal(1, inbox.Snapshot.Run);
        Assert.Equal(1, panel.Snapshot.Run);

        await listener.StopAsync(ct);
        await reveal.StopAsync(ct);
        Assert.False(feed.Snapshot.BusConnected);
    }

    private static async Task WaitFor(Func<bool> condition, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (!condition())
        {
            await Task.Delay(20, timeout.Token);
        }
    }

    /// <summary>Hands the listener a shared in-memory bus without letting it dispose it.</summary>
    private sealed class NonDisposingBus(IEventBus inner) : IEventBus
    {
        public Task PublishAsync(BusEvent evt, CancellationToken cancellationToken = default) => inner.PublishAsync(evt, cancellationToken);

        public IAsyncEnumerable<BusEvent> SubscribeAsync(string subjectPattern, CancellationToken cancellationToken = default) =>
            inner.SubscribeAsync(subjectPattern, cancellationToken);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
