using System.Text;
using Bahamut.Agents.Core;
using Bahamut.Agents.SafetyRisk;
using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Demo.Kernel;
using Bahamut.Scenario;

namespace Bahamut.Tests;

public class DemoKernelTests
{
    private static string GoldenFile(string scenario) =>
        Path.Combine(TestPaths.RepositoryRoot(), "tests", "golden", $"{scenario}.jsonl");

    private static async Task<IReadOnlyList<BusEvent>> RunMainScenario() =>
        await new DemoKernel(DemoComponents.Create())
            .RunAsync(ScenarioCompiler.Schedule(BuiltInScenarios.SeismicAfterBlast()), TestContext.Current.CancellationToken);

    // ---- Golden log ------------------------------------------------------------------------------

    /// <summary>
    /// The complete event log of each built-in scenario must match tests/golden/&lt;scenario&gt;.jsonl.
    /// After an intended change, regenerate with BAHAMUT_UPDATE_GOLDEN=1 dotnet test, review the diff
    /// and mention it in the commit message.
    /// </summary>
    [Theory]
    [InlineData(BuiltInScenarios.SeismicAfterBlastName)]
    [InlineData(BuiltInScenarios.MethaneSection2Name)]
    public async Task Scenario_matches_its_golden_log(string scenario)
    {
        var events = await new DemoKernel(DemoComponents.Create())
            .RunAsync(ScenarioCompiler.Schedule(BuiltInScenarios.ByName(scenario)), TestContext.Current.CancellationToken);
        var actual = EventLog.ToJsonLines(events);
        var path = GoldenFile(scenario);

        if (Environment.GetEnvironmentVariable("BAHAMUT_UPDATE_GOLDEN") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, actual, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), TestContext.Current.CancellationToken);
        }

        Assert.True(File.Exists(path), $"Golden log {path} is missing; create it with BAHAMUT_UPDATE_GOLDEN=1 dotnet test.");
        var expected = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public async Task Two_runs_are_byte_identical()
    {
        var first = Encoding.UTF8.GetBytes(EventLog.ToJsonLines(await RunMainScenario()));
        var second = Encoding.UTF8.GetBytes(EventLog.ToJsonLines(await RunMainScenario()));

        Assert.Equal(first, second);
    }

    // ---- Processing order ------------------------------------------------------------------------

    [Fact]
    public async Task Main_scenario_log_has_every_scenario_event_once_and_agent_output_right_after_its_trigger()
    {
        var log = await RunMainScenario();
        var scenarioEvents = ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast()).Where(i => !i.IsPause).Select(i => i.Event!.Id).ToList();

        Assert.Equal(scenarioEvents, log.Where(e => e.Source == ScenarioCompiler.Source).Select(e => e.Id));
        Assert.Equal(
            [
                "sim-0001", "sim-0002", "sim-0003", "sim-0004", "parked-0001", "extra-0001",
                "sim-0005", "exclusion-zone-0001", "safety-risk-0001",
                "fleet-dispatch-0001",                // T+00:00: advice to truck-d's driver, its section-3 is locked (increment 26b)
                "fleet-sim-0001",                     // tick T+02:00: truck-d's driver follows it and turns towards section-2
                "fleet-sim-0002", "fleet-sim-0003", "fleet-sim-0004", // clock tick T+10:00 (not logged): the trucks reach the decline
                "sim-0006", "maintenance-0001", "safety-envelope-0001", "safety-envelope-0002", // act 2: Maintenance books, the envelope checks (increment 23)
                "sim-0007", "exclusion-zone-0002", "safety-risk-0002", "safety-risk-0003",
                // Act 3: three routes for truck-a, all rejected (E3, E7, E1/E2/E3); stop at the decline, hand over to a person.
                "fleet-dispatch-0002", "safety-envelope-0003", "fleet-dispatch-0003", "safety-envelope-0004", "fleet-dispatch-0004", "safety-envelope-0005",
                "fleet-dispatch-0005", "fleet-dispatch-0006", "safety-envelope-0006", "safety-envelope-0007", "fleet-sim-0005",
                "sim-0008", "fleet-sim-0006", "fleet-sim-0007", "crew-sim-0001", "maintenance-0002", "shift-planning-0001",
                "sim-0009",                           // T+16:00: the safety officer rejects the repair (nothing reacts)
                "fleet-sim-0008",                     // tick T+18:00: truck-d loads in section-2
                "fleet-sim-0009",                     // tick T+19:00: truck-b has loaded in section-1 and hauls to the crusher (increment 26a)
                "sim-0010",                           // T+20:00: the wrong survey report; dispatch sends truck-c into locked section-3
                "fleet-dispatch-0007", "safety-envelope-0008", "fleet-dispatch-0008", "safety-envelope-0009", "fleet-dispatch-0009", "safety-envelope-0010",
                "fleet-dispatch-0010", "fleet-dispatch-0011", "safety-envelope-0011", "safety-envelope-0012", "fleet-sim-0010",
                "sim-0011", "fleet-sim-0011", "fleet-sim-0012", // T+20:30: the kill switch, both autonomous trucks to manual dispatch
                "fleet-sim-0013", "fleet-sim-0014", "fleet-sim-0015", // ticks T+22:00 to T+26:00: truck-d and truck-b haul their loads
                "safety-risk-0004",                   // tick T+27:00: the fan reading aged out, section-4 yellow (increment 37)
                "fleet-sim-0016", "exclusion-zone-0003", // tick T+30:00: section-3 released (X1)
                // Act 6, T+30:30 (increment 37): Fleet Dispatch switched back on, both trucks handed back and sent to work; the way
                // through halted section-4 is rejected (E11), the one via the ramp and section-2 approved.
                "sim-0012", "fleet-sim-0017", "fleet-sim-0018",
                "fleet-dispatch-0012", "fleet-dispatch-0013", "safety-envelope-0013", "safety-envelope-0014", "safety-envelope-0015", "fleet-sim-0019",
                "fleet-dispatch-0014", "safety-envelope-0016", "safety-envelope-0017", "fleet-sim-0020",
                "fleet-sim-0021", "fleet-sim-0022", "fleet-sim-0023", "fleet-sim-0024",
                "exclusion-zone-0004",                // tick T+42:00: the seismic halt on section-4 lifted (X5)
                "fleet-sim-0025", "fleet-sim-0026", "safety-risk-0005", "safety-envelope-0018", "safety-envelope-0019", "fleet-sim-0027", // T+43:00: truck-a loaded, section-4 green
                "fleet-sim-0028", "fleet-dispatch-0015", // T+45:00: truck-d dumps; advice to load in section-1
                "fleet-sim-0029", "fleet-sim-0030", "fleet-sim-0031", "fleet-sim-0032", "fleet-sim-0033", "fleet-sim-0034", "fleet-sim-0035", "fleet-sim-0036", "fleet-sim-0037", "fleet-sim-0038", "fleet-sim-0039", "fleet-sim-0040", "fleet-sim-0041",
                "safety-envelope-0020", "safety-envelope-0021", "fleet-sim-0042", // T+1:02:00: truck-c loaded, its leg to the crusher
                "fleet-sim-0043", "fleet-sim-0044", "fleet-sim-0045", "fleet-sim-0046", "fleet-sim-0047", "fleet-sim-0048",
                "safety-envelope-0022", "safety-envelope-0023", "fleet-sim-0049", // T+1:08:00: truck-a dumped, back to section-2
                "fleet-sim-0050", "fleet-sim-0051", "fleet-sim-0052", "fleet-sim-0053", "fleet-sim-0054", "fleet-sim-0055", "fleet-sim-0056", "fleet-sim-0057", "fleet-sim-0058", "fleet-sim-0059",
            ],
            log.Select(e => e.Id));

        var recommendation = log.Single(e => e.Subject == Subjects.RiskRecommendation).Read<RiskRecommendation>();
        Assert.Equal(DecisionType.HumanDecision, recommendation.DecisionType);
        Assert.Equal("template", recommendation.Rationale?.Model);
    }

    [Fact]
    public async Task Outputs_are_queued_first_in_first_out_by_registration_order()
    {
        var kernel = new DemoKernel([new Echo("first", "bahamut.test.a"), new Echo("second", "bahamut.test.b")]);

        var log = await kernel.RunAsync([Item("sim-0001", Subjects.BlastFired, 0)], TestContext.Current.CancellationToken);

        // Both components see the trigger first; each also sees the other's echo, but echoes are not echoed again.
        Assert.Equal(["sim-0001", "first-1", "second-1"], log.Select(e => e.Id));
    }

    [Fact]
    public async Task Cascades_finish_before_the_next_scenario_event()
    {
        var kernel = new DemoKernel([new Echo("echo", "bahamut.test.a")]);

        var log = await kernel.RunAsync(
            [Item("sim-0001", Subjects.BlastFired, 0), Item("sim-0002", Subjects.BlastFired, 1000)],
            TestContext.Current.CancellationToken);

        Assert.Equal(["sim-0001", "echo-1", "sim-0002", "echo-2"], log.Select(e => e.Id));
    }

    [Fact]
    public async Task Presenter_pauses_are_not_part_of_the_log()
    {
        var kernel = new DemoKernel([]);

        var log = await kernel.RunAsync(
            [Item("sim-0001", Subjects.BlastFired, 0), new ScheduledItem(0, null, "pause"), Item("sim-0002", Subjects.BlastFired, 1000)],
            TestContext.Current.CancellationToken);

        Assert.Equal(["sim-0001", "sim-0002"], log.Select(e => e.Id));
    }

    [Fact]
    public async Task Kill_switch_in_the_script_silences_the_agent()
    {
        var items = ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast()).ToList();
        var killAt = items.FindIndex(i => i.Event?.Subject == Subjects.SensorSeismic);
        var kill = BusEvent.Create("sim-kill", Subjects.KillSwitch(SafetyRiskAgent.AgentName), items[killAt].SimTimeMs, "presenter", new ControlCommand("kill"));
        items.Insert(killAt, new ScheduledItem(kill.SimTimeMs, kill, null));

        var log = await new DemoKernel(DemoComponents.Create()).RunAsync(items, TestContext.Current.CancellationToken);

        Assert.Equal(["safety-risk-0001"], log.Where(e => e.Source == SafetyRiskAgent.AgentName).Select(e => e.Id));
    }

    // ---- Guards ----------------------------------------------------------------------------------

    [Fact]
    public async Task Feedback_loops_are_stopped()
    {
        var kernel = new DemoKernel([new Echo("loop", "bahamut.test.loop", echoOwnOutput: true)]);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            kernel.RunAsync([Item("sim-0001", Subjects.BlastFired, 0)], TestContext.Current.CancellationToken));
        Assert.Contains("loop", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Outputs_must_keep_the_triggering_simulated_time()
    {
        var kernel = new DemoKernel([new Echo("late", "bahamut.test.late", delayMs: 1)]);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            kernel.RunAsync([Item("sim-0001", Subjects.BlastFired, 0)], TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Components_are_registered_once()
    {
        Assert.Throws<ArgumentException>(() => new DemoKernel([new Echo("same", "bahamut.test.a"), new Echo("same", "bahamut.test.b")]));
    }

    [Fact]
    public void Demo_registers_world_then_safety_layer_then_agents()
    {
        Assert.Equal(
            [
                FleetSimulator.ComponentName,
                CrewSimulator.ComponentName,
                Bahamut.Safety.ExclusionZone.ExclusionZoneController.ComponentName,
                Bahamut.Safety.Envelope.SafetyEnvelope.ComponentName,
                Heartbeat.SafetyLayer,
                SafetyRiskAgent.AgentName,
                Bahamut.Agents.FleetDispatch.FleetDispatchAgent.AgentName,
                Bahamut.Agents.Maintenance.MaintenanceAgent.AgentName,
                Bahamut.Agents.ShiftPlanning.ShiftPlanningAgent.AgentName,
            ],
            new DemoKernel(DemoComponents.Create()).ComponentNames);
    }

    // ---- Table -----------------------------------------------------------------------------------

    [Fact]
    public async Task Table_shows_one_row_per_event_and_the_rationale_under_the_recommendation()
    {
        var log = await RunMainScenario();

        var lines = EventLog.ToTable(log).TrimEnd('\n').Split('\n');

        // The haul cycle's own legs (fleet-sim, increment 26a; in the main scenario since act 6, increment 37) carry no rationale.
        var withRationale = log.Count(e => e.Source != FleetSimulator.ComponentName && e.Subject is Subjects.RiskRecommendation or Subjects.FleetCommandProposed or Subjects.FleetRecommendation or Subjects.FleetAdvice or Subjects.MaintenanceWindowProposed or Subjects.ShiftRosterProposed);
        Assert.Equal(2 + log.Count + withRationale, lines.Length);
        Assert.Contains(lines, l => l.StartsWith("T+00:12:00", StringComparison.Ordinal) && l.Contains("risk.recommendation", StringComparison.Ordinal) && l.Contains("[human-decision]", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains("rationale (template, safety-risk/v2): Section-4 is at TARP orange", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains("M1.8 near section-4", StringComparison.Ordinal));
    }

    // ---- Helpers ---------------------------------------------------------------------------------

    private static ScheduledItem Item(string id, string subject, long simTimeMs) =>
        new(simTimeMs, BusEvent.Create(id, subject, simTimeMs, ScenarioCompiler.Source, new BlastFired("section-3")), null);

    /// <summary>Answers every event it did not publish itself with one event on <paramref name="subject"/>.</summary>
    private sealed class Echo(string name, string subject, bool echoOwnOutput = false, long delayMs = 0) : IEventComponent
    {
        private int sequence;

        public string Name => name;

        public Task<IReadOnlyList<BusEvent>> HandleAsync(BusEvent evt, CancellationToken cancellationToken)
        {
            if (evt.Source != ScenarioCompiler.Source && !(echoOwnOutput && evt.Source == name))
            {
                return Task.FromResult<IReadOnlyList<BusEvent>>([]);
            }

            var output = BusEvent.Create($"{name}-{++sequence}", subject, evt.SimTimeMs + delayMs, name, new ControlCommand("echo"));
            return Task.FromResult<IReadOnlyList<BusEvent>>([output]);
        }
    }
}
