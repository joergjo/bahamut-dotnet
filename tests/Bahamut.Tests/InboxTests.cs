using System.Text.Json;
using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Demo.Kernel;
using Bahamut.Presentation;
using Bahamut.Scenario;
using Bahamut.Simulator;
using Bahamut.Web;
using Microsoft.Extensions.Logging.Abstractions;

namespace Bahamut.Tests;

/// <summary>Increment 12: the safety officer inbox and live decisions (decision 0008).</summary>
public class InboxTests
{
    private const string Recommendation = "rec-section-4-orange-sim-0007";
    private const string ScriptedDecisionId = "sim-0008";

    /// <summary>The brought-forward maintenance window the safety officer rejects at the second gate (T+16:00, increment 18e).</summary>
    private const string Repair = "maint-fan-4b-crew-sim-0001";

    private static readonly Lazy<IReadOnlyList<BusEvent>> Golden = new(() =>
        [.. File.ReadAllLines(Path.Combine(TestPaths.RepositoryRoot(), "tests", "golden", "seismic-after-blast.jsonl"))
            .Where(l => l.Length > 0)
            .Select(l => JsonSerializer.Deserialize<BusEvent>(l, BahamutJson.Options)!)]);

    private static IReadOnlyList<ScheduledItem> MainScript() => ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast());

    private static Inbox Fill(IEnumerable<BusEvent> events)
    {
        var inbox = new Inbox();
        foreach (var evt in events)
        {
            inbox.Add(evt);
        }

        return inbox;
    }

    private static BusEvent Status(string id, long at, SimStatus status) => BusEvent.Create(id, Subjects.SimStatus, at, ScenarioCompiler.Source, status);

    // ---- Step actors ---------------------------------------------------------------------------------

    [Fact]
    public void Compiler_marks_who_takes_each_step_without_changing_ids()
    {
        var items = MainScript();

        Assert.All(items.Where(i => i.IsPause), i => Assert.Equal(StepActor.Presenter, i.Actor));
        Assert.Equal([ScriptedDecisionId, "sim-0009"], items.Where(i => i.Actor == StepActor.SafetyOfficer).Select(i => i.Event!.Id));
        Assert.Equal(
            [$"{Subjects.KillSwitch("fleet-dispatch")} kill", $"{Subjects.KillSwitch("fleet-dispatch")} resume"], // acts 5 and 6 (increment 37)
            items.Where(i => i.Actor == StepActor.Presenter && !i.IsPause).Select(i => $"{i.Event!.Subject} {i.Event.Read<ControlCommand>().Action}"));
        Assert.All(items.Where(i => !i.IsPause && i.Event!.Subject is not Subjects.HumanDecision && !Subjects.IsKillSwitch(i.Event.Subject, out _)),
            i => Assert.Equal(StepActor.World, i.Actor));
        Assert.Equal(Golden.Value.Where(e => e.Source == ScenarioCompiler.Source).Select(e => e.Id), items.Where(i => !i.IsPause).Select(i => i.Event!.Id));
    }

    // ---- Handover ------------------------------------------------------------------------------------

    [Fact]
    public async Task A_persons_matching_event_opens_the_gate_but_the_script_and_other_items_do_not()
    {
        var ct = TestContext.Current.CancellationToken;
        var step = MainScript().Single(i => i.Event?.Id == ScriptedDecisionId);
        var handover = new ScenarioHandover([StepActor.SafetyOfficer]);
        Assert.True(handover.IsHandedOver(step));
        Assert.False(handover.IsHandedOver(MainScript().First(i => i.IsPause)));
        Assert.Equal(("safety-officer", Recommendation), ScenarioHandover.Describe(step));

        var gate = handover.WaitAsync(step, ct);
        handover.Observe(step.Event!); // the script itself never counts
        handover.Observe(BusEvent.Create("inbox-other", Subjects.HumanDecision, 0, Inbox.Source, new HumanDecision("rec-other", DecisionOutcome.Approved, "safety-officer")));
        Assert.False(gate.IsCompleted);

        // A rejection decides as well: the gate opens on either outcome.
        Assert.True(handover.Observe(BusEvent.Create($"inbox-{Recommendation}", Subjects.HumanDecision, 0, Inbox.Source, new HumanDecision(Recommendation, DecisionOutcome.Rejected, "safety-officer"))));
        await gate;

        // Decided before the gate was reached: it opens at once.
        Assert.True(handover.WaitAsync(step, ct).IsCompletedSuccessfully);
    }

    [Fact]
    public void Presenter_steps_match_on_action_and_target()
    {
        var kill = MainScript().Single(i => i.Event is { } e && Subjects.IsKillSwitch(e.Subject, out _) && e.Read<ControlCommand>().SwitchesOff).Event!;
        var resume = BusEvent.Create("p-1", kill.Subject, 0, "presenter-panel", new ControlCommand(ControlCommand.Resume, "fleet-dispatch"));
        var panelKill = BusEvent.Create("p-2", kill.Subject, 0, "presenter-panel", new ControlCommand(ControlCommand.Kill, "fleet-dispatch"));

        Assert.Equal(ScenarioHandover.KeyOf(kill), ScenarioHandover.KeyOf(panelKill));
        Assert.NotEqual(ScenarioHandover.KeyOf(kill), ScenarioHandover.KeyOf(resume));
        Assert.Null(ScenarioHandover.KeyOf(Golden.Value[0]));
    }

    // ---- Simulator runner ----------------------------------------------------------------------------

    [Fact]
    public async Task With_the_inbox_live_the_simulator_waits_at_the_scripted_decision_until_the_inbox_decides()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var bus = new InMemoryEventBus();
        var handover = new ScenarioHandover([StepActor.SafetyOfficer]);
        var (listening, stop) = Listen(bus, handover, ct);
        var run = new SimulationRunner(bus, TextWriter.Null, handover: handover).RunAsync(MainScript(), 30, fast: true, ct);

        var waiting = await WaitForAsync(bus, e => e.Subject == Subjects.SimStatus && e.Read<SimStatus>().State == SimState.Waiting, ct);
        var status = waiting.Read<SimStatus>();
        Assert.Equal((SimClock.Parse("T+15:00"), "safety-officer", Recommendation), (waiting.SimTimeMs, status.WaitingForRole, status.WaitingFor));
        Assert.False(run.IsCompleted);
        Assert.DoesNotContain(bus.Log, e => e.Id == ScriptedDecisionId);
        Assert.DoesNotContain(bus.Log, e => e.SimTimeMs > waiting.SimTimeMs);

        // The inbox stamps its decision with the gate's time. (No agents run here; the recommendation comes from the golden log.)
        var inbox = Fill([.. bus.Log, Golden.Value.Single(e => e.Id == "safety-risk-0003")]);
        var decision = inbox.Decide(SignedIn.SafetyOfficer, Recommendation, DecisionOutcome.Approved, "go")!;
        Assert.Equal(waiting.SimTimeMs, decision.SimTimeMs);
        await bus.PublishAsync(decision, ct);

        // The second gate (T+16:00) says what the script would decide; the inbox offers it, the person decides.
        var repairGate = await WaitForAsync(bus, e => e.Subject == Subjects.SimStatus && e.Read<SimStatus>() is { State: SimState.Waiting, WaitingFor: Repair }, ct);
        Assert.Equal(
            (SimClock.Parse("T+16:00"), (DecisionOutcome?)DecisionOutcome.Rejected, "Section-4 is orange and the fitter would exceed the 10-hour limit"),
            (repairGate.SimTimeMs, repairGate.Read<SimStatus>().ScriptedOutcome, repairGate.Read<SimStatus>().ScriptedComment));
        inbox = Fill([.. bus.Log, Golden.Value.Single(e => e.Id == "safety-risk-0003"), Golden.Value.Single(e => e.Id == "maintenance-0002")]);
        await bus.PublishAsync(inbox.Decide(SignedIn.SafetyOfficer, Repair, DecisionOutcome.Rejected, "no")!, ct);
        await run.WaitAsync(TimeSpan.FromSeconds(10), ct);

        var log = bus.Log;
        Assert.DoesNotContain(log, e => e.Id is ScriptedDecisionId or "sim-0009");
        Assert.Equal(2, log.Count(e => e.Subject == Subjects.HumanDecision));
        Assert.Equal(
            [SimState.Waiting, SimState.Running, SimState.Waiting, SimState.Running, SimState.Finished],
            log.Where(e => e.Subject == Subjects.SimStatus).Select(e => e.Read<SimStatus>().State));
        Assert.Contains(log, e => e.Id == "sim-0010"); // later scripted ids are unchanged
        await stop();
        await listening;
    }

    [Fact]
    public async Task A_decision_made_before_the_gate_opens_it_at_once_and_without_the_switch_the_script_decides()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var bus = new InMemoryEventBus();
        var handover = new ScenarioHandover([StepActor.SafetyOfficer]);
        handover.Observe(BusEvent.Create($"inbox-{Recommendation}", Subjects.HumanDecision, SimClock.Parse("T+12:00"), Inbox.Source, new HumanDecision(Recommendation, DecisionOutcome.Approved, Inbox.Role)));
        handover.Observe(BusEvent.Create($"inbox-{Repair}", Subjects.HumanDecision, SimClock.Parse("T+15:00"), Inbox.Source, new HumanDecision(Repair, DecisionOutcome.Rejected, Inbox.Role)));

        await new SimulationRunner(bus, TextWriter.Null, handover: handover).RunAsync(MainScript(), 30, fast: true, ct).WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.DoesNotContain(bus.Log, e => e.Id == ScriptedDecisionId);

        await using var scripted = new InMemoryEventBus();
        await new SimulationRunner(scripted, TextWriter.Null).RunAsync(MainScript(), 30, fast: true, ct);
        Assert.Equal(
            [.. MainScript().Where(i => !i.IsPause).Select(i => i.Event!.Id), "sim-status-0001"],
            scripted.Log.Select(e => e.Id));
        Assert.Equal(SimState.Finished, scripted.Log[^1].Read<SimStatus>().State);
    }

    [Fact]
    public async Task The_presenter_can_skip_a_gate_and_then_nothing_is_decided()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var bus = new InMemoryEventBus();
        var presses = System.Threading.Channels.Channel.CreateUnbounded<bool>();
        var log = new StringWriter();
        var handover = new ScenarioHandover([StepActor.SafetyOfficer]);
        var run = new SimulationRunner(bus, log, async token => await presses.Reader.ReadAsync(token), handover: handover)
            .RunAsync(MainScript(), 30, fast: true, ct);

        // The pause at T+12:00 (act 3 is a chapter of it, increment 18g), two gates (T+15:00, T+16:00), the act 5 and act 6 pauses.
        foreach (var (state, count) in new[] { (SimState.Paused, 1), (SimState.Waiting, 1), (SimState.Waiting, 2), (SimState.Paused, 2), (SimState.Paused, 3) })
        {
            await WaitForAsync(bus, _ => bus.Log.Count(e => e.Subject == Subjects.SimStatus && e.Read<SimStatus>().State == state) >= count, ct);
            presses.Writer.TryWrite(true);
        }

        await run.WaitAsync(TimeSpan.FromSeconds(10), ct);

        Assert.DoesNotContain(bus.Log, e => e.Subject == Subjects.HumanDecision);
        Assert.Contains("gate skipped by the presenter; nothing was decided", log.ToString(), StringComparison.Ordinal);
    }

    // ---- Kernel equivalence --------------------------------------------------------------------------

    [Fact]
    public async Task An_inbox_approval_at_the_gate_gives_the_kernels_decisions_and_input_hashes()
    {
        var ct = TestContext.Current.CancellationToken;
        var items = ScenarioCompiler.Schedule(BuiltInScenarios.SeismicAfterBlast()).ToList();
        var index = items.FindIndex(i => i.Event?.Id == ScriptedDecisionId);
        var gateTime = items[index].SimTimeMs;

        // What the inbox has seen when the simulator waits at T+15:00.
        var inbox = Fill([.. Golden.Value.TakeWhile(e => e.Id != ScriptedDecisionId), Status("sim-status-0003", gateTime, new SimStatus(SimState.Waiting, null, "safety-officer", Recommendation))]);
        Assert.Equal(Recommendation, inbox.Snapshot.Gate?.WaitingFor);
        var decision = inbox.Decide(SignedIn.SafetyOfficer, Recommendation, DecisionOutcome.Approved, "Withdraw crew-a as recommended")!;
        items[index] = new ScheduledItem(decision.SimTimeMs, decision, null, StepActor.SafetyOfficer);

        var live = await new DemoKernel(DemoComponents.Create()).RunAsync(items, ct);

        // Line by line in the golden-log format: only the decision itself differs (id and source), and with its id the cause its
        // effects name (increment 30a).
        var expected = File.ReadAllLines(Path.Combine(TestPaths.RepositoryRoot(), "tests", "golden", "seismic-after-blast.jsonl")).Where(l => l.Length > 0)
            .Select(l => l.Replace($"\"cause\":\"{ScriptedDecisionId}\"", $"\"cause\":\"inbox-{Recommendation}\"", StringComparison.Ordinal)).ToList();
        var actual = EventLog.ToJsonLines(live).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(expected.Count, actual.Length);
        var decisionLine = expected.FindIndex(l => l.Contains($"\"id\":\"{ScriptedDecisionId}\"", StringComparison.Ordinal));
        Assert.Equal(
            expected[decisionLine].Replace($"\"id\":\"{ScriptedDecisionId}\"", $"\"id\":\"inbox-{Recommendation}\"", StringComparison.Ordinal)
                .Replace("\"source\":\"simulator\"", $"\"source\":\"{Inbox.Source}\"", StringComparison.Ordinal),
            actual[decisionLine]);
        Assert.Equal(expected.Where((_, i) => i != decisionLine), actual.Where((_, i) => i != decisionLine));
    }

    // ---- Inbox model ---------------------------------------------------------------------------------

    [Fact]
    public void After_the_main_run_the_scripted_approval_and_the_superseded_window_have_left_the_inbox()
    {
        var inbox = Fill(Golden.Value).Snapshot;

        // truck-a and truck-c wait in manual dispatch after the act 5 kill switch, so a person may dispatch them (increment 16);
        // truck-c's item supersedes Fleet Dispatch's hand-over recommendation (increment 18g). Act 6 hands both back to Fleet
        // Dispatch, so their items close (increment 37). The repair brought forward was rejected at T+16:00 (increment 18e); the
        // roster stays open.
        Assert.Equal(["roster-crew-a-crew-sim-0001"], inbox.Open.Select(i => i.Id));
        Assert.All(["dispatch-truck-a-fleet-sim-0011", "dispatch-truck-c-fleet-sim-0012"], id => Assert.Equal(InboxItemState.Superseded, inbox.Decided.Single(i => i.Id == id).State));
        Assert.Equal(InboxItemState.Superseded, inbox.Decided.Single(i => i.Id == "rec-truck-c-manual-safety-envelope-0010").State);
        Assert.Equal(InboxItemState.Superseded, inbox.Decided.Single(i => i.Id == "rec-truck-a-manual-safety-envelope-0005").State); // act 3 (increment 19)
        var roster = inbox.Open[0];
        Assert.Equal((InboxItemKind.ShiftRoster, 1, false), (roster.Kind, roster.Flags.Count, roster.Effect.ApproveHasEffect));

        var withdraw = inbox.Decided.Single(i => i.Id == Recommendation);
        Assert.Equal((InboxItemState.Approved, InboxItemKind.WithdrawCrew, TarpLevel.Orange, "T. Mokoena, safety officer (simulator)", ScriptedDecisionId),
            (withdraw.State, withdraw.Kind, withdraw.Level, withdraw.DecidedBy, withdraw.DecisionEventId));
        Assert.True(withdraw.Effect.ApproveHasEffect);
        Assert.NotNull(withdraw.Rationale);
        Assert.Equal("safety-risk-0003", withdraw.EventId);
        Assert.DoesNotContain(inbox.Open.Concat(inbox.Decided), i => i.Id == "maint-fan-4b-sim-0006"); // booked by Maintenance, never a person's item (increment 23)
        var repair = inbox.Decided.Single(i => i.Id == "maint-fan-4b-crew-sim-0001");
        Assert.Equal((InboxItemState.Rejected, "sim-0009", "Section-4 is orange and the fitter would exceed the 10-hour limit"), (repair.State, repair.DecisionEventId, repair.Comment));
        Assert.Null(inbox.Gate);
        Assert.Equal(SimClock.Parse("T+1:29:00"), inbox.LatestSimTimeMs); // the clock ran on after the script (decision 0013); truck-c starts dumping (increment 37)
    }

    [Fact]
    public void A_decision_is_built_exactly_once_and_leaves_the_inbox_when_it_comes_back()
    {
        var inbox = Fill(Golden.Value.TakeWhile(e => e.Id != ScriptedDecisionId));
        var changes = 0;
        inbox.Changed += () => changes++;

        // Increment 29: only the safety officer decides; the controller's or the presenter's click builds nothing.
        Assert.Null(inbox.Decide(SignedIn.Controller, Recommendation, DecisionOutcome.Approved));
        Assert.Null(inbox.Decide(SignedIn.Presenter, Recommendation, DecisionOutcome.Approved));
        Assert.Equal(0, changes);

        var decision = inbox.Decide(SignedIn.SafetyOfficer, Recommendation, DecisionOutcome.Rejected, "  Hold on  ");
        Assert.NotNull(decision);
        Assert.Null(inbox.Decide(SignedIn.SafetyOfficer, Recommendation, DecisionOutcome.Approved)); // second click, other browser
        Assert.Null(inbox.Decide(SignedIn.SafetyOfficer, "rec-unknown", DecisionOutcome.Approved));
        Assert.Equal("Thandi Mokoena", decision!.Read<HumanDecision>().Person);
        Assert.Equal(InboxItemState.Sent, inbox.Snapshot.Open.Single(i => i.Id == Recommendation).State);

        var payload = decision.Read<HumanDecision>();
        Assert.Equal(($"inbox-{Recommendation}", Inbox.Source, Subjects.HumanDecision), (decision.Id, decision.Source, decision.Subject));
        Assert.Equal((Recommendation, DecisionOutcome.Rejected, Inbox.Role, "Hold on"), (payload.RecommendationId, payload.Outcome, payload.Role, payload.Comment));
        Assert.Equal(SimClock.Parse("T+12:00"), decision.SimTimeMs); // the latest time seen

        Assert.True(inbox.Add(decision));
        Assert.False(inbox.Add(decision)); // redelivered
        var decided = inbox.Snapshot.Decided.Single(i => i.Id == Recommendation);
        Assert.Equal((InboxItemState.Rejected, "T. Mokoena, safety officer (inbox)", "Hold on"), (decided.State, decided.DecidedBy, decided.Comment));
        Assert.DoesNotContain(inbox.Snapshot.Open, i => i.Id == Recommendation);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void A_failed_publish_reopens_the_item()
    {
        var inbox = Fill(Golden.Value.TakeWhile(e => e.Id != ScriptedDecisionId));
        Assert.NotNull(inbox.Decide(SignedIn.SafetyOfficer, Recommendation, DecisionOutcome.Approved));

        inbox.Revert(Recommendation);

        Assert.Equal(InboxItemState.Open, inbox.Snapshot.Open.Single(i => i.Id == Recommendation).State);
        Assert.NotNull(inbox.Decide(SignedIn.SafetyOfficer, Recommendation, DecisionOutcome.Approved));
    }

    [Fact]
    public void Every_kind_says_whether_approving_has_an_effect()
    {
        // Withdraw crew, manual dispatch, maintenance window, shift roster, dispatch truck.
        Assert.Equal(
            [true, true, false, false, true],
            Enum.GetValues<InboxItemKind>().Select(k => Inbox.EffectOf(k).ApproveHasEffect));
        Assert.All([InboxItemKind.MaintenanceWindow, InboxItemKind.ShiftRoster], k => Assert.StartsWith("Logged only", Inbox.EffectOf(k).OnApprove, StringComparison.Ordinal));

        var inbox = new Inbox();
        inbox.Add(BusEvent.Create("fleet-dispatch-0009", Subjects.FleetRecommendation, 0, "fleet-dispatch",
            new FleetRecommendation("fleet-rec-truck-a", "fleet-dispatch", "0.1.0", "truck-a", "Manual dispatch", DecisionType.HumanDecision, ["e-1"], "sha256:x")));
        inbox.Add(BusEvent.Create("safety-risk-0009", Subjects.RiskRecommendation, 0, "safety-risk",
            new RiskRecommendation("rec-advisory", "safety-risk", "0.2.0", "section-1", new TarpRef("T", TarpLevel.Yellow), "watch", DecisionType.Advisory, [], "sha256:y")));

        var item = Assert.Single(inbox.Snapshot.Open);
        Assert.Equal((InboxItemKind.ManualDispatch, "truck-a waits safely"), (item.Kind, item.Title)); // no position known yet
    }

    [Fact]
    public void The_gate_shows_while_the_simulator_waits_and_a_new_run_clears_the_inbox()
    {
        var inbox = Fill(Golden.Value.TakeWhile(e => e.Id != ScriptedDecisionId));
        inbox.Add(Status("sim-status-0003", SimClock.Parse("T+15:00"), new SimStatus(SimState.Waiting, null, "safety-officer", Recommendation)));
        Assert.Equal(SimClock.Parse("T+15:00"), inbox.Snapshot.LatestSimTimeMs);
        inbox.Add(Status("sim-status-0004", SimClock.Parse("T+15:00"), new SimStatus(SimState.Running)));
        Assert.Null(inbox.Snapshot.Gate);

        inbox.Add(Golden.Value[0]);
        Assert.Equal((2, 0, 0), (inbox.Snapshot.Run, inbox.Snapshot.Open.Count, inbox.Snapshot.Decided.Count));
    }

    // ---- Feed --------------------------------------------------------------------------------------

    [Fact]
    public void Simulator_status_is_control_and_only_waiting_survives_the_noise_filter()
    {
        var running = Feed.ToEntry(1, Status("s-1", 0, new SimStatus(SimState.Running)));
        var waiting = Feed.ToEntry(2, Status("s-2", 0, new SimStatus(SimState.Waiting, "x", "safety-officer", Recommendation)));

        Assert.Equal((FeedCategory.Control, true), (running.Category, running.IsSensorNoise));
        Assert.Equal((FeedCategory.Control, false, FeedTone.Notice), (waiting.Category, waiting.IsSensorNoise, waiting.Tone));
        Assert.Equal($"simulator WAITING for safety-officer: {Recommendation}", waiting.Text);
    }

    [Fact]
    public void Ask_shows_the_whole_evidence_chain_of_an_item()
    {
        var feed = new Feed();
        foreach (var evt in Golden.Value)
        {
            feed.Add(evt);
        }

        var chain = FeedFocus.ChainOf(feed.Snapshot.Entries, "safety-risk-0003");

        Assert.Equal(["sim-0001", "sim-0005", "sim-0006", "sim-0007"], chain.Order(StringComparer.Ordinal));
        Assert.Empty(FeedFocus.ChainOf(feed.Snapshot.Entries, "nope"));
    }

    // ---- Web publisher -------------------------------------------------------------------------------

    [Fact]
    public async Task Publisher_reports_a_failure_and_reconnects_on_the_next_decision()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var bus = new InMemoryEventBus();
        var attempts = 0;
        Task<IEventBus> Connect(CancellationToken _) =>
            ++attempts == 1 ? throw new InvalidOperationException("no bus") : Task.FromResult<IEventBus>(new SharedBus(bus));
        await using var publisher = new BusPublisher(Connect, NullLogger<BusPublisher>.Instance);
        var decision = BusEvent.Create($"inbox-{Recommendation}", Subjects.HumanDecision, 0, Inbox.Source, new HumanDecision(Recommendation, DecisionOutcome.Approved, Inbox.Role));

        await Assert.ThrowsAsync<InvalidOperationException>(() => publisher.PublishAsync(decision, ct));
        await publisher.PublishAsync(decision, ct);

        Assert.Equal([decision.Id], bus.Log.Select(e => e.Id));
        Assert.Equal(2, attempts);
    }

    // ---- Helpers -------------------------------------------------------------------------------------

    /// <summary>Feeds every bus event to the handover, as the simulator's Program does.</summary>
    private static (Task Listening, Func<Task> Stop) Listen(InMemoryEventBus bus, ScenarioHandover handover, CancellationToken ct)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var listening = Task.Run(async () =>
        {
            try
            {
                await foreach (var evt in bus.SubscribeAsync(Subjects.All, cts.Token))
                {
                    handover.Observe(evt);
                }
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
            }
        }, ct);
        while (bus.SubscriberCount == 0)
        {
            Thread.Sleep(5);
        }

        return (listening, async () =>
        {
            await cts.CancelAsync();
            cts.Dispose();
        });
    }

    private static async Task<BusEvent> WaitForAsync(InMemoryEventBus bus, Func<BusEvent, bool> match, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (true)
        {
            if (bus.Log.FirstOrDefault(match) is { } found)
            {
                return found;
            }

            await Task.Delay(10, timeout.Token);
        }
    }

    /// <summary>Hands the publisher a shared in-memory bus without letting it dispose it.</summary>
    private sealed class SharedBus(IEventBus inner) : IEventBus
    {
        public Task PublishAsync(BusEvent evt, CancellationToken cancellationToken = default) => inner.PublishAsync(evt, cancellationToken);

        public IAsyncEnumerable<BusEvent> SubscribeAsync(string subjectPattern, CancellationToken cancellationToken = default) =>
            inner.SubscribeAsync(subjectPattern, cancellationToken);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
