using Bahamut.Agents.Core;
using Bahamut.Agents.ShiftPlanning;
using Bahamut.Contracts;
using Bahamut.Demo.Kernel;
using Bahamut.Scenario;
using Bahamut.Simulator;

namespace Bahamut.Tests;

public class ShiftPlanningTests
{
    private int sequence;

    private BusEvent Event<T>(string subject, string time, T payload, string source = "simulator") =>
        BusEvent.Create($"e-{++sequence:D4}", subject, SimClock.Parse(time), source, payload);

    private static readonly CrewMember[] Members =
    [
        new("p-supervisor", "supervisor", 0.5),
        new("p-miner", "miner", 1.9),
        new("p-fitter", "fitter", 2.5),
    ];

    private BusEvent Crew(string time, string zone, IReadOnlyList<CrewMember>? members = null, string id = "crew-x", string source = "simulator") =>
        Event(Subjects.CrewPosition, time, new CrewPosition(id, zone, 3, members), source);

    private BusEvent Risk(string zone, TarpLevel level, string time = "T+12:00") =>
        Event(Subjects.RiskZone, time, new RiskZone(zone, 0.9, level, []), "safety-risk");

    private BusEvent Truck(string node, params string[] route) =>
        Event(Subjects.FleetState, "T-05:00", new FleetState("truck-x", TruckType.Autonomous, node, TruckStatus.EnRoute, route[^1], route), "fleet-sim");

    private static List<ShiftRosterProposal> Proposals(IEnumerable<BusEvent> events) =>
        [.. AgentReplay.Run(new ShiftPlanningAgent(), events)
            .Where(o => o.Subject == Subjects.ShiftRosterProposed)
            .Select(o => (ShiftRosterProposal)o.Payload)];

    // ---- Reassignment ------------------------------------------------------------------------------

    [Fact]
    public void A_withdrawn_crew_is_reassigned_until_the_shift_change_and_the_fatigue_limit_is_checked()
    {
        var proposal = Assert.Single(Proposals(
        [
            Crew("T-05:00", "section-4", Members),
            Risk("section-4", TarpLevel.Orange),
            Crew("T+15:00", "section-1", source: "crew-sim"),   // the withdrawal carries no member list
        ]));

        Assert.Equal(("crew-x", "section-4", "section-1"), (proposal.CrewId, proposal.FromZone, proposal.ToZone));
        Assert.Equal(SimClock.Parse("T+08:00:00"), proposal.UntilSimTimeMs);
        Assert.Equal(DecisionType.HumanDecision, proposal.DecisionType);

        // From T-05:00 to T+08:00 is 8.08 h: 1.9 + 8.08 = 9.98 (fine), 2.5 + 8.08 = 10.58 (flagged).
        Assert.Equal(
            [("p-supervisor", 8.58, false), ("p-miner", 9.98, false), ("p-fitter", 10.58, true)],
            proposal.Members.Select(m => (m.PersonId, m.ProjectedHours, m.FatigueViolation)));
        Assert.Equal("p-fitter (fitter) would work 10 h 35 min by T+08:00:00, more than 10 h per shift", Assert.Single(proposal.Violations));
    }

    [Fact]
    public void Moving_out_of_a_zone_below_orange_is_not_a_withdrawal()
    {
        Assert.Empty(Proposals([Crew("T-05:00", "section-4", Members), Risk("section-4", TarpLevel.Yellow), Crew("T+15:00", "section-1")]));
        Assert.Empty(Proposals([Crew("T-05:00", "section-4", Members), Crew("T+15:00", "section-1")]));
    }

    [Fact]
    public void A_crew_without_a_member_list_gets_no_roster()
    {
        Assert.Empty(Proposals([Crew("T-05:00", "section-4"), Risk("section-4", TarpLevel.Orange), Crew("T+15:00", "section-1")]));
    }

    [Fact]
    public void The_target_avoids_closed_zones_and_zones_used_by_autonomous_trucks()
    {
        var proposal = Assert.Single(Proposals(
        [
            Crew("T-05:00", "section-4", Members),
            Truck(MineLayout.Decline, MineLayout.Decline, "section-1", "section-2"),     // truck heading to section-2
            Event(Subjects.ZoneLock, "T+00:00", new ZoneLock("section-1", true, "blast re-entry", 1), "exclusion-zone"),
            Risk("section-4", TarpLevel.Orange),
            Crew("T+15:00", "section-5-ramp"),
        ]));

        // section-1 is locked, section-2 has a truck coming, section-4 is orange: section-3 is left.
        Assert.Equal("section-3", proposal.ToZone);
    }

    [Fact]
    public void No_open_section_means_no_proposal()
    {
        var events = new List<BusEvent> { Crew("T-05:00", "section-4", Members), Risk("section-4", TarpLevel.Orange) };
        events.AddRange(new[] { "section-1", "section-2", "section-3" }.Select(z => Event(Subjects.ZoneLock, "T+00:00", new ZoneLock(z, true, "blast re-entry", 1), "exclusion-zone")));
        events.Add(Crew("T+15:00", "section-5-ramp"));

        Assert.Empty(Proposals(events));
    }

    // ---- Main scenario -----------------------------------------------------------------------------

    [Fact]
    public async Task Main_scenario_reassigns_crew_a_after_the_withdrawal_with_exactly_one_fatigue_violation()
    {
        var log = await new DemoKernel(DemoComponents.Create())
            .RunAsync(ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast()), TestContext.Current.CancellationToken);

        var proposal = log.Single(e => e.Subject == Subjects.ShiftRosterProposed);
        var withdrawal = log.Single(e => e.Source == CrewSimulator.ComponentName);
        Assert.True(log.ToList().IndexOf(proposal) > log.ToList().IndexOf(withdrawal));

        var roster = proposal.Read<ShiftRosterProposal>();
        Assert.Equal(("crew-a", "section-4", "section-1"), (roster.CrewId, roster.FromZone, roster.ToZone));
        Assert.Equal(6, roster.Members.Count);
        Assert.Equal("a-fitter", Assert.Single(roster.Members, m => m.FatigueViolation).PersonId);
        Assert.Single(roster.Violations);
        Assert.Contains(withdrawal.Id, roster.Evidence);
        Assert.Equal(("template", "shift-planning/v1"), (roster.Rationale?.Model, roster.Rationale?.PromptVersion));
    }

    [Fact]
    public void Shift_planning_decisions_replay_identically()
    {
        static string Run() => System.Text.Json.JsonSerializer.Serialize(
            AgentReplay.Run(new ShiftPlanningAgent(), ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast()).Where(i => !i.IsPause).Select(i => i.Event!))
                .Select(o => o.Payload).ToList(),
            BahamutJson.Options);

        Assert.Equal(Run(), Run());
    }

    // ---- Scenario members --------------------------------------------------------------------------

    [Fact]
    public void Crew_members_are_compiled_into_the_initial_crew_position()
    {
        var crewA = ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast())
            .Select(i => i.Event).OfType<BusEvent>()
            .Where(e => e.Subject == Subjects.CrewPosition)
            .Select(e => e.Read<CrewPosition>())
            .First(c => c.CrewId == "crew-a");

        Assert.Equal(6, crewA.Members!.Count);
        Assert.Equal(new CrewMember("a-fitter", "fitter", 2.5), crewA.Members.Single(m => m.Qualification == "fitter"));
    }

    [Theory]
    [InlineData(2, "headcount")]
    [InlineData(1, "unique id")]
    public void Invalid_member_lists_are_rejected(int headcount, string complaint)
    {
        var members = headcount == 2
            ? new List<MemberDefinition> { new() { Id = "m1", Qualification = "miner" } }
            : [new() { Id = "m1", Qualification = "miner", HoursWorked = -1 }];
        var scenario = new ScenarioDefinition
        {
            Scenario = "members",
            Crews = [new() { Id = "c", Zone = "section-1", Headcount = headcount, Members = members }],
        };

        var ex = Assert.Throws<InvalidOperationException>(() => ScenarioCompiler.Compile(scenario));
        Assert.Contains(complaint, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Members_are_read_from_yaml()
    {
        var scenario = ScenarioLoader.Parse("""
            scenario: yaml-members
            crews:
              - id: crew-y
                zone: section-2
                headcount: 1
                members:
                  - { id: y-1, qualification: miner, hoursWorked: 3.25 }
            """);

        var member = Assert.Single(Assert.Single(scenario.Crews).Members);
        Assert.Equal(("y-1", "miner", 3.25), (member.Id, member.Qualification, member.HoursWorked));
    }
}
