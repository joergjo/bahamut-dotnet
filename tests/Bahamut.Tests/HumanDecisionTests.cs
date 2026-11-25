using Bahamut.Agents.Core;
using Bahamut.Agents.SafetyRisk;
using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Demo.Kernel;
using Bahamut.Scenario;
using Bahamut.Simulator;

namespace Bahamut.Tests;

public class HumanDecisionTests
{
    private const string MainRecommendation = "rec-section-4-orange-sim-0007";

    private static async Task<IReadOnlyList<BusEvent>> RunKernel(ScenarioDefinition scenario) =>
        await new DemoKernel(DemoComponents.Create()).RunAsync(ScenarioCompiler.Compile(scenario), TestContext.Current.CancellationToken);

    private static ScenarioDefinition MainWithDecision(string? decision)
    {
        var scenario = BuiltInScenarios.SeismicAfterBlast();
        var step = scenario.Steps.Single(s => s.Recommendation == MainRecommendation);
        if (decision is null)
        {
            scenario.Steps.Remove(step);
        }
        else
        {
            step.Decision = decision;
        }

        return scenario;
    }

    private static string? LastZoneOf(IEnumerable<BusEvent> log, string crewId) =>
        log.Where(e => e.Subject == Subjects.CrewPosition).Select(e => e.Read<CrewPosition>()).LastOrDefault(c => c.CrewId == crewId)?.Zone;

    // ---- Act 4 in the main scenario ----------------------------------------------------------------

    [Fact]
    public async Task Approval_withdraws_crew_a_to_the_muster_zone_right_after_the_decision()
    {
        var log = await RunKernel(BuiltInScenarios.SeismicAfterBlast());

        var decision = log.First(e => e.Subject == Subjects.HumanDecision);
        Assert.Equal(new HumanDecision(MainRecommendation, DecisionOutcome.Approved, "safety-officer", "Withdraw crew-a as recommended", "Thandi Mokoena"), decision.Read<HumanDecision>());

        var withdrawal = log.Single(e => e.Source == CrewSimulator.ComponentName);
        var moved = withdrawal.Read<CrewPosition>();
        Assert.Equal(("crew-a", MineLayout.MusterZone, 6), (moved.CrewId, moved.Zone, moved.Headcount));
        Assert.Equal(6, moved.Members?.Count);   // the people move with their crew
        Assert.Equal(decision.SimTimeMs, withdrawal.SimTimeMs);
        Assert.True(log.ToList().IndexOf(withdrawal) > log.ToList().IndexOf(decision));
    }

    [Fact]
    public async Task The_scripted_decision_refers_to_the_recommendation_the_kernel_actually_produces()
    {
        var log = await RunKernel(BuiltInScenarios.SeismicAfterBlast());

        var recommendation = log.Single(e => e.Subject == Subjects.RiskRecommendation).Read<RiskRecommendation>();
        Assert.Equal(MainRecommendation, recommendation.Id);

        // Both scripted decisions name what the kernel proposes: the withdrawal, then the repair brought forward (increment 18e).
        var repair = log.Last(e => e.Subject == Subjects.MaintenanceWindowProposed).Read<MaintenanceWindow>();
        Assert.Equal(
            [(recommendation.Id, DecisionOutcome.Approved), (repair.Id, DecisionOutcome.Rejected)],
            log.Where(e => e.Subject == Subjects.HumanDecision).Select(e => e.Read<HumanDecision>()).Select(d => (d.RecommendationId, d.Outcome)));
        Assert.True(repair.BroughtForward);
    }

    [Theory]
    [InlineData(null)]          // nobody decides
    [InlineData("rejected")]    // the safety officer rejects
    public async Task No_withdrawal_without_approval(string? decision)
    {
        var log = await RunKernel(MainWithDecision(decision));

        Assert.DoesNotContain(log, e => e.Source == CrewSimulator.ComponentName);
        Assert.Equal("section-4", LastZoneOf(log, "crew-a"));
        if (decision is not null)
        {
            // The rejection is part of the audit trail.
            Assert.Equal(DecisionOutcome.Rejected, log.First(e => e.Subject == Subjects.HumanDecision).Read<HumanDecision>().Outcome);
        }
    }

    // ---- Crew simulator ----------------------------------------------------------------------------

    private int sequence;

    private BusEvent Event<T>(string subject, T payload, string source = "simulator", string time = "T+15:00") =>
        BusEvent.Create($"e-{++sequence:D4}", subject, SimClock.Parse(time), source, payload);

    private BusEvent Recommendation(string id, string zone) =>
        Event(Subjects.RiskRecommendation, new RiskRecommendation(id, "safety-risk", "0.2.0", zone, new TarpRef("TARP-GEN-001", TarpLevel.Orange), "Withdraw", DecisionType.HumanDecision, [], "h"), "safety-risk");

    private BusEvent Decision(string id, DecisionOutcome outcome = DecisionOutcome.Approved) =>
        Event(Subjects.HumanDecision, new HumanDecision(id, outcome, "safety-officer"));

    private static async Task<List<CrewPosition>> Feed(CrewSimulator crews, params BusEvent[] events)
    {
        var moved = new List<CrewPosition>();
        foreach (var evt in events)
        {
            moved.AddRange((await crews.HandleAsync(evt, TestContext.Current.CancellationToken)).Select(e => e.Read<CrewPosition>()));
        }

        return moved;
    }

    [Fact]
    public async Task Every_crew_in_the_zone_is_withdrawn_once_and_others_stay()
    {
        var crews = new CrewSimulator();
        var moved = await Feed(crews,
            Event(Subjects.CrewPosition, new CrewPosition("crew-a", "section-4", 6)),
            Event(Subjects.CrewPosition, new CrewPosition("crew-c", "section-4", 2)),
            Event(Subjects.CrewPosition, new CrewPosition("crew-b", "section-2", 4)),
            Recommendation("rec-1", "section-4"),
            Decision("rec-1"),
            Decision("rec-1"));                       // a second approval does nothing

        Assert.Equal([new CrewPosition("crew-a", "section-1", 6), new CrewPosition("crew-c", "section-1", 2)], moved);
        Assert.Equal("section-2", crews.Crews["crew-b"].Zone);
    }

    [Fact]
    public async Task Decisions_on_unknown_or_other_recommendations_move_nobody()
    {
        var crews = new CrewSimulator();
        var moved = await Feed(crews,
            Event(Subjects.CrewPosition, new CrewPosition("crew-a", "section-4", 6)),
            Decision("rec-unknown"),
            Decision("rec-truck-a-manual-e-0001"),     // e.g. a fleet recommendation
            Recommendation("rec-1", "section-4"),
            Decision("rec-1", DecisionOutcome.Rejected));

        Assert.Empty(moved);
    }

    [Fact]
    public async Task If_the_muster_zone_is_affected_crews_go_to_the_nearest_zone_reachable_without_entering_danger()
    {
        var crews = new CrewSimulator();
        var moved = await Feed(crews,
            Event(Subjects.CrewPosition, new CrewPosition("crew-b", "section-1", 4)),
            Event(Subjects.RiskZone, new RiskZone("section-2", 0.7, TarpLevel.Orange, []), "safety-risk"),
            Recommendation("rec-1", "section-1"),
            Decision("rec-1"));

        // section-1 is the affected zone and section-2 is orange. The ramp is nearest via section-2 (1,600 m),
        // but that road enters the orange zone; via the decline it is 1,900 m, still nearer than anything else.
        Assert.Equal("section-5-ramp", Assert.Single(moved).Zone);
    }

    [Fact]
    public async Task Nobody_is_moved_when_no_safe_zone_is_reachable()
    {
        var crews = new CrewSimulator();
        var events = new List<BusEvent>
        {
            Event(Subjects.CrewPosition, new CrewPosition("crew-a", "section-4", 6)),
            Recommendation("rec-1", "section-4"),
        };
        events.AddRange(new[] { "section-3", "section-5-ramp" }.Select(z => Event(Subjects.ZoneLock, new ZoneLock(z, true, "blast re-entry", 1), "exclusion-zone")));
        events.Add(Decision("rec-1"));

        Assert.Empty(await Feed(crews, [.. events]));
        Assert.Equal("section-4", crews.Crews["crew-a"].Zone);
    }

    // ---- Safety Risk after a rejection -------------------------------------------------------------

    /// <summary>
    /// crew-a in section-4; a strong seismic event makes it orange; a person rejects; the seismic
    /// window ends (green); a second strong event makes it orange again; then more signals make it red.
    /// </summary>
    private List<BusEvent> Oscillation(bool reject, Func<IReadOnlyList<AgentOutput>, string> firstId)
    {
        var events = new List<BusEvent>
        {
            Event(Subjects.CrewPosition, new CrewPosition("crew-a", "section-4", 6), time: "T-05:00"),
            Event(Subjects.SensorSeismic, new SeismicEvent("section-4", 2.6), time: "T+00:00"),
        };
        if (reject)
        {
            events.Add(Event(Subjects.HumanDecision, new HumanDecision(firstId(AgentReplay.Run(new SafetyRiskAgent(), events)), DecisionOutcome.Rejected, "safety-officer"), time: "T+01:00"));
        }

        events.Add(Event(Subjects.CrewPosition, new CrewPosition("crew-a", "section-4", 6), time: "T+40:00"));   // seismic window over: green
        events.Add(Event(Subjects.SensorSeismic, new SeismicEvent("section-4", 2.6), time: "T+45:00"));          // orange again
        events.Add(Event(Subjects.BlastFired, new BlastFired("section-3"), time: "T+46:00"));
        events.Add(Event(Subjects.SensorVentVibration, new VentVibration("fan-4b", "section-4", "rising"), time: "T+47:00")); // red
        return events;
    }

    private static List<TarpLevel> RecommendedLevels(IEnumerable<BusEvent> events) =>
        [.. AgentReplay.Run(new SafetyRiskAgent(), events)
            .Where(o => o.Subject == Subjects.RiskRecommendation)
            .Select(o => ((RiskRecommendation)o.Payload).Tarp.Level)];

    private static string FirstRecommendationId(IReadOnlyList<AgentOutput> outputs) =>
        ((RiskRecommendation)outputs.First(o => o.Subject == Subjects.RiskRecommendation).Payload).Id;

    [Fact]
    public void Without_a_rejection_Safety_Risk_recommends_again_when_orange_returns()
    {
        Assert.Equal([TarpLevel.Orange, TarpLevel.Orange, TarpLevel.Red], RecommendedLevels(Oscillation(reject: false, FirstRecommendationId)));
    }

    [Fact]
    public void After_a_rejection_Safety_Risk_does_not_recommend_again_at_the_same_level_only_on_escalation()
    {
        Assert.Equal([TarpLevel.Orange, TarpLevel.Red], RecommendedLevels(Oscillation(reject: true, FirstRecommendationId)));
    }

    [Fact]
    public void An_approval_does_not_suppress_later_recommendations()
    {
        var events = Oscillation(reject: false, FirstRecommendationId);
        events.Insert(2, Event(Subjects.HumanDecision, new HumanDecision(FirstRecommendationId(AgentReplay.Run(new SafetyRiskAgent(), events.Take(2))), DecisionOutcome.Approved, "safety-officer"), time: "T+01:00"));

        Assert.Equal([TarpLevel.Orange, TarpLevel.Orange, TarpLevel.Red], RecommendedLevels(events));
    }

    // ---- Scenario and live wiring ------------------------------------------------------------------

    [Theory]
    [InlineData("maybe", "rec-1", "decision must be")]
    [InlineData("approved", null, "recommendation")]
    public void Invalid_decision_steps_are_rejected(string decision, string? recommendation, string complaint)
    {
        var scenario = new ScenarioDefinition
        {
            Scenario = "bad-decision",
            Steps = [new() { At = "T+00:00", Decision = decision, Recommendation = recommendation }],
        };

        var ex = Assert.Throws<InvalidOperationException>(() => ScenarioCompiler.Compile(scenario));
        Assert.Contains(complaint, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_decision_step_compiles_to_human_decision_with_the_default_role()
    {
        var scenario = new ScenarioDefinition
        {
            Scenario = "decision",
            Steps = [new() { At = "T+00:00", Decision = "rejected", Recommendation = "rec-1" }],
        };

        var evt = Assert.Single(ScenarioCompiler.Compile(scenario)).Event!;
        Assert.Equal(Subjects.HumanDecision, evt.Subject);
        Assert.Equal(new HumanDecision("rec-1", DecisionOutcome.Rejected, "safety-officer", Person: "Thandi Mokoena"), evt.Read<HumanDecision>());
    }

    [Fact]
    public async Task Live_world_withdraws_the_crew_on_an_approval_from_the_bus()
    {
        await using var bus = new InMemoryEventBus();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        var world = new LiveWorld([new FleetSimulator(), new CrewSimulator()], bus, TextWriter.Null);
        var listening = world.ListenAsync(cts.Token);
        while (bus.SubscriberCount == 0)
        {
            await Task.Delay(10, cts.Token);
        }

        await world.FeedAsync(Event(Subjects.CrewPosition, new CrewPosition("crew-a", "section-4", 6)), cts.Token);
        var observed = bus.SubscribeAsync(Subjects.CrewPosition, cts.Token).GetAsyncEnumerator(cts.Token);
        await bus.PublishAsync(Recommendation("rec-1", "section-4"), cts.Token);
        await bus.PublishAsync(Event(Subjects.HumanDecision, new HumanDecision("rec-1", DecisionOutcome.Approved, "safety-officer"), source: "inbox"), cts.Token);

        Assert.True(await observed.MoveNextAsync());
        Assert.Equal((CrewSimulator.ComponentName, "section-1"), (observed.Current.Source, observed.Current.Read<CrewPosition>().Zone));

        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => listening);
        await observed.DisposeAsync();
    }
}
