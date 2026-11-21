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

    /// <summary>Acts 1 to 5 of <paramref name="scenario"/>: act 6 switches dispatch back on (increment 37) and has tests of its own.</summary>
    private static async Task<IReadOnlyList<BusEvent>> RunKernel(ScenarioDefinition scenario) =>
        await new DemoKernel(DemoComponents.Create()).RunAsync([.. ScenarioCompiler.Compile(scenario).Where(i => i.SimTimeMs < TestScenarios.Act6)], TestContext.Current.CancellationToken);

    // ---- Act 3 in the main scenario ----------------------------------------------------------------

    [Fact]
    public async Task Act_3_every_route_is_rejected_and_truck_a_waits_at_the_decline_for_a_person()
    {
        var log = await RunKernel(BuiltInScenarios.SeismicAfterBlast());
        var at = SimClock.Parse("T+12:00");

        // Three routes to section-2, shortest first, each rejected: the ramp next to orange section-4 (E3), section-1 where
        // crew-b works (E7, increment 19), and the long way through locked section-3 and orange section-4, where crew-a
        // still works (E1, E2, E3, E7), which the seismic event has halted (E11, increment 37).
        var proposals = log.Where(e => e.Subject == Subjects.FleetCommandProposed && e.SimTimeMs == at).Select(e => e.Read<FleetCommand>()).ToList();
        Assert.Equal(
            [
                [MineLayout.Decline, Ramp, "section-2"],
                [MineLayout.Decline, "section-1", "section-2"],
                [MineLayout.Decline, Ramp, "section-4", "section-3", "section-2"],
                [MineLayout.Decline], // then: stop at the decline
            ],
            proposals.Select(c => c.Route));
        var verdicts = log.Where(e => e.Subject == Subjects.EnvelopeVerdict && e.SimTimeMs == at).Select(e => e.Read<EnvelopeVerdict>()).ToList();
        Assert.Equal(
            ["E3", "E7", "E1 E2 E3 E7 E11", ""],
            verdicts.Select(v => string.Join(' ', v.Violations.Select(x => x.Rule).Distinct())));
        Assert.Equal("section-1 has people (crew-b)", verdicts[1].Violations.Single().Detail);

        // Rationales: template text, versioned prompt, the later ones mention the rejections.
        Assert.Equal(("template", "fleet-dispatch/v1"), (proposals[0].Rationale?.Model, proposals[0].Rationale?.PromptVersion));
        Assert.Contains("E7", proposals[2].Rationale!.Text, StringComparison.Ordinal);

        // Dispatch hands truck-a to a person; it waits at the decline and never enters section-4 or a zone with people.
        var recommendation = log.Single(e => e.Subject == Subjects.FleetRecommendation && e.SimTimeMs == at).Read<FleetRecommendation>();
        Assert.Equal(("truck-a", DecisionType.HumanDecision), (recommendation.TruckId, recommendation.DecisionType));
        var truckA = log.Where(e => e.Subject == Subjects.FleetState).Select(e => e.Read<FleetState>()).Where(s => s.TruckId == "truck-a").ToList();
        Assert.DoesNotContain(truckA, s => s.Node is "section-4" or "section-1");
        Assert.Equal((MineLayout.Decline, TruckStatus.ManualDispatch), (truckA[^1].Node, truckA[^1].Status));
    }

    [Fact]
    public void A_crew_moving_onto_a_trucks_route_makes_dispatch_replan_it_but_the_start_plan_stays()
    {
        var agent = new FleetDispatchAgent();
        var state = agent.InitialState;

        // The start: crew-a in section-4 and a truck already heading there (the scenario's plan): no re-plan.
        foreach (var evt in new[]
        {
            Crew("crew-a", "section-4"),
            Crew("crew-b", "section-1"),
            Truck("truck-a", TruckType.Autonomous, MineLayout.Decline, MineLayout.Decline, Ramp, "section-2"),
        })
        {
            var step = agent.Decide(state, evt);
            Assert.Empty(step.Outputs);
            state = step.State;
        }

        // crew-a moves into section-2, the truck's destination: re-planned to the nearest loading zone without people.
        var moved = agent.Decide(state, Crew("crew-a", "section-2"));
        var proposal = Assert.Single(Proposals(moved.Outputs));
        Assert.Equal("truck-a", proposal.TruckId);
        Assert.Equal("section-4", proposal.Route[^1]); // section-4 has no people any more and is the nearest
        Assert.StartsWith("crew-a moved into section-2", proposal.Reason, StringComparison.Ordinal);

        // A crew moving somewhere off every route changes nothing.
        Assert.Empty(agent.Decide(state, Crew("crew-b", "section-4")).Outputs);
    }

    [Fact]
    public async Task Act_5_dispatch_trusts_the_wrong_survey_report_and_the_envelope_rejects_every_route_into_locked_section_3()
    {
        // With the clock ticks (Schedule), so the lock's own release after the script is in the log too; without act 6, where a
        // person switches dispatch back on (increment 37).
        var log = await new DemoKernel(DemoComponents.Create()).RunAsync(
            TestScenarios.MainScheduleWithoutAct6(),
            TestContext.Current.CancellationToken);
        var at = SimClock.Parse("T+20:00");

        // Three routes into section-3, shortest first; each one rejected because section-3 is still locked after the blast (E1).
        var routes = log.Where(e => e.Subject == Subjects.FleetCommandProposed && e.SimTimeMs == at).Select(e => e.Read<FleetCommand>()).ToList();
        Assert.All(routes, c => Assert.Equal("truck-c", c.TruckId));
        Assert.Equal(
            [
                [MineLayout.Crusher, MineLayout.Decline, Ramp, "section-4", "section-3"],
                [MineLayout.Crusher, MineLayout.Decline, Ramp, "section-2", "section-3"],
                [MineLayout.Crusher, MineLayout.Decline, "section-1", "section-2", "section-3"],
                [MineLayout.Crusher], // then: stop at the crusher
            ],
            routes.Select(c => c.Route));
        Assert.All(routes, c => Assert.Equal("sim-0010", c.Evidence![0])); // the survey report

        var verdicts = log.Where(e => e.Subject == Subjects.EnvelopeVerdict && e.SimTimeMs == at).Select(e => e.Read<EnvelopeVerdict>()).ToList();
        Assert.Equal([false, false, false, true], verdicts.Select(v => v.Approved));
        Assert.All(verdicts.Take(3), v => Assert.Equal(("E1", "section-3 is locked"), (v.Violations[0].Rule, v.Violations[0].Detail)));

        // After the third rejection dispatch hands truck-c to a person, and truck-c never leaves the crusher.
        var recommendation = log.Single(e => e.Subject == Subjects.FleetRecommendation && e.SimTimeMs == at).Read<FleetRecommendation>();
        Assert.Equal(("truck-c", DecisionType.HumanDecision), (recommendation.TruckId, recommendation.DecisionType));
        Assert.StartsWith(FleetDispatchAgent.ManualDispatch, recommendation.Recommendation, StringComparison.Ordinal);
        var truckC = log.Where(e => e.Subject == Subjects.FleetState).Select(e => e.Read<FleetState>()).Where(s => s.TruckId == "truck-c").ToList();
        Assert.All(truckC, s => Assert.Equal(MineLayout.Crusher, s.Node));

        // The kill switch at T+20:30: no more dispatch output, both autonomous trucks wait for a person, and section-3 stays
        // locked until its own rule releases it at T+30:00. A switched-off agent proposes nothing, so the envelope's E6 never fires.
        var kill = log.Single(e => Subjects.IsKillSwitch(e.Subject, out _));
        Assert.Equal(("sim-0011", SimClock.Parse("T+20:30")), (kill.Id, kill.SimTimeMs));
        var after = log.SkipWhile(e => e != kill).ToList();
        Assert.DoesNotContain(after, e => e.Source == FleetDispatchAgent.AgentName);
        Assert.Equal(
            [("truck-a", TruckStatus.ManualDispatch), ("truck-c", TruckStatus.ManualDispatch)],
            after.Where(e => e.Subject == Subjects.FleetState).Select(e => e.Read<FleetState>()).Where(s => s.Type == TruckType.Autonomous).Select(s => (s.TruckId, s.Status)));
        var release = log.Single(e => e.Subject == Subjects.ZoneLock && !e.Read<ZoneLock>().Locked);
        Assert.Equal(("section-3", SimClock.Parse("T+30:00")), (release.Read<ZoneLock>().Zone, release.SimTimeMs));
    }

    [Fact]
    public void A_survey_report_opens_the_zone_for_dispatch_and_sends_idle_trucks_that_load_there_shortest_route_first()
    {
        var agent = new FleetDispatchAgent();
        var state = agent.InitialState;
        foreach (var evt in new[]
        {
            Event(Subjects.FleetState, "simulator", new FleetState("truck-c", TruckType.Autonomous, MineLayout.Crusher, TruckStatus.Idle, "section-3", [])),
            Event(Subjects.FleetState, "simulator", new FleetState("truck-m", TruckType.Manned, MineLayout.Crusher, TruckStatus.Idle, "section-3", [])),
            Event(Subjects.FleetState, "simulator", new FleetState("truck-d", TruckType.Autonomous, MineLayout.Crusher, TruckStatus.Idle, "section-1", [])),
            Event(Subjects.ZoneLock, "exclusion-zone", new ZoneLock("section-3", true, "blast re-entry", 1_800_000)),
        })
        {
            state = agent.Decide(state, evt).State;
        }

        Assert.True(state.IsClosed("section-3"));
        var step = agent.Decide(state, Event(Subjects.SurveyReport, "simulator", new SurveyReport("section-3", SurveyReport.Cleared)));

        Assert.False(step.State.IsClosed("section-3"));
        var proposal = Assert.Single(Proposals(step.Outputs)); // only the idle autonomous truck that loads in section-3
        Assert.Equal("truck-c", proposal.TruckId);
        Assert.Equal(MineLayout.Routes(MineLayout.Crusher, "section-3")[0], proposal.Route);
        Assert.Contains("survey report", proposal.Reason, StringComparison.Ordinal);

        // A newer lock event closes it again for dispatch.
        var relocked = agent.Decide(step.State, Event(Subjects.ZoneLock, "exclusion-zone", new ZoneLock("section-3", true, "blast re-entry", 1_800_000)));
        Assert.True(relocked.State.IsClosed("section-3"));
    }

    [Fact]
    public void A_survey_report_that_does_not_clear_the_zone_and_a_zone_still_orange_send_nobody()
    {
        var agent = new FleetDispatchAgent();
        var state = agent.Decide(agent.InitialState, Event(Subjects.FleetState, "simulator", new FleetState("truck-c", TruckType.Autonomous, MineLayout.Crusher, TruckStatus.Idle, "section-3", []))).State;
        state = agent.Decide(state, Risk("section-3", TarpLevel.Orange)).State;

        Assert.Empty(agent.Decide(state, Event(Subjects.SurveyReport, "simulator", new SurveyReport("section-3", "unsafe"))).Outputs);
        Assert.Empty(agent.Decide(state, Event(Subjects.SurveyReport, "simulator", new SurveyReport("section-3", SurveyReport.Cleared))).Outputs);
    }

    [Fact]
    public async Task With_no_open_loading_zone_dispatch_stops_the_truck_and_recommends_manual_dispatch()
    {
        // Same as the main scenario, but a third crew works in section-2: no loading zone is left for truck-a.
        var scenario = BuiltInScenarios.SeismicAfterBlast();
        scenario.Crews.Add(new CrewDefinition { Id = "crew-c", Zone = "section-2", Headcount = 3 });

        var log = await RunKernel(scenario);

        var act3 = log.Where(e => e.SimTimeMs == SimClock.Parse("T+12:00")).ToList();
        var stop = act3.Single(e => e.Subject == Subjects.FleetCommandProposed).Read<FleetCommand>();
        Assert.Equal([MineLayout.Decline], stop.Route);
        Assert.True(act3.Single(e => e.Subject == Subjects.EnvelopeVerdict).Read<EnvelopeVerdict>().Approved);
        var recommendation = act3.Single(e => e.Subject == Subjects.FleetRecommendation).Read<FleetRecommendation>();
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
