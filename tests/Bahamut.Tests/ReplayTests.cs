using System.Text.Json;
using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Demo.Kernel;
using Bahamut.Presentation;
using Bahamut.Scenario;

namespace Bahamut.Tests;

/// <summary>
/// Increment 30b: the kernel replays a recorded run and compares it. The recorded runs here are made by the kernel itself, with a
/// recorder that sees every event as the components do (ticks and heartbeats included), plus what only the live simulator
/// publishes; <c>PanelTests</c> replays a live run with hosts on the in-memory bus.
/// </summary>
public class ReplayTests
{
    private const string Recommendation = "rec-section-4-orange-sim-0007";
    private const string ScriptedDecision = "sim-0008";

    // ---- The recorded run reproduces --------------------------------------------------------------------

    [Theory]
    [InlineData(BuiltInScenarios.SeismicAfterBlastName)]
    [InlineData(BuiltInScenarios.MethaneSection2Name)]
    public async Task A_recorded_run_replays_without_a_difference(string scenario)
    {
        var ct = TestContext.Current.CancellationToken;
        var schedule = ScenarioCompiler.Schedule(BuiltInScenarios.ByName(scenario));
        var run = await Record(schedule, ct);

        var report = await RunReplay.RunAsync(run, ct);

        Assert.Empty(report.Differences);
        Assert.True(report.Same);
        Assert.True(report.Finished);
        Assert.Equal(schedule.Where(i => !i.IsPause && !i.IsCaption).Select(i => i.Event!.Id), report.Inputs.Select(e => e.Id));
        var golden = await new DemoKernel(DemoComponents.Create()).RunAsync(schedule, ct);
        Assert.Equal(golden.Count(e => e.Source != ScenarioRun.Source), report.Compared);
    }

    [Fact]
    public void The_kernel_is_fed_the_simulators_events_and_peoples_steps_but_nothing_a_component_or_the_control_room_publishes()
    {
        BusEvent[] run =
        [
            Event("sim-0001", Subjects.BlastFired, ScenarioRun.Source, new BlastFired("section-3")),
            Event("sim-status-0001", Subjects.SimStatus, ScenarioRun.Source, new SimStatus(SimState.Running)),
            Event("caption-0001", Subjects.SimCaption, ScenarioRun.Source, new SimCaption("Act 2")),
            Event("sim-0002", Subjects.SimTick, ScenarioRun.Source, new SimTick()),
            Event("presenter-panel-0001", Subjects.SimControl, LiveControl.Source, new SimControl(SimControl.Start)),
            Event("safety-risk-0001", Subjects.Heartbeat("safety-risk"), "safety-risk", new Heartbeat("safety-risk")),
            Event("safety-risk-0002", Subjects.RiskZone, "safety-risk", new RiskZone("section-3", 0.5, TarpLevel.Yellow, [])),
            Event("fleet-sim-0001", Subjects.FleetState, "fleet-sim", new SimTick()),
            Event($"inbox-{Recommendation}", Subjects.HumanDecision, Inbox.Source, new HumanDecision(Recommendation, DecisionOutcome.Rejected, Inbox.Role)),
            Event("presenter-panel-0002", Subjects.KillSwitch("fleet-dispatch"), LiveControl.Source, new ControlCommand("kill", "fleet-dispatch")),
        ];

        Assert.Equal(["sim-0001", "sim-0002", $"inbox-{Recommendation}", "presenter-panel-0002"], RunReplay.InputsOf(run).Select(e => e.Id));
    }

    // ---- People's steps are replayed as recorded ---------------------------------------------------------

    [Fact]
    public async Task A_person_who_goes_against_the_script_is_replayed_as_recorded_and_a_changed_step_is_found()
    {
        // Live, the safety officer rejects the withdrawal the script approves: no crew move, no repair, a different run.
        var ct = TestContext.Current.CancellationToken;
        var schedule = ScenarioCompiler.Schedule(BuiltInScenarios.SeismicAfterBlast()).ToList();
        var index = schedule.FindIndex(i => i.Event?.Id == ScriptedDecision);
        var rejection = Event($"inbox-{Recommendation}", Subjects.HumanDecision, Inbox.Source,
            new HumanDecision(Recommendation, DecisionOutcome.Rejected, Inbox.Role, "Not yet")) with { SimTimeMs = schedule[index].SimTimeMs };
        schedule[index] = new ScheduledItem(rejection.SimTimeMs, rejection, null, StepActor.SafetyOfficer);
        var run = await Record(schedule, ct);
        Assert.DoesNotContain(run, e => e.Id == "crew-sim-0001" && e.Cause is not null);

        var report = await RunReplay.RunAsync(run, ct);
        Assert.Empty(report.Differences);
        Assert.Contains(report.PeoplesSteps, e => e.Id == rejection.Id);

        // Had the record said "approved", the kernel would have withdrawn the crew: the replay reports what the run lacks.
        var approval = rejection with { Payload = JsonSerializer.SerializeToElement(new HumanDecision(Recommendation, DecisionOutcome.Approved, Inbox.Role), BahamutJson.Options) };
        var changed = await RunReplay.RunAsync([.. run.Select(e => e.Id == rejection.Id ? approval : e)], ct);
        Assert.False(changed.Same);
        Assert.Contains(changed.Differences, d => d is { Kind: ReplayDifferenceKind.Missing, Kernel.Cause: var cause } && cause == rejection.Id);
    }

    // ---- What the replay finds ----------------------------------------------------------------------------

    [Fact]
    public async Task A_lost_doubled_changed_or_foreign_output_is_a_difference_and_the_models_text_is_not()
    {
        var ct = TestContext.Current.CancellationToken;
        var run = await Record(ScenarioCompiler.Schedule(BuiltInScenarios.SeismicAfterBlast()), ct);
        var verdict = run.First(e => e.Subject == Subjects.EnvelopeVerdict);
        var effect = run.First(e => e.Cause is not null);
        var withRationale = run.First(e => HasRationale(e));

        // Lost.
        var lost = await RunReplay.RunAsync([.. run.Where(e => e != verdict)], ct);
        Assert.Equal((ReplayDifferenceKind.Missing, verdict.Id), Assert.Single(lost.Differences) is var d1 ? (d1.Kind, d1.Id) : default);

        // Doubled, as with two stacks on one bus.
        var doubled = await RunReplay.RunAsync([.. run.SelectMany(e => e == verdict ? new[] { e, e } : [e])], ct);
        Assert.Equal((ReplayDifferenceKind.Doubled, verdict.Id), Assert.Single(doubled.Differences) is var d2 ? (d2.Kind, d2.Id) : default);

        // A doubled input is fed once and reported once.
        var tick = run.First(e => e.Subject == Subjects.SimTick);
        var doubledInput = await RunReplay.RunAsync([.. run.SelectMany(e => e == tick ? new[] { e, e } : [e])], ct);
        Assert.Equal((ReplayDifferenceKind.Doubled, tick.Id), Assert.Single(doubledInput.Differences) is var d3 ? (d3.Kind, d3.Id) : default);

        // Changed: another cause, another prompt.
        var otherCause = await RunReplay.RunAsync([.. run.Select(e => e == effect ? e with { Cause = "inbox-somebody-else" } : e)], ct);
        Assert.Equal((ReplayDifferenceKind.Different, effect.Id), Assert.Single(otherCause.Differences) is var d4 ? (d4.Kind, d4.Id) : default);
        var otherPrompt = await RunReplay.RunAsync([.. run.Select(e => e == withRationale ? WithRationale(e, "promptHash", "another") : e)], ct);
        Assert.Equal((ReplayDifferenceKind.Different, withRationale.Id), Assert.Single(otherPrompt.Differences) is var d5 ? (d5.Kind, d5.Id) : default);

        // Foreign: an output the kernel never made.
        var foreign = Event("safety-risk-0999", Subjects.RiskZone, "safety-risk", new RiskZone("section-1", 0.1, TarpLevel.Green, [])) with { SimTimeMs = verdict.SimTimeMs };
        var extra = await RunReplay.RunAsync([.. run, foreign], ct);
        Assert.Equal((ReplayDifferenceKind.Extra, foreign.Id), Assert.Single(extra.Differences) is var d6 ? (d6.Kind, d6.Id) : default);

        // The model's text, and which model wrote it, are not a difference: the model only writes text (decision 0001).
        var modelText = run.Select(e => HasRationale(e)
            ? WithRationale(WithRationale(e, "text", "The model's own words."), "model", "gemma4:26b")
            : e).ToList();
        Assert.True(modelText.Count(e => Comparable(e).Contains("The model's own words.", StringComparison.Ordinal)) >= 6);
        Assert.Empty((await RunReplay.RunAsync(modelText, ct)).Differences);
    }

    [Fact]
    public async Task A_run_read_while_it_plays_says_so()
    {
        var ct = TestContext.Current.CancellationToken;
        var run = await Record(ScenarioCompiler.Schedule(BuiltInScenarios.SeismicAfterBlast()), ct);
        var report = await RunReplay.RunAsync([.. run.Where(e => e.Subject != Subjects.SimStatus || e.Read<SimStatus>().Note != SimStatus.ClockStopped)], ct);
        Assert.False(report.Finished);
        var text = new StringWriter();
        ReplayCommand.Write(report, run.Count, "a test", text);
        Assert.Contains("had not finished", text.ToString(), StringComparison.Ordinal);
    }

    // ---- The command line ---------------------------------------------------------------------------------

    [Fact]
    public async Task The_command_replays_the_latest_run_in_a_file_and_says_whether_the_kernel_reproduces_it()
    {
        var ct = TestContext.Current.CancellationToken;
        var schedule = ScenarioCompiler.Schedule(BuiltInScenarios.SeismicAfterBlast());
        var earlier = await Record(ScenarioCompiler.Schedule(BuiltInScenarios.MethaneSection2()), ct);
        var run = await Record(schedule, ct);
        // The latest run starts with its first scripted event; the presenter's Start before it belongs to no run.
        Assert.Equal(run.Skip(1).Select(Comparable), RunReplay.LatestRun(ReplayCommand.ReadLines(EventLog.ToJsonLines([.. earlier, .. run]).Split('\n'))).Select(Comparable));

        var dir = Directory.CreateTempSubdirectory("bahamut-replay-");
        try
        {
            var file = Path.Combine(dir.FullName, "run.jsonl");
            await File.WriteAllTextAsync(file, EventLog.ToJsonLines([.. earlier, .. run]), ct);
            var output = new StringWriter();
            Assert.Equal(0, await ReplayCommand.RunAsync(file, null, output, ct));
            Assert.Contains("The kernel reproduces the run", output.ToString(), StringComparison.Ordinal);
            Assert.Contains("(Thandi Mokoena) APPROVED", output.ToString(), StringComparison.Ordinal); // the scripted safety officer's decision

            var verdict = run.First(e => e.Subject == Subjects.EnvelopeVerdict);
            await File.WriteAllTextAsync(file, EventLog.ToJsonLines(run.Where(e => e != verdict)), ct);
            output = new StringWriter();
            Assert.Equal(ReplayCommand.Differs, await ReplayCommand.RunAsync(file, null, output, ct));
            Assert.Contains($"MISSING   {verdict.SimTime}", output.ToString(), StringComparison.Ordinal);

            await File.WriteAllTextAsync(file, "", ct);
            Assert.Equal(1, await ReplayCommand.RunAsync(file, null, new StringWriter(), ct));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    // ---- Helpers -----------------------------------------------------------------------------------------

    /// <summary>
    /// A run as the record keeps it, made by the kernel: every event the components see, in the order they see them (a recorder
    /// registered first), with the simulator's status and a caption as the live simulator adds them.
    /// </summary>
    private static async Task<IReadOnlyList<BusEvent>> Record(IEnumerable<ScheduledItem> schedule, CancellationToken ct)
    {
        var recorder = new Recorder();
        await new DemoKernel([recorder, .. DemoComponents.Create()]).RunAsync(schedule, ct);
        var start = recorder.Seen[0].SimTimeMs;
        var end = recorder.Seen[^1].SimTimeMs;
        return
        [
            Event("presenter-panel-0001", Subjects.SimControl, LiveControl.Source, new SimControl(SimControl.Start)) with { SimTimeMs = start },
            .. recorder.Seen.Take(1),
            Event("sim-status-0001", Subjects.SimStatus, ScenarioRun.Source, new SimStatus(SimState.Running)) with { SimTimeMs = start },
            Event("caption-0001", Subjects.SimCaption, ScenarioRun.Source, new SimCaption("Act 2")) with { SimTimeMs = start },
            .. recorder.Seen.Skip(1),
            Event("sim-status-0002", Subjects.SimStatus, ScenarioRun.Source, new SimStatus(SimState.Finished, SimStatus.ClockStopped)) with { SimTimeMs = end },
        ];
    }

    private sealed class Recorder : IEventComponent
    {
        public List<BusEvent> Seen { get; } = [];

        public string Name => "recorder";

        public Task<IReadOnlyList<BusEvent>> HandleAsync(BusEvent evt, CancellationToken cancellationToken)
        {
            Seen.Add(evt);
            return Task.FromResult<IReadOnlyList<BusEvent>>([]);
        }
    }

    private static bool HasRationale(BusEvent evt) =>
        evt.Payload.ValueKind == JsonValueKind.Object && evt.Payload.TryGetProperty("rationale", out var r) && r.ValueKind == JsonValueKind.Object;

    private static BusEvent Event(string id, string subject, string source, object payload) => BusEvent.Create(id, subject, 0, source, payload);

    private static string Comparable(BusEvent evt) => EventLog.ToJsonLines([evt]);

    /// <summary><paramref name="evt"/> with the field <paramref name="field"/> of its payload's rationale set to <paramref name="value"/>.</summary>
    private static BusEvent WithRationale(BusEvent evt, string field, string value)
    {
        var payload = System.Text.Json.Nodes.JsonNode.Parse(evt.Payload.GetRawText())!;
        payload["rationale"]![field] = value;
        return evt with { Payload = JsonSerializer.SerializeToElement(payload) };
    }
}
