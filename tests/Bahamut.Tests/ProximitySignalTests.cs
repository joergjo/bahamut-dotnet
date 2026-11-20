using Bahamut.Agents.FleetDispatch;
using Bahamut.Agents.SafetyRisk;
using Bahamut.Contracts;
using Bahamut.Demo.Kernel;
using Bahamut.Presentation;
using Bahamut.Safety.ExclusionZone;
using Bahamut.Scenario;

namespace Bahamut.Tests;

/// <summary>
/// Increment 25: the proximity signal (<c>sensor.proximity</c>), a person close to a truck as the collision avoidance system
/// sees it. X6 halts an autonomous truck at once, for a quiet window of 5 min after the latest alert; a manned truck is left
/// to its driver. Safety Risk scores a near miss (yellow on its own). Fleet Dispatch sends a truck on once its halt is lifted.
/// </summary>
public class ProximitySignalTests
{
    private static readonly string[] ToSection4 = ["crusher", "decline", "section-5-ramp", "section-4"];

    private static BusEvent Truck(string time, string node, TruckStatus status, IReadOnlyList<string> route, TruckType type = TruckType.Autonomous, string id = "truck-a") =>
        BusEvent.Create($"fleet-sim-{id}-{time}-{status}", Subjects.FleetState, SimClock.Parse(time), FleetSimulator.ComponentName, new FleetState(id, type, node, status, "section-4", route));

    private static BusEvent Alert(string time, string truck = "truck-a", string zone = "section-5-ramp", double metres = 6) =>
        BusEvent.Create($"sim-near-{time}-{truck}", Subjects.SensorProximity, SimClock.Parse(time), ScenarioRun.Source, new ProximityAlert(truck, zone, metres));

    private static BusEvent Crew(string time, string zone, int headcount = 6) =>
        BusEvent.Create($"sim-crew-{time}-{zone}", Subjects.CrewPosition, SimClock.Parse(time), ScenarioRun.Source, new CrewPosition("crew-a", zone, headcount));

    private static BusEvent Tick(string time) => ClockTicks.Tick(SimClock.Parse(time)).Event!;

    private static List<BusEvent> Play(params BusEvent[] events)
    {
        var state = ExclusionZoneState.Initial;
        var outputs = new List<BusEvent>();
        foreach (var evt in events)
        {
            (state, var published) = ExclusionZoneRules.Apply(state, evt);
            outputs.AddRange(published.Select((o, i) => BusEvent.Create($"exclusion-zone-{evt.Id}-{i}", o.Subject, evt.SimTimeMs, ExclusionZoneController.ComponentName, o.Payload)));
        }

        return outputs;
    }

    // ---- X6: the exclusion zone controller -------------------------------------------------------------

    [Fact]
    public void An_alert_on_an_autonomous_truck_halts_it_at_once_and_the_halt_is_lifted_after_five_quiet_minutes()
    {
        var outputs = Play(
            Truck("T+00:00", "section-5-ramp", TruckStatus.EnRoute, ToSection4),
            Alert("T+01:00"),
            Truck("T+01:00", "section-5-ramp", TruckStatus.Halted, []),
            Tick("T+05:00"),
            Tick("T+06:00"));

        var halt = Assert.Single(outputs, e => e.Subject == Subjects.FleetHalt);
        Assert.Equal(new FleetHalt("section-5-ramp", "proximity alert: person within 6 m", "truck-a"), halt.Read<FleetHalt>());
        Assert.Equal(SimClock.Parse("T+01:00"), halt.SimTimeMs);
        var lift = Assert.Single(outputs, e => e.Subject == Subjects.FleetHaltLifted);
        Assert.Equal(new FleetHaltLifted("section-5-ramp", "no proximity alert for 5 min", "truck-a"), lift.Read<FleetHaltLifted>());
        Assert.Equal(SimClock.Parse("T+06:00"), lift.SimTimeMs);
    }

    [Fact]
    public void A_further_alert_extends_the_halt_without_a_second_halt()
    {
        var outputs = Play(
            Truck("T+00:00", "section-5-ramp", TruckStatus.EnRoute, ToSection4),
            Alert("T+01:00"),
            Alert("T+04:00", metres: 3),
            Tick("T+06:00"),
            Tick("T+08:00"),
            Tick("T+09:00"));

        Assert.Single(outputs, e => e.Subject == Subjects.FleetHalt);
        Assert.Equal(SimClock.Parse("T+09:00"), Assert.Single(outputs, e => e.Subject == Subjects.FleetHaltLifted).SimTimeMs);
    }

    [Fact]
    public void An_alert_on_a_manned_or_unknown_truck_halts_nothing()
    {
        var outputs = Play(
            Truck("T+00:00", "section-1", TruckStatus.Idle, [], TruckType.Manned, "truck-b"),
            Alert("T+01:00", "truck-b", "section-1", 4),
            Alert("T+02:00", "truck-x", "section-1", 4));

        Assert.Empty(outputs);
    }

    [Fact]
    public void A_truck_halted_ahead_and_by_an_alert_is_lifted_only_when_both_have_cleared()
    {
        // People ahead in section-4 halt truck-a on the ramp; an alert follows; the people leave before the quiet window ends.
        var outputs = Play(
            Crew("T+00:00", "section-4"),
            Truck("T+00:00", "section-5-ramp", TruckStatus.EnRoute, ToSection4),
            Alert("T+01:00"),
            Crew("T+03:00", "section-1"),
            Tick("T+06:00"));

        Assert.Equal(2, outputs.Count(e => e.Subject == Subjects.FleetHalt));
        Assert.Equal(SimClock.Parse("T+06:00"), Assert.Single(outputs, e => e.Subject == Subjects.FleetHaltLifted).SimTimeMs);

        // The other way round: the quiet window ends first, the people leave later.
        outputs = Play(
            Crew("T+00:00", "section-4"),
            Truck("T+00:00", "section-5-ramp", TruckStatus.EnRoute, ToSection4),
            Alert("T+01:00"),
            Tick("T+06:00"),
            Crew("T+10:00", "section-1"));

        var lift = Assert.Single(outputs, e => e.Subject == Subjects.FleetHaltLifted);
        Assert.Equal((SimClock.Parse("T+10:00"), "no people in section-4 any more"), (lift.SimTimeMs, lift.Read<FleetHaltLifted>().Reason));
    }

    // ---- The fleet ---------------------------------------------------------------------------------------

    [Fact]
    public async Task A_truck_held_by_its_zones_halt_and_its_own_moves_again_only_when_both_are_lifted()
    {
        var ct = TestContext.Current.CancellationToken;
        var fleet = new FleetSimulator(watchSafetyLayer: false);
        await fleet.HandleAsync(BusEvent.Create("sim-0001", Subjects.FleetState, 0, ScenarioCompiler.Source, new FleetState("truck-a", TruckType.Autonomous, "section-2", TruckStatus.Idle, "section-2", [])), ct);

        BusEvent Safety(string id, string subject, object payload) => BusEvent.Create(id, subject, 0, ExclusionZoneController.ComponentName, payload);
        await fleet.HandleAsync(Safety("x-1", Subjects.FleetHalt, new FleetHalt("section-2", "proximity alert: person within 6 m", "truck-a")), ct);
        Assert.Empty(await fleet.HandleAsync(Safety("x-2", Subjects.FleetHalt, new FleetHalt("section-2", "methane 1.3%, threshold 1.0%")), ct));

        Assert.Empty(await fleet.HandleAsync(Safety("x-3", Subjects.FleetHaltLifted, new FleetHaltLifted("section-2", "methane 0.4%, below 0.5%")), ct));
        Assert.Equal(TruckStatus.Halted, fleet.Trucks["truck-a"].Status);

        // Free again where it loads, it starts loading over (increment 26a).
        var moved = Assert.Single(await fleet.HandleAsync(Safety("x-4", Subjects.FleetHaltLifted, new FleetHaltLifted("section-2", "no proximity alert for 5 min", "truck-a")), ct));
        Assert.Equal(TruckStatus.Loading, moved.Read<FleetState>().Status);
    }

    [Fact]
    public void Fleet_dispatch_sends_a_truck_on_once_its_halt_is_lifted()
    {
        var agent = new FleetDispatchAgent();
        var state = agent.InitialState;
        state = agent.Decide(state, Truck("T+00:00", "section-5-ramp", TruckStatus.EnRoute, ToSection4)).State;
        state = agent.Decide(state, Truck("T+01:00", "section-5-ramp", TruckStatus.Halted, [])).State;

        var step = agent.Decide(state, Truck("T+06:00", "section-5-ramp", TruckStatus.Idle, []));

        var command = Assert.Single(step.Outputs, o => o.Subject == Subjects.FleetCommandProposed).Payload as FleetCommand;
        Assert.NotNull(command);
        Assert.Equal(["section-5-ramp", "section-4"], command.Route);
        Assert.Contains("the halt of truck-a is lifted", command.Reason, StringComparison.Ordinal);
    }

    // ---- Safety Risk ----------------------------------------------------------------------------------

    [Fact]
    public void Safety_risk_scores_a_near_miss_yellow_on_its_own_and_adds_it_to_people_present()
    {
        var agent = new SafetyRiskAgent();
        var alone = agent.Decide(agent.InitialState, Alert("T+01:00"));

        var risk = Assert.Single(alone.Outputs).Payload as RiskZone;
        Assert.NotNull(risk);
        Assert.Equal(("section-5-ramp", 0.30, TarpLevel.Yellow), (risk.Zone, risk.Score, risk.Level));
        Assert.Equal(["sim-near-T+01:00-truck-a"], risk.Evidence);
        var reasons = SafetyRiskAgent.Assess(alone.State, "section-5-ramp", SimClock.Parse("T+01:00")).Reasons;
        Assert.Equal(["near miss: a person within 6 m of truck-a at T+00:01:00"], reasons);

        var withCrew = agent.Decide(agent.Decide(agent.InitialState, Crew("T+00:00", "section-1", 4)).State, Alert("T+01:00", "truck-b", "section-1", 4));
        var fused = Assert.Single(withCrew.Outputs).Payload as RiskZone;
        Assert.NotNull(fused);
        Assert.Equal((0.50, TarpLevel.Yellow), (fused.Score, fused.Level));
        Assert.DoesNotContain(withCrew.Outputs, o => o.Subject == Subjects.RiskRecommendation);
    }

    [Fact]
    public void A_near_miss_counts_for_fifteen_minutes()
    {
        var agent = new SafetyRiskAgent();
        var state = agent.Decide(agent.InitialState, Alert("T+00:00", "truck-b", "section-1", 4)).State;

        Assert.Equal(0.50, SafetyRiskAgent.Assess(agent.Decide(state, Crew("T+15:00", "section-1", 4)).State, "section-1", SimClock.Parse("T+15:00")).Score);
        var later = agent.Decide(state, Crew("T+15:01", "section-1", 4));
        Assert.Equal(TarpLevel.Green, Assert.Single(later.Outputs, o => o.Subject == Subjects.RiskZone).Payload is RiskZone { Level: var level } ? level : TarpLevel.Red);
    }

    // ---- Texts ----------------------------------------------------------------------------------------

    [Fact]
    public void The_alert_its_halt_and_its_lift_read_as_rule_x6_in_plain_words()
    {
        var alert = Alert("T+01:00", "truck-b", "section-1", 4);
        var halt = BusEvent.Create("exclusion-zone-0001", Subjects.FleetHalt, 0, ExclusionZoneController.ComponentName, new FleetHalt("section-5-ramp", "proximity alert: person within 6 m", "truck-a"));
        var lift = BusEvent.Create("exclusion-zone-0002", Subjects.FleetHaltLifted, 0, ExclusionZoneController.ComponentName, new FleetHaltLifted("section-5-ramp", "no proximity alert for 5 min", "truck-a"));

        Assert.Equal("Near miss: a person 4 m from truck-b in section-1", PlainText.Short(alert));
        Assert.Equal("proximity alert: person 4 m from truck-b (section-1)", EventText.Describe(alert));
        Assert.Equal(Provenance.World, Feed.ToEntry(1, alert).Provenance);
        Assert.Equal("X6", Origins.SafetyRuleOf(halt));
        Assert.Equal("X5", Origins.SafetyRuleOf(lift));
        Assert.Equal("truck-a stopped at the ramp: a person close by", PlainText.Short(halt));
        Assert.Equal("truck-a may drive on (no alert for 5 min)", PlainText.Short(lift));
        Assert.Equal("HALT truck-a at section-5-ramp (proximity alert: person within 6 m)", EventText.Describe(halt));
        Assert.Equal("near miss", PlainText.Causes([alert.Id], id => id == alert.Id ? alert.Subject : null));
    }

    // ---- The reserve scenario -------------------------------------------------------------------------

    [Fact]
    public async Task The_methane_scenario_halts_truck_a_on_the_ramp_and_leaves_manned_truck_b_to_its_driver()
    {
        var log = await new DemoKernel(DemoComponents.Create())
            .RunAsync(ScenarioCompiler.Schedule(BuiltInScenarios.MethaneSection2()), TestContext.Current.CancellationToken);

        var halt = Assert.Single(log, e => e.Subject == Subjects.FleetHalt && e.Read<FleetHalt>().TruckId is not null);
        Assert.Equal(("T+00:27:00", "truck-a"), (halt.SimTime, halt.Read<FleetHalt>().TruckId));
        var lift = Assert.Single(log, e => e.Subject == Subjects.FleetHaltLifted && e.Read<FleetHaltLifted>().TruckId is not null);
        Assert.Equal("T+00:32:00", lift.SimTime);
        Assert.Contains(log, e => e.Subject == Subjects.RiskZone && e.Read<RiskZone>() is { Zone: "section-1", Level: TarpLevel.Yellow } && e.SimTime == "T+00:16:00");
        Assert.Contains(log, e => e.Subject == Subjects.FleetState && e.Read<FleetState>() is { TruckId: "truck-a", Node: "section-4", Status: TruckStatus.Loading } && e.SimTime == "T+00:35:00");
        Assert.DoesNotContain(log, e => e.Subject == Subjects.FleetState && e.Read<FleetState>() is { TruckId: "truck-b", Status: TruckStatus.Halted });
    }

    [Fact]
    public void The_scenario_compiler_reads_a_proximity_step_and_refuses_an_unknown_truck_or_a_missing_distance()
    {
        var scenario = BuiltInScenarios.MethaneSection2();
        var alert = ScenarioCompiler.Compile(scenario).First(i => i.Event?.Subject == Subjects.SensorProximity).Event!;
        Assert.Equal(new ProximityAlert("truck-b", "section-1", 4), alert.Read<ProximityAlert>());

        scenario.Steps.First(s => s.Event == "sensor.proximity").Truck = "truck-x";
        Assert.Contains("unknown truck 'truck-x'", Assert.Throws<InvalidOperationException>(() => ScenarioCompiler.Compile(scenario)).Message, StringComparison.Ordinal);

        scenario = BuiltInScenarios.MethaneSection2();
        scenario.Steps.First(s => s.Event == "sensor.proximity").Metres = null;
        Assert.Contains("metres", Assert.Throws<InvalidOperationException>(() => ScenarioCompiler.Compile(scenario)).Message, StringComparison.Ordinal);
    }
}
