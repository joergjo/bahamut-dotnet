using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Demo.Kernel;
using Bahamut.Presentation;
using Bahamut.Scenario;

namespace Bahamut.Tests;

/// <summary>
/// Increment 30a: the incident report on a person's action, read from the run's record. Back to the evidence, score and
/// recommendation it rests on (with rationale, model and prompt version), forward to what it caused, and a worker's hours only
/// for the safety officer.
/// </summary>
public class IncidentReportTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 4, 8, 0, 0, TimeSpan.Zero);

    private static readonly Lazy<IReadOnlyList<BusEvent>> MainShow = new(() =>
        new DemoKernel(DemoComponents.Create()).RunAsync(ScenarioCompiler.Schedule(BuiltInScenarios.SeismicAfterBlast()), CancellationToken.None).GetAwaiter().GetResult());

    private static RunRecord Record(IEnumerable<BusEvent> events) => new([.. events], Start);

    private static StaffMember Controller => Staff.ForRole(Staff.Controller)!;

    private static StaffMember SafetyOfficer => Staff.ForRole(Staff.SafetyOfficer)!;

    private static IEnumerable<string> Texts(IncidentReport report) =>
        new[] { report.Action }.Concat(report.Chain).Concat(report.Effects)
            .SelectMany(s => new[] { s.Plain, s.Detail, s.Comment, s.Rationale })
            .OfType<string>();

    [Fact]
    public void The_approved_withdrawal_rests_on_the_evidence_and_the_recommendation_and_caused_the_crew_move()
    {
        var report = IncidentReport.Build(Record(MainShow.Value), "sim-0008", SafetyOfficer)!;

        Assert.Equal(("Thandi Mokoena", "safety officer", IncidentStage.Person), (report.Person, report.Role, report.Action.Stage));
        Assert.Equal("Withdraw crew-a as recommended", report.Action.Comment);
        Assert.StartsWith("Approved. If a person approves, every crew in the zone walks to its muster zone", report.Meaning, StringComparison.Ordinal);

        // Back: the world's evidence (crew, blast, fan, seismic event) and Safety Risk's recommendation, oldest first.
        var recommendation = Assert.Single(report.Chain, s => s.Id == "safety-risk-0003");
        Assert.Equal((IncidentStage.Recommendation, "Safety Risk"), (recommendation.Stage, recommendation.By));
        Assert.NotNull(recommendation.Rationale);
        Assert.Equal(("template", "safety-risk/v2"), (recommendation.Model, recommendation.PromptVersion?[..14]));
        Assert.StartsWith("sha256:", recommendation.InputHash, StringComparison.Ordinal);
        Assert.NotNull(recommendation.AgentVersion);
        Assert.Contains("score 0.90", recommendation.Rationale, StringComparison.Ordinal); // the recommendation carries its own level
        Assert.All(report.Chain.Where(s => s.Stage == IncidentStage.Evidence), s => Assert.Equal("world", s.By));
        Assert.Equal(["sim-0001", "sim-0005", "sim-0006", "sim-0007"], report.Chain.Where(s => s.Stage == IncidentStage.Evidence).Select(s => s.Id));
        Assert.Equal(report.Chain.OrderBy(s => s.SimTimeMs).Select(s => s.Id), report.Chain.Select(s => s.Id));
        Assert.Empty(report.NotInRecord);

        // Forward: what the record says it caused.
        Assert.Equal(["crew-sim-0001", "maintenance-0002", "shift-planning-0001"], report.Effects.Select(s => s.Id));
        Assert.Equal(AuditStreams.WorkerDataName, report.Effects[0].Stream);
        Assert.Equal(AuditStreams.OperationsName, report.Action.Stream);
    }

    [Fact]
    public void A_rejection_that_changed_nothing_has_no_effects()
    {
        var report = IncidentReport.Build(Record(MainShow.Value), "sim-0009", SafetyOfficer)!;
        Assert.StartsWith("Rejected.", report.Meaning, StringComparison.Ordinal);
        Assert.Empty(report.Effects);
        Assert.Contains(report.Chain, s => s.Id == "maintenance-0002");
    }

    [Fact]
    public void Only_the_safety_officer_reads_a_workers_hours_in_the_report()
    {
        var forOfficer = IncidentReport.Build(Record(MainShow.Value), "sim-0008", SafetyOfficer)!;
        var forController = IncidentReport.Build(Record(MainShow.Value), "sim-0008", Controller)!;
        var forNobody = IncidentReport.Build(Record(MainShow.Value), "sim-0008", null)!;

        Assert.True(forOfficer.HoursShown);
        Assert.Contains(Texts(forOfficer), t => t.Contains("10 h 35 min", StringComparison.Ordinal));
        foreach (var report in new[] { forController, forNobody })
        {
            Assert.False(report.HoursShown);
            Assert.DoesNotContain(Texts(report), t => t.Contains("10 h 35 min", StringComparison.Ordinal));
            Assert.Contains(Texts(report), t => t.Contains("more than 10 h per shift", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Evidence_the_record_no_longer_holds_is_named_and_aged_out_worker_data_is_said()
    {
        // The worker-data stream has dropped the run's crew positions (sim-0001 and sim-0002 are crews at the start).
        var record = Record(MainShow.Value.Where(e => AuditStreams.For(e.Subject) != AuditStreams.WorkerData || e.SimTimeMs > 0));
        var report = IncidentReport.Build(record, "sim-0008", Controller, workerDataAgedOut: true)!;
        Assert.True(report.WorkerDataAgedOut);
        Assert.NotEmpty(report.NotInRecord);
        Assert.All(report.NotInRecord, id => Assert.DoesNotContain(report.Chain, s => s.Id == id));
        Assert.All(report.NotInRecord, id => Assert.Equal(AuditStreams.WorkerData, AuditStreams.For(MainShow.Value.Single(e => e.Id == id).Subject)));
    }

    [Fact]
    public void Only_a_persons_action_has_a_report_and_the_index_lists_them_all()
    {
        var record = Record(MainShow.Value);
        Assert.Null(IncidentReport.Build(record, "safety-risk-0003", SafetyOfficer)); // an agent's recommendation
        Assert.Null(IncidentReport.Build(record, "nothing-0001", SafetyOfficer));

        var actions = IncidentReport.Actions(record, SafetyOfficer);
        Assert.Equal(["sim-0008", "sim-0009"], actions.Select(a => a.Id));
        Assert.All(actions, a => Assert.Equal("Thandi Mokoena", a.Person));
    }

    [Fact]
    public async Task A_stop_work_and_a_dispatch_by_hand_report_what_the_safety_layer_did()
    {
        var stop = BusEvent.Create("inbox-0001", Subjects.HumanCommand, SimClock.Parse("T+16:00"), Inbox.Source,
            new HumanCommand(HumanCommand.StopWork, Staff.SafetyOfficer, "section-3", Person: "Thandi Mokoena"));
        var dispatch = BusEvent.Create("inbox-dispatch-0001", Subjects.FleetCommandProposed, SimClock.Parse("T+21:00"), Inbox.Source,
            new FleetCommand("controller-cmd-0001", "truck-c", [MineLayout.Crusher, MineLayout.Decline, "section-1"], FleetCommand.Controller, "dispatched by hand from the inbox by Pieter Botha"));
        var items = TestScenarios.MainScheduleWithoutAct6();
        foreach (var evt in new[] { stop, dispatch })
        {
            var at = items.FindIndex(i => i.SimTimeMs > evt.SimTimeMs);
            items.Insert(at, new ScheduledItem(evt.SimTimeMs, evt, null));
        }

        var record = Record(await new DemoKernel(DemoComponents.Create()).RunAsync(items, TestContext.Current.CancellationToken));

        var stopWork = IncidentReport.Build(record, stop.Id, SafetyOfficer)!;
        Assert.Empty(stopWork.Chain); // a person's own call: it names no evidence
        Assert.Equal([IncidentStage.SafetyLayer, IncidentStage.SafetyLayer], stopWork.Effects.Select(s => s.Stage));
        Assert.Equal(["X7", "X7"], stopWork.Effects.Select(s => s.Rule));

        var byHand = IncidentReport.Build(record, dispatch.Id, Controller)!;
        Assert.Equal(("Pieter Botha", "controller"), (byHand.Person, byHand.Role));
        Assert.Contains("E7", Assert.Single(byHand.Effects).Detail, StringComparison.Ordinal);
    }

    // ---- The record --------------------------------------------------------------------------------

    private static RecordedEvent At(BusEvent evt, int seconds) => new(evt, Start.AddSeconds(seconds));

    private static BusEvent Event(string id, string subject, string source = ScenarioRun.Source) => BusEvent.Create(id, subject, 0, source, new SimTick());

    [Fact]
    public void The_record_reads_only_the_latest_run_from_both_streams()
    {
        IReadOnlyList<RecordedEvent> operations =
        [
            At(Event("sim-0001", Subjects.BlastFired), 0), At(Event("sim-0002", Subjects.HumanDecision), 1),
            At(Event("sim-0001", Subjects.BlastFired), 100), At(Event("sim-0002", Subjects.SensorSeismic), 102),
        ];
        IReadOnlyList<RecordedEvent> workerData =
        [
            At(Event("crew-sim-0001", Subjects.CrewPosition, "crew-sim"), 2), At(Event("crew-sim-0001", Subjects.CrewPosition, "crew-sim"), 101),
        ];

        var run = RunRecord.Latest(operations, workerData);
        Assert.Equal(["sim-0001", "crew-sim-0001", "sim-0002"], run.Events.Select(e => e.Id));
        Assert.Equal(Subjects.SensorSeismic, run.Events[2].Subject);
        Assert.Equal(Start.AddSeconds(100), run.StartedAt);

        Assert.False(run.WorkerDataAgedOut(Start.AddDays(30)));
        Assert.True(run.WorkerDataAgedOut(Start.AddDays(31)));
        Assert.Equal(RunRecord.Empty, RunRecord.Latest([At(Event("sim-0002", Subjects.SensorSeismic), 0)], []));
    }

    [Fact]
    public void A_run_may_start_with_worker_data()
    {
        // The main scenario's first event is a crew's position, kept in the worker-data stream; the run before it started in
        // the audit trail. Found in a live check: reading the start from the audit trail alone took the earlier run.
        IReadOnlyList<RecordedEvent> operations =
        [
            At(Event("sim-0001", Subjects.BlastFired), 0), At(Event("sim-0002", Subjects.HumanDecision), 1),
            At(Event("sim-0002", Subjects.SensorSeismic), 101),
        ];
        IReadOnlyList<RecordedEvent> workerData = [At(Event("sim-0001", Subjects.CrewPosition), 100)];

        var run = RunRecord.Latest(operations, workerData);
        Assert.Equal([Subjects.CrewPosition, Subjects.SensorSeismic], run.Events.Select(e => e.Subject));
        Assert.Equal(Start.AddSeconds(100), run.StartedAt);

        // Stored at the same instant as the first event: part of the run, whichever stream sorts first.
        var same = RunRecord.Latest([.. operations, At(Event("sim-0003", Subjects.FleetState), 100)], workerData);
        Assert.Contains(same.Events, e => e.Id == "sim-0003");
    }

    [Fact]
    public async Task The_main_show_read_back_from_its_record_reports_the_withdrawal()
    {
        // The whole main show through the in-memory bus's record, after a methane run: the latest run, both streams.
        var ct = TestContext.Current.CancellationToken;
        var clock = new SteppingTime(Start);
        var bus = new InMemoryEventBus(clock);
        foreach (var evt in await new DemoKernel(DemoComponents.Create()).RunAsync(ScenarioCompiler.Schedule(BuiltInScenarios.MethaneSection2()), ct))
        {
            await bus.PublishAsync(evt, ct);
        }

        foreach (var evt in MainShow.Value)
        {
            await bus.PublishAsync(evt, ct);
        }

        var run = await RunRecord.ReadLatestAsync(bus, ct);
        Assert.Equal(MainShow.Value.Select(e => e.Id), run.Events.Select(e => e.Id));
        Assert.Equal(["sim-0008", "sim-0009"], IncidentReport.Actions(run, SafetyOfficer).Select(a => a.Id));
        Assert.Equal(3, IncidentReport.Build(run, "sim-0008", SafetyOfficer)!.Effects.Count);
    }

    private sealed class SteppingTime(DateTimeOffset start) : TimeProvider
    {
        private long ticks;

        public override DateTimeOffset GetUtcNow() => start.AddMilliseconds(++ticks);
    }

    [Fact]
    public async Task The_in_memory_bus_keeps_its_record_by_stream()
    {
        var ct = TestContext.Current.CancellationToken;
        var bus = new InMemoryEventBus(new FixedTime(Start));
        await bus.PublishAsync(Event("sim-0001", Subjects.BlastFired), ct);
        await bus.PublishAsync(Event("crew-sim-0001", Subjects.CrewPosition, "crew-sim"), ct);

        Assert.Equal(["sim-0001"], (await bus.ReadAsync(AuditStreams.Operations, ct)).Select(e => e.Event.Id));
        Assert.Equal([("crew-sim-0001", Start)], (await bus.ReadAsync(AuditStreams.WorkerData, ct)).Select(e => (e.Event.Id, e.StoredAt)));
        Assert.Equal(2, (await RunRecord.ReadLatestAsync(bus, ct)).Events.Count);
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
