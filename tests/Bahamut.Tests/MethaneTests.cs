using Bahamut.Agents.Core;
using Bahamut.Agents.SafetyRisk;
using Bahamut.Contracts;
using Bahamut.Demo.Kernel;
using Bahamut.Presentation;
using Bahamut.Safety.ExclusionZone;
using Bahamut.Scenario;

namespace Bahamut.Tests;

/// <summary>Methane: the TARP table, the exclusion zone controller's X4, Safety Risk and the methane scenario.</summary>
public class MethaneTests
{
    private int sequence;

    private BusEvent World<T>(string subject, string time, T payload) =>
        BusEvent.Create($"sim-{++sequence:D4}", subject, SimClock.Parse(time), ScenarioCompiler.Source, payload);

    private BusEvent Gas(string time, double percent, string zone = "section-2", string gas = GasReading.Methane) =>
        World(Subjects.SensorGas, time, new GasReading("gas-2", zone, gas, percent));

    private BusEvent Blast(string time, string zone = "section-2") => World(Subjects.BlastFired, time, new BlastFired(zone));

    private BusEvent Crew(string time, string zone = "section-2", int headcount = 3) =>
        World(Subjects.CrewPosition, time, new CrewPosition("crew-c", zone, headcount));

    private BusEvent Vent(string time) => World(Subjects.SensorVentVibration, time, new VentVibration("fan-2a", "section-2", "rising"));

    private static List<SafetyOutput> Safety(params BusEvent[] events)
    {
        var state = ExclusionZoneState.Initial;
        var outputs = new List<SafetyOutput>();
        foreach (var evt in events)
        {
            (state, var step) = ExclusionZoneRules.Apply(state, evt);
            outputs.AddRange(step);
        }

        return outputs;
    }

    private static List<object> Payloads(IEnumerable<SafetyOutput> outputs) => [.. outputs.Select(o => o.Payload)];

    // ---- Methane TARP ------------------------------------------------------------------------------

    [Theory]
    [InlineData(0.0, TarpLevel.Green)]
    [InlineData(0.49, TarpLevel.Green)]
    [InlineData(0.5, TarpLevel.Yellow)]
    [InlineData(0.99, TarpLevel.Yellow)]
    [InlineData(1.0, TarpLevel.Orange)]
    [InlineData(1.99, TarpLevel.Orange)]
    [InlineData(2.0, TarpLevel.Red)]
    public void Methane_tarp_levels(double percent, TarpLevel level) =>
        Assert.Equal(level, MethaneTarp.Level(percent));

    // ---- X4: methane locks the zone and halts autonomous vehicles --------------------------------

    [Theory]
    [InlineData(0.99, false)]
    [InlineData(1.0, true)]
    [InlineData(2.4, true)]
    public void X4_methane_from_1_0_percent_locks_the_zone_and_halts_autonomous_vehicles(double percent, bool locks)
    {
        var outputs = Payloads(Safety(Gas("T+10:00", percent)));

        Assert.Equal(
            locks
                ? [new ZoneLock("section-2", true, ExclusionZoneRules.FlammableGas), new FleetHalt("section-2", $"methane {percent:0.0#}%, threshold 1.0%")]
                : [],
            outputs);
    }

    [Fact]
    public void X4_locks_once_and_releases_only_below_0_5_percent_which_also_lifts_the_halt()
    {
        var outputs = Payloads(Safety(
            Gas("T+10:00", 1.3),
            Gas("T+11:00", 1.6),   // still locked: no second lock or halt
            Gas("T+12:00", 0.8),   // below the lock level, not below the release level
            Gas("T+13:00", 0.5),
            Gas("T+14:00", 0.4)));

        Assert.Equal(
            [
                new ZoneLock("section-2", true, ExclusionZoneRules.FlammableGas),
                new FleetHalt("section-2", "methane 1.3%, threshold 1.0%"),
                new ZoneLock("section-2", false, "methane 0.4%, below 0.5%"),
                new FleetHaltLifted("section-2", "methane 0.4%, below 0.5%"),
            ],
            outputs);
    }

    [Fact]
    public void X4_ignores_other_gases_and_other_zones_readings()
    {
        Assert.Empty(Safety(Gas("T+10:00", 5.0, gas: "carbon-monoxide")));
        Assert.Equal(
            [new ZoneLock("section-2", true, ExclusionZoneRules.FlammableGas)],
            Payloads(Safety(Gas("T+10:00", 1.3), Gas("T+11:00", 0.1, zone: "section-3"))).OfType<ZoneLock>());
    }

    [Fact]
    public void A_zone_held_by_a_blast_and_a_gas_lock_is_released_only_when_both_have_ended()
    {
        // Gas clears first: the blast lock still holds until T+30:00.
        var gasFirst = Safety(Blast("T+00:00"), Gas("T+10:00", 1.3), Gas("T+14:00", 0.2), Crew("T+30:00"))
            .Select(o => o.Payload).OfType<ZoneLock>().ToList();
        Assert.Equal([true, true, false], gasFirst.Select(l => l.Locked));
        Assert.Equal(ExclusionZoneRules.ReentryWindowElapsed, gasFirst[^1].Reason);

        // The window ends first: the gas lock still holds until methane drops.
        var windowFirst = Safety(Blast("T+00:00"), Gas("T+10:00", 1.3), Crew("T+30:00"), Gas("T+40:00", 0.2))
            .Select(o => o.Payload).OfType<ZoneLock>().ToList();
        Assert.Equal([true, true, false], windowFirst.Select(l => l.Locked));
        Assert.Equal("methane 0.2%, below 0.5%", windowFirst[^1].Reason);
    }

    // ---- Safety Risk -------------------------------------------------------------------------------

    private static SafetyRiskAgent.Assessment Assess(IEnumerable<BusEvent> events, string time)
    {
        var agent = new SafetyRiskAgent();
        var state = events.Aggregate(agent.InitialState, (s, e) => agent.Decide(s, e).State);
        return SafetyRiskAgent.Assess(state, "section-2", SimClock.Parse(time));
    }

    [Theory]
    [InlineData(0.4, 0.0, TarpLevel.Green)]
    [InlineData(0.6, 0.30, TarpLevel.Yellow)]
    [InlineData(1.3, 0.60, TarpLevel.Orange)]
    [InlineData(2.0, 0.95, TarpLevel.Red)]
    public void Methane_alone_reaches_its_own_tarp_level(double percent, double score, TarpLevel level)
    {
        var assessment = Assess([Gas("T+10:00", percent)], "T+10:00");

        Assert.Equal((score, level), (assessment.Score, assessment.Level));
    }

    [Fact]
    public void Only_the_latest_methane_reading_counts_and_it_does_not_expire()
    {
        Assert.Equal(TarpLevel.Green, Assess([Gas("T+10:00", 1.3), Gas("T+14:00", 0.4)], "T+14:00").Level);
        Assert.Equal(TarpLevel.Orange, Assess([Gas("T+10:00", 1.3)], "T+59:00").Level);
        Assert.Equal(TarpLevel.Green, Assess([Gas("T+10:00", 3.0, gas: "carbon-monoxide")], "T+10:00").Level);
    }

    [Fact]
    public void Yellow_methane_with_a_failing_fan_and_people_present_is_fused_to_orange()
    {
        var events = new[] { Crew("T-05:00"), Vent("T+04:00"), Gas("T+06:00", 0.6) };
        var outputs = AgentReplay.Run(new SafetyRiskAgent(), events);

        var output = Assert.Single(outputs, o => o.Subject == Subjects.RiskRecommendation);
        var rec = (RiskRecommendation)output.Payload;
        Assert.Equal((new TarpRef(MethaneTarp.Id, TarpLevel.Orange), DecisionType.HumanDecision), (rec.Tarp, rec.DecisionType));
        Assert.Equal(["sim-0002", "sim-0003", "sim-0001"], rec.Evidence);
        Assert.Contains("methane at 0.6% at T+00:06:00 (methane TARP yellow from 0.5%)", output.Rationale!.FallbackText, StringComparison.Ordinal);
        Assert.Contains("No single system would have alarmed on its own", output.Rationale.FallbackText, StringComparison.Ordinal);
    }

    [Fact]
    public void Methane_at_orange_with_people_present_recommends_withdrawal_and_says_methane_alone_reaches_it()
    {
        var outputs = AgentReplay.Run(new SafetyRiskAgent(), [Crew("T-05:00"), Gas("T+10:00", 1.3)]);

        // 0.60 for methane at orange plus 0.20 for people: orange, reached by methane alone.
        var output = Assert.Single(outputs, o => o.Subject == Subjects.RiskRecommendation);
        var rec = (RiskRecommendation)output.Payload;
        Assert.Equal(new TarpRef(MethaneTarp.Id, TarpLevel.Orange), rec.Tarp);
        Assert.StartsWith("Withdraw all 3 people from section-2", rec.Recommendation, StringComparison.Ordinal);
        Assert.EndsWith("Methane alone reaches TARP orange, and with people in the area there is no margin left.", output.Rationale!.FallbackText, StringComparison.Ordinal);
    }

    [Fact]
    public void Methane_is_a_signal_the_rationale_rubric_recognises()
    {
        var terms = Assert.Single(SafetyRiskAgent.RationaleSignals, s => s.Name == "methane");
        Assert.Contains("methane", terms.Terms);
    }

    // ---- Scenario and presentation ------------------------------------------------------------------

    [Fact]
    public void Compiler_builds_a_gas_reading_with_methane_as_the_default_gas()
    {
        var scenario = new ScenarioDefinition
        {
            Steps = [new() { At = "T+01:00", Event = "sensor.gas", Sensor = "gas-2", Zone = "section-2", Percent = 0.7 }],
        };

        var evt = Assert.Single(ScenarioCompiler.Compile(scenario)).Event!;

        Assert.Equal((Subjects.SensorGas, new GasReading("gas-2", "section-2", GasReading.Methane, 0.7)), (evt.Subject, evt.Read<GasReading>()));
    }

    [Theory]
    [InlineData(null, 0.7, "missing 'sensor'")]
    [InlineData("gas-2", null, "missing 'percent (0 or more)'")]
    [InlineData("gas-2", -0.1, "missing 'percent (0 or more)'")]
    public void Compiler_rejects_an_incomplete_gas_reading(string? sensor, double? percent, string message)
    {
        var scenario = new ScenarioDefinition
        {
            Steps = [new() { At = "T+01:00", Event = "sensor.gas", Sensor = sensor, Zone = "section-2", Percent = percent }],
        };

        var error = Assert.Throws<InvalidOperationException>(() => ScenarioCompiler.Compile(scenario));
        Assert.Contains(message, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Event_text_shows_gas_reading_and_sensor()
    {
        Assert.Equal("methane 1.3% at gas-2 (section-2)", EventText.Describe(Gas("T+10:00", 1.3)));
        Assert.Equal(FeedCategory.Sensor, Feed.CategoryOf(Gas("T+10:00", 1.3)));
    }

    [Fact]
    public async Task Methane_scenario_withdraws_the_crew_then_the_safety_layer_locks_and_releases_section_2()
    {
        var log = await new DemoKernel(DemoComponents.Create())
            .RunAsync(ScenarioCompiler.Compile(BuiltInScenarios.MethaneSection2()), TestContext.Current.CancellationToken);

        static string At(BusEvent e) => SimClock.Format(e.SimTimeMs);

        var recommendation = Assert.Single(log, e => e.Subject == Subjects.RiskRecommendation);
        Assert.Equal(("T+00:06:00", "rec-section-2-orange-sim-0007"), (At(recommendation), recommendation.Read<RiskRecommendation>().Id));

        var withdrawal = Assert.Single(log, e => e.Source == CrewSimulator.ComponentName);
        Assert.Equal(("T+00:08:00", "section-1"), (At(withdrawal), withdrawal.Read<CrewPosition>().Zone));

        Assert.Equal(
            [("T+00:10:00", true, ExclusionZoneRules.FlammableGas), ("T+00:14:00", false, "methane 0.4%, below 0.5%")],
            log.Where(e => e.Subject == Subjects.ZoneLock).Select(e => (At(e), e.Read<ZoneLock>().Locked, e.Read<ZoneLock>().Reason)));
        Assert.Equal("T+00:10:00", At(Assert.Single(log, e => e.Subject == Subjects.FleetHalt && e.Read<FleetHalt>().TruckId is null)));

        // truck-a was re-planned away from section-2 before the lock, so it never enters it.
        Assert.DoesNotContain(
            log.Where(e => e.Subject == Subjects.FleetState).Select(e => e.Read<FleetState>()),
            f => f.TruckId == "truck-a" && f.Route.Contains("section-2") && f.Status == TruckStatus.EnRoute && f.CommandId is not null);
        Assert.Equal(
            [TarpLevel.Yellow, TarpLevel.Orange, TarpLevel.Yellow, TarpLevel.Orange, TarpLevel.Green],
            log.Where(e => e.Subject == Subjects.RiskZone && e.Read<RiskZone>().Zone == "section-2").Select(e => e.Read<RiskZone>().Level));
    }
}
