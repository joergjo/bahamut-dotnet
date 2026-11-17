using Bahamut.Agents.Core;
using Bahamut.Agents.FleetDispatch;
using Bahamut.Contracts;
using Bahamut.Demo.Kernel;
using Bahamut.Safety.Envelope;
using Bahamut.Scenario;

namespace Bahamut.Tests;

public class FleetDispatchTests
{
    private const string Ramp = "section-5-ramp";
    private int sequence;

    private BusEvent Event<T>(string subject, string source, T payload, string time = "T+12:00") =>
        BusEvent.Create($"e-{++sequence:D4}", subject, SimClock.Parse(time), source, payload);

    private BusEvent Truck(string id, TruckType type, string node, params string[] route) =>
        Event(Subjects.FleetState, "fleet-sim", new FleetState(id, type, node, route.Length > 0 ? TruckStatus.EnRoute : TruckStatus.Idle, route.LastOrDefault() ?? node, route));

    private BusEvent Risk(string zone, TarpLevel level) => Event(Subjects.RiskZone, "safety-risk", new RiskZone(zone, 0.9, level, []));

    private BusEvent Crew(string id, string zone) => Event(Subjects.CrewPosition, "simulator", new CrewPosition(id, zone, 4));

    private BusEvent Rejected(string commandId) =>
        Event(Subjects.EnvelopeVerdict, SafetyEnvelope.ComponentName, new EnvelopeVerdict(commandId, "x", false, [new RuleViolation("E3", "test")]));

    private BusEvent Approved(string commandId) =>
        Event(Subjects.EnvelopeVerdict, SafetyEnvelope.ComponentName, new EnvelopeVerdict(commandId, "x", true, []));

    private static List<FleetCommand> Proposals(IEnumerable<AgentOutput> outputs) =>
        [.. outputs.Where(o => o.Subject == Subjects.FleetCommandProposed).Select(o => (FleetCommand)o.Payload)];

    private static async Task<IReadOnlyList<BusEvent>> RunKernel(ScenarioDefinition scenario) =>
        await new DemoKernel(DemoComponents.Create()).RunAsync(ScenarioCompiler.Compile(scenario), TestContext.Current.CancellationToken);

    // ---- Act 3 in the main scenario ----------------------------------------------------------------

    [Fact]
    public async Task Act_3_ramp_route_is_rejected_by_E3_then_the_next_route_is_approved_and_driven()
    {
        var log = await RunKernel(BuiltInScenarios.SeismicAfterBlast());

        var act3 = log.Where(e => e.Subject is Subjects.FleetCommandProposed or Subjects.EnvelopeVerdict or Subjects.FleetCommandApproved).ToList();
        Assert.Equal(
            [
                (Subjects.FleetCommandProposed, "fleet-dispatch-cmd-0001"),
                (Subjects.EnvelopeVerdict, "fleet-dispatch-cmd-0001"),
                (Subjects.FleetCommandProposed, "fleet-dispatch-cmd-0002"),
                (Subjects.EnvelopeVerdict, "fleet-dispatch-cmd-0002"),
                (Subjects.FleetCommandApproved, "fleet-dispatch-cmd-0002"),
            ],
            act3.Select(e => (e.Subject, e.Subject == Subjects.EnvelopeVerdict ? e.Read<EnvelopeVerdict>().CommandId : e.Read<FleetCommand>().Id)));

        var first = act3[0].Read<FleetCommand>();
        Assert.Equal([MineLayout.Decline, Ramp, "section-2"], first.Route);
        var rejection = act3[1].Read<EnvelopeVerdict>();
        Assert.False(rejection.Approved);
        Assert.Equal("E3", Assert.Single(rejection.Violations).Rule);
        Assert.Equal([MineLayout.Decline, "section-1", "section-2"], act3[2].Read<FleetCommand>().Route);
        Assert.True(act3[3].Read<EnvelopeVerdict>().Approved);
        Assert.All(act3, e => Assert.Equal(SimClock.Parse("T+12:00"), e.SimTimeMs));

        // Rationales: template text, versioned prompt, the second one mentions the rejection.
        Assert.Equal(("template", "fleet-dispatch/v1"), (first.Rationale?.Model, first.Rationale?.PromptVersion));
        Assert.Contains("E3", act3[2].Read<FleetCommand>().Rationale!.Text, StringComparison.Ordinal);

        // truck-a takes the approved route and never enters section-4.
        var truckA = log.Where(e => e.Subject == Subjects.FleetState).Select(e => e.Read<FleetState>()).Where(s => s.TruckId == "truck-a").ToList();
        Assert.DoesNotContain(truckA, s => s.Node == "section-4");
        Assert.Equal("fleet-dispatch-cmd-0002", truckA[^1].CommandId);
        Assert.DoesNotContain(log, e => e.Subject == Subjects.FleetRecommendation);
    }

    [Fact]
    public async Task With_no_open_loading_zone_dispatch_stops_the_truck_and_recommends_manual_dispatch()
    {
        // Same as the main scenario, but a third crew works in section-2: no loading zone is left for truck-a.
        var scenario = BuiltInScenarios.SeismicAfterBlast();
        scenario.Crews.Add(new CrewDefinition { Id = "crew-c", Zone = "section-2", Headcount = 3 });

        var log = await RunKernel(scenario);

        var stop = log.Single(e => e.Subject == Subjects.FleetCommandProposed).Read<FleetCommand>();
        Assert.Equal([MineLayout.Decline], stop.Route);
        Assert.True(log.Single(e => e.Subject == Subjects.EnvelopeVerdict).Read<EnvelopeVerdict>().Approved);
        var recommendation = log.Single(e => e.Subject == Subjects.FleetRecommendation).Read<FleetRecommendation>();
        Assert.Equal(DecisionType.HumanDecision, recommendation.DecisionType);
        Assert.StartsWith(FleetDispatchAgent.ManualDispatch, recommendation.Recommendation, StringComparison.Ordinal);
        Assert.NotNull(recommendation.Rationale);

        // Stopped at the decline; the act 5 kill switch then hands it to manual dispatch where it stands.
        var truckA = log.Where(e => e.Subject == Subjects.FleetState).Select(e => e.Read<FleetState>()).Where(s => s.TruckId == "truck-a").ToList();
        Assert.Equal((MineLayout.Decline, TruckStatus.Idle), (truckA[^2].Node, truckA[^2].Status));
        Assert.Equal((MineLayout.Decline, TruckStatus.ManualDispatch), (truckA[^1].Node, truckA[^1].Status));
    }

    // ---- Attempts ----------------------------------------------------------------------------------

    [Fact]
    public void After_three_rejections_dispatch_stops_the_truck_and_recommends_manual_dispatch()
    {
        // section-4 orange, no crews: the nearest open loading zone is section-1, with three routes from the decline.
        var agent = new FleetDispatchAgent();
        var setup = new[] { Truck("truck-x", TruckType.Autonomous, MineLayout.Decline, MineLayout.Decline, Ramp, "section-4"), Risk("section-4", TarpLevel.Orange) };
        var outputs = AgentReplay.Run(agent, setup).ToList();
        var events = setup.ToList();

        for (var attempt = 1; attempt <= FleetDispatchAgent.MaxAttempts; attempt++)
        {
            var proposal = Proposals(outputs).Last();
            Assert.Equal($"{FleetDispatchAgent.AgentName}-cmd-{attempt:D4}", proposal.Id);
            Assert.Equal("section-1", proposal.Route[^1]);
            events.Add(Rejected(proposal.Id));
            outputs = [.. AgentReplay.Run(agent, events)];
        }

        var proposals = Proposals(outputs);
        Assert.Equal(FleetDispatchAgent.MaxAttempts + 1, proposals.Count);
        Assert.Equal(
            [[MineLayout.Decline, "section-1"], [MineLayout.Decline, Ramp, "section-2", "section-1"], [MineLayout.Decline, Ramp, "section-4", "section-3", "section-2", "section-1"]],
            proposals.Take(3).Select(p => p.Route));
        Assert.Equal([MineLayout.Decline], proposals[^1].Route);
        var recommendation = (FleetRecommendation)Assert.Single(outputs, o => o.Subject == Subjects.FleetRecommendation).Payload;
        Assert.Equal(DecisionType.HumanDecision, recommendation.DecisionType);
        Assert.Equal(1 + FleetDispatchAgent.MaxAttempts, recommendation.Evidence.Count); // the trigger and each rejection
    }

    [Fact]
    public void The_cap_holds_even_when_more_routes_are_left()
    {
        // A locked ramp: section-4 stays the destination, and there are four routes from the crusher to it.
        Assert.True(MineLayout.Routes(MineLayout.Crusher, "section-4").Count > FleetDispatchAgent.MaxAttempts);
        var agent = new FleetDispatchAgent();
        var events = new List<BusEvent>
        {
            Truck("truck-x", TruckType.Autonomous, MineLayout.Crusher, MineLayout.Crusher, MineLayout.Decline, Ramp, "section-4"),
            Event(Subjects.ZoneLock, "exclusion-zone", new ZoneLock(Ramp, true, "blast re-entry", 1)),
        };

        for (var attempt = 1; attempt <= FleetDispatchAgent.MaxAttempts; attempt++)
        {
            events.Add(Rejected($"{FleetDispatchAgent.AgentName}-cmd-{attempt:D4}"));
        }

        var proposals = Proposals(AgentReplay.Run(agent, events));
        Assert.Equal(FleetDispatchAgent.MaxAttempts, proposals.Count(p => p.Route.Count > 1));
        Assert.Equal([MineLayout.Crusher], proposals[^1].Route);
    }

    [Fact]
    public void An_approval_ends_the_plan_and_unknown_verdicts_are_ignored()
    {
        var events = new List<BusEvent>
        {
            Truck("truck-x", TruckType.Autonomous, MineLayout.Decline, MineLayout.Decline, Ramp, "section-4"),
            Risk("section-4", TarpLevel.Orange),
        };
        events.Add(Approved("fleet-dispatch-cmd-0001"));
        events.Add(Rejected("fleet-dispatch-cmd-0001"));   // late rejection of a finished plan
        events.Add(Rejected("someone-else-0001"));

        var outputs = AgentReplay.Run(new FleetDispatchAgent(), events);

        Assert.Single(Proposals(outputs));
        Assert.DoesNotContain(outputs, o => o.Subject == Subjects.FleetRecommendation);
    }

    // ---- Who is re-planned -------------------------------------------------------------------------

    [Fact]
    public void Only_autonomous_trucks_en_route_into_a_closed_zone_are_re_planned()
    {
        var outputs = AgentReplay.Run(new FleetDispatchAgent(),
        [
            Truck("auto-affected", TruckType.Autonomous, MineLayout.Decline, MineLayout.Decline, Ramp, "section-4"),
            Truck("auto-elsewhere", TruckType.Autonomous, MineLayout.Decline, MineLayout.Decline, "section-1"),
            Truck("auto-idle-in-zone", TruckType.Autonomous, "section-4"),
            Truck("manned-affected", TruckType.Manned, MineLayout.Decline, MineLayout.Decline, Ramp, "section-4"),
            Risk("section-4", TarpLevel.Orange),
        ]);

        Assert.Equal(["auto-affected"], Proposals(outputs).Select(p => p.TruckId));
    }

    [Fact]
    public void Yellow_does_not_trigger_a_re_plan_and_a_passed_zone_does_not_count()
    {
        var outputs = AgentReplay.Run(new FleetDispatchAgent(),
        [
            Truck("t1", TruckType.Autonomous, MineLayout.Decline, MineLayout.Decline, Ramp, "section-4"),
            Risk("section-4", TarpLevel.Yellow),
            Truck("t2", TruckType.Autonomous, "section-2", Ramp, "section-2", "section-1"),
            Risk(Ramp, TarpLevel.Orange),
        ]);

        // t1's remaining route enters the orange ramp; t2 has already passed it.
        Assert.Equal(["t1"], Proposals(outputs).Select(p => p.TruckId));
    }

    [Fact]
    public void A_lock_on_the_route_keeps_an_open_destination_and_proposes_the_shortest_route_first()
    {
        var outputs = AgentReplay.Run(new FleetDispatchAgent(),
        [
            Truck("t1", TruckType.Autonomous, MineLayout.Decline, MineLayout.Decline, "section-1", "section-2"),
            Event(Subjects.ZoneLock, "exclusion-zone", new ZoneLock("section-1", true, "blast re-entry", 1)),
        ]);

        var proposal = Assert.Single(Proposals(outputs));
        Assert.Equal(MineLayout.Routes(MineLayout.Decline, "section-2")[0], proposal.Route);
        Assert.Contains("section-1 is locked", proposal.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void A_new_loading_zone_is_open_free_of_crews_and_nearest()
    {
        var outputs = AgentReplay.Run(new FleetDispatchAgent(),
        [
            Truck("t1", TruckType.Autonomous, MineLayout.Decline, MineLayout.Decline, Ramp, "section-4"),
            Crew("crew-b", "section-1"),
            Event(Subjects.ZoneLock, "exclusion-zone", new ZoneLock("section-3", true, "blast re-entry", 1)),
            Risk("section-4", TarpLevel.Orange),
        ]);

        // section-1 has people, section-3 is locked, section-4 is orange: section-2 is left.
        Assert.Equal("section-2", Assert.Single(Proposals(outputs)).Route[^1]);
    }

    [Fact]
    public void Dispatch_decisions_replay_identically()
    {
        static string Run() => System.Text.Json.JsonSerializer.Serialize(
            AgentReplay.Run(new FleetDispatchAgent(), ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast()).Where(i => !i.IsPause).Select(i => i.Event!))
                .Select(o => o.Payload).ToList(),
            BahamutJson.Options);

        Assert.Equal(Run(), Run());
    }
}
