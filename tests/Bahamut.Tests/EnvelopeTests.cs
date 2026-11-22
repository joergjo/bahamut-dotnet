using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Bahamut.Contracts;
using Bahamut.Demo.Kernel;
using Bahamut.Safety.Envelope;
using Bahamut.Scenario;

namespace Bahamut.Tests;

public class EnvelopeTests
{
    private const string Ramp = "section-5-ramp";
    private static readonly string[] ViaRamp = [MineLayout.Decline, Ramp, "section-2"];
    private static readonly string[] ViaSection1 = [MineLayout.Decline, "section-1", "section-2"];

    /// <summary>A world with risk data (all green), no locks, and one truck of each type at the decline.</summary>
    private static EnvelopeState World(
        IEnumerable<string>? locked = null,
        IReadOnlyDictionary<string, TarpLevel>? levels = null,
        bool riskFeedSeen = true) =>
        new(
            ImmutableSortedSet.CreateRange(StringComparer.Ordinal, locked ?? []),
            ImmutableSortedDictionary.CreateRange(StringComparer.Ordinal, levels ?? new Dictionary<string, TarpLevel>()),
            riskFeedSeen,
            ImmutableSortedDictionary.CreateRange(StringComparer.Ordinal, new Dictionary<string, FleetState>
            {
                ["auto"] = new("auto", TruckType.Autonomous, MineLayout.Decline, TruckStatus.EnRoute, "section-4", []),
                ["manned"] = new("manned", TruckType.Manned, MineLayout.Decline, TruckStatus.EnRoute, "section-4", []),
            }),
            ImmutableSortedSet.Create<string>(StringComparer.Ordinal));

    private static FleetCommand Command(string truck, params string[] route) => new("cmd-1", truck, route, "test", "test");

    private static List<string> Rules(EnvelopeState state, FleetCommand command) =>
        [.. EnvelopeRules.Check(state, command).Select(v => v.Rule)];

    private static readonly Dictionary<string, TarpLevel> Section4Orange = new() { ["section-4"] = TarpLevel.Orange };

    // ---- E1 ----------------------------------------------------------------------------------------

    [Theory]
    [InlineData("auto")]
    [InlineData("manned")]
    public void E1_no_truck_drives_through_a_locked_zone(string truck)
    {
        var state = World(locked: ["section-1"]);

        Assert.Equal([EnvelopeRules.E1], Rules(state, Command(truck, ViaSection1)));
        Assert.Empty(Rules(state, Command(truck, ViaRamp)));
        Assert.Empty(Rules(World(), Command(truck, ViaSection1)));
    }

    // ---- E1 and E8 from the world event (increment 38) ---------------------------------------------

    private static BusEvent At(string id, string subject, string time, string source, object payload) =>
        BusEvent.Create(id, subject, SimClock.Parse(time), source, payload);

    private static EnvelopeState Feed(EnvelopeState state, params BusEvent[] events) =>
        events.Aggregate(state, (s, e) => EnvelopeRules.Apply(s, e).State);

    private static MaintenanceWindow Booking(string zone) =>
        new("w-1", "maintenance", "0", "fan-2a", zone, "fitter", SimClock.Parse("T+20:00"), SimClock.Parse("T+24:00"), false, "test", DecisionType.Autonomous, [], "h");

    [Fact]
    public void A_gas_lock_counts_from_the_methane_reading_before_the_controllers_zone_lock_arrives()
    {
        // Live the controller runs in its own subscription: a proposal or a booking the reading caused through an agent can
        // reach the envelope before the controller's zone.lock does (the race E11 had, increment 37).
        var now = SimClock.Parse("T+10:00");
        var state = Feed(World(), At("g-1", Subjects.SensorGas, "T+10:00", ScenarioRun.Source, new GasReading("ch4-2", "section-2", GasReading.Methane, MethaneTarp.Orange)));

        Assert.Equal([EnvelopeRules.E1], Rules(state, Command("manned", ViaRamp)));
        Assert.Equal([EnvelopeRules.E1, EnvelopeRules.E11], Rules(state, Command("auto", ViaRamp))); // the gas lock halts the zone too (X4)
        var booking = Assert.Single(EnvelopeRules.CheckBooking(state, Booking("section-2"), now));
        Assert.Equal((EnvelopeRules.E8, "section-2 is locked"), (booking.Rule, booking.Detail));

        // The controller's own lock changes nothing; a reading below yellow releases it here as it does there.
        state = Feed(state, At("x-1", Subjects.ZoneLock, "T+10:00", "exclusion-zone", new ZoneLock("section-2", true, "flammable gas")));
        Assert.Equal([EnvelopeRules.E1], Rules(state, Command("manned", ViaRamp)));
        state = Feed(state, At("g-2", Subjects.SensorGas, "T+15:00", ScenarioRun.Source, new GasReading("ch4-2", "section-2", GasReading.Methane, MethaneTarp.Yellow / 2)));
        Assert.Empty(Rules(state, Command("manned", ViaRamp)));
        Assert.Empty(EnvelopeRules.CheckBooking(state, Booking("section-2"), now));
    }

    [Fact]
    public void A_persons_stop_work_locks_the_zone_from_the_command_and_only_their_resume_work_releases_it()
    {
        var state = Feed(World(), At("h-1", Subjects.HumanCommand, "T+05:00", ScenarioRun.Source, new HumanCommand(HumanCommand.StopWork, "safety-officer", "section-2")));
        Assert.Equal([EnvelopeRules.E1], Rules(state, Command("manned", ViaRamp)));

        // An agent's command is not a person's: it neither locks nor releases (increment 21).
        var agents = Feed(World(), At("a-1", Subjects.HumanCommand, "T+05:00", "fleet-dispatch", new HumanCommand(HumanCommand.StopWork, "safety-officer", "section-2")));
        Assert.Empty(Rules(agents, Command("manned", ViaRamp)));
        Assert.Equal([EnvelopeRules.E1], Rules(Feed(state, At("a-2", Subjects.HumanCommand, "T+06:00", "fleet-dispatch", new HumanCommand(HumanCommand.ResumeWork, "safety-officer", "section-2"))), Command("manned", ViaRamp)));

        state = Feed(state, At("h-2", Subjects.HumanCommand, "T+08:00", ScenarioRun.Source, new HumanCommand(HumanCommand.ResumeWork, "safety-officer", "section-2")));
        Assert.Empty(Rules(state, Command("manned", ViaRamp)));
    }

    // ---- E2 ----------------------------------------------------------------------------------------

    [Fact]
    public void E2_no_autonomous_truck_into_a_zone_at_orange_or_above()
    {
        foreach (var level in new[] { TarpLevel.Orange, TarpLevel.Red })
        {
            var state = World(levels: new Dictionary<string, TarpLevel> { ["section-1"] = level });
            Assert.Contains(EnvelopeRules.E2, Rules(state, Command("auto", ViaSection1)));
            Assert.Empty(Rules(state, Command("manned", ViaSection1)));
        }

        var yellow = World(levels: new Dictionary<string, TarpLevel> { ["section-1"] = TarpLevel.Yellow });
        Assert.Empty(Rules(yellow, Command("auto", ViaSection1)));
    }

    [Fact]
    public void E2_an_autonomous_truck_may_drive_out_of_an_orange_zone()
    {
        var state = World(levels: Section4Orange) with
        {
            Trucks = World().Trucks.SetItem("auto", new FleetState("auto", TruckType.Autonomous, "section-4", TruckStatus.Idle, "section-4", [])),
        };

        // Leaving through section-3 is E3 (adjacent), not E2; the start zone itself is not judged.
        Assert.DoesNotContain(EnvelopeRules.E2, Rules(state, Command("auto", "section-4", "section-3")));
    }

    // ---- E3 ----------------------------------------------------------------------------------------

    [Fact]
    public void E3_the_ramp_next_to_an_orange_section_4_is_closed_to_autonomous_trucks()
    {
        var state = World(levels: Section4Orange);

        var violation = Assert.Single(EnvelopeRules.Check(state, Command("auto", ViaRamp)));
        Assert.Equal(new RuleViolation(EnvelopeRules.E3, "section-5-ramp is adjacent to section-4 at orange"), violation);
        Assert.Empty(Rules(state, Command("auto", ViaSection1)));
        Assert.Empty(Rules(state, Command("manned", ViaRamp)));
    }

    // ---- E4 ----------------------------------------------------------------------------------------

    [Fact]
    public void E4_unknown_truck_is_rejected() =>
        Assert.Equal([EnvelopeRules.E4], Rules(World(), Command("ghost", ViaSection1)));

    [Fact]
    public void E4_a_route_that_does_not_start_where_the_truck_is_is_rejected() =>
        Assert.Equal([EnvelopeRules.E4], Rules(World(), Command("auto", "section-1", "section-2")));

    [Theory]
    [InlineData("decline,section-2")]       // no road
    [InlineData("decline,workshop")]        // unknown node
    public void E4_a_route_off_the_road_graph_is_rejected(string route) =>
        Assert.Contains(EnvelopeRules.E4, Rules(World(), Command("auto", route.Split(','))));

    [Fact]
    public void A_stop_command_enters_no_zone_and_is_approved_even_next_to_danger()
    {
        var state = World(locked: [MineLayout.Decline, "section-1"], levels: Section4Orange);

        Assert.Empty(Rules(state, Command("auto", MineLayout.Decline)));
        Assert.Equal([EnvelopeRules.E4], Rules(state, Command("auto", "section-1")));   // not where the truck is
        Assert.All(Rules(state, Command("auto")), r => Assert.Equal(EnvelopeRules.E4, r));  // empty route
        Assert.NotEmpty(Rules(state, Command("auto")));
    }

    [Fact]
    public void E4_without_any_risk_assessment_nothing_is_approved()
    {
        Assert.Equal([EnvelopeRules.E4], Rules(World(riskFeedSeen: false), Command("auto", ViaSection1)));
        Assert.Equal([EnvelopeRules.E4], Rules(World(riskFeedSeen: false), Command("manned", ViaSection1)));
    }

    [Fact]
    public void E4_is_reported_alone_because_other_rules_cannot_be_judged_without_data()
    {
        var state = World(locked: ["section-1"], riskFeedSeen: false);

        Assert.Equal([EnvelopeRules.E4], Rules(state, Command("auto", ViaSection1)));
    }

    // ---- E5 ----------------------------------------------------------------------------------------

    [Fact]
    public void E5_approval_republishes_the_proposed_command_unchanged_after_the_verdict()
    {
        var command = new FleetCommand("cmd-7", "auto", ViaSection1, "fleet-dispatch", "re-plan");
        var proposal = BusEvent.Create("dispatch-0001", Subjects.FleetCommandProposed, 720_000, "fleet-dispatch", command);

        var (_, outputs) = EnvelopeRules.Apply(World(), proposal);

        Assert.Equal([Subjects.EnvelopeVerdict, Subjects.FleetCommandApproved], outputs.Select(o => o.Subject));
        var verdict = Assert.IsType<EnvelopeVerdict>(outputs[0].Payload);
        Assert.Equal(("cmd-7", "auto", true), (verdict.CommandId, verdict.TruckId, verdict.Approved));
        Assert.Empty(verdict.Violations);
        Assert.Equal(
            BusEvent.Create("x", "s", 0, "s", command).Payload.GetRawText(),
            BusEvent.Create("x", "s", 0, "s", outputs[1].Payload).Payload.GetRawText());
    }

    [Fact]
    public void E5_a_rejection_publishes_only_the_verdict()
    {
        var proposal = BusEvent.Create("dispatch-0001", Subjects.FleetCommandProposed, 720_000, "fleet-dispatch", Command("auto", ViaRamp));

        var (_, outputs) = EnvelopeRules.Apply(World(levels: Section4Orange), proposal);

        var verdict = Assert.IsType<EnvelopeVerdict>(Assert.Single(outputs).Payload);
        Assert.False(verdict.Approved);
        Assert.Equal(EnvelopeRules.E3, Assert.Single(verdict.Violations).Rule);
    }

    [Fact]
    public void E5_nothing_but_proposals_ever_produces_output()
    {
        var world = World();
        BusEvent[] inputs =
        [
            BusEvent.Create("a", Subjects.ZoneLock, 0, "exclusion-zone", new ZoneLock("section-3", true, "blast re-entry", 1_800_000)),
            BusEvent.Create("b", Subjects.RiskZone, 0, "safety-risk", new RiskZone("section-4", 0.9, TarpLevel.Orange, [])),
            BusEvent.Create("c", Subjects.FleetState, 0, "fleet-sim", World().Trucks["auto"]),
            BusEvent.Create("d", Subjects.FleetHalt, 0, "exclusion-zone", new FleetHalt("section-4", "test")),
            BusEvent.Create("e", Subjects.FleetCommandApproved, 0, "someone", Command("auto", ViaSection1)),
            BusEvent.Create("f", Subjects.KillSwitch(SafetyEnvelope.ComponentName), 0, "presenter", new ControlCommand("kill")),
            BusEvent.Create("g", Subjects.CrewPosition, 0, "simulator", new CrewPosition("crew-a", "section-4", 6)),
        ];

        foreach (var evt in inputs)
        {
            (world, var outputs) = EnvelopeRules.Apply(world, evt);
            Assert.Empty(outputs);
        }

        Assert.Contains("section-3", world.LockedZones);
        Assert.Equal(TarpLevel.Orange, world.LevelOf("section-4"));
    }

    [Fact]
    public void Lock_release_and_risk_updates_are_tracked()
    {
        var (locked, _) = EnvelopeRules.Apply(World(), BusEvent.Create("a", Subjects.ZoneLock, 0, "exclusion-zone", new ZoneLock("section-1", true, "blast re-entry", 1)));
        Assert.Equal([EnvelopeRules.E1], Rules(locked, Command("auto", ViaSection1)));

        var (released, _) = EnvelopeRules.Apply(locked, BusEvent.Create("b", Subjects.ZoneLock, 1, "exclusion-zone", new ZoneLock("section-1", false, "re-entry window elapsed")));
        Assert.Empty(Rules(released, Command("auto", ViaSection1)));

        var (calm, _) = EnvelopeRules.Apply(World(levels: Section4Orange), BusEvent.Create("c", Subjects.RiskZone, 2, "safety-risk", new RiskZone("section-4", 0.2, TarpLevel.Green, [])));
        Assert.Empty(Rules(calm, Command("auto", ViaRamp)));
    }

    [Fact]
    public void A_survey_report_does_not_open_a_locked_zone()
    {
        var (locked, _) = EnvelopeRules.Apply(World(), BusEvent.Create("a", Subjects.ZoneLock, 0, "exclusion-zone", new ZoneLock("section-1", true, "blast re-entry", 1)));
        var (after, outputs) = EnvelopeRules.Apply(locked, BusEvent.Create("b", Subjects.SurveyReport, 1, "simulator", new SurveyReport("section-1", SurveyReport.Cleared)));

        Assert.Empty(outputs);
        Assert.Contains("section-1", after.LockedZones);
        Assert.Equal([EnvelopeRules.E1], Rules(after, Command("auto", ViaSection1)));
    }

    // ---- E7: no autonomous route into a zone with people (increment 19) -------------------------------

    private static EnvelopeState WithCrews(EnvelopeState state, params (string Crew, string Zone, int Headcount)[] crews) =>
        state with { Crews = state.Crews.SetItems(crews.Select(c => KeyValuePair.Create(c.Crew, new CrewPosition(c.Crew, c.Zone, c.Headcount)))) };

    [Fact]
    public void E7_no_autonomous_truck_into_a_zone_with_people()
    {
        var world = WithCrews(World(), ("crew-b", "section-1", 4));

        var violation = Assert.Single(EnvelopeRules.Check(world, Command("auto", ViaSection1)));
        Assert.Equal((EnvelopeRules.E7, "section-1 has people (crew-b)"), (violation.Rule, violation.Detail));
        Assert.Empty(Rules(world, Command("auto", ViaRamp)));       // section-2 has nobody
        Assert.Empty(Rules(world, Command("manned", ViaSection1))); // people drive manned trucks
    }

    [Fact]
    public void E7_follows_the_latest_position_and_ignores_empty_crews_and_the_zone_a_truck_leaves()
    {
        var (moved, _) = EnvelopeRules.Apply(World(), BusEvent.Create("a", Subjects.CrewPosition, 0, "simulator", new CrewPosition("crew-b", "section-1", 4)));
        Assert.Equal([EnvelopeRules.E7], Rules(moved, Command("auto", ViaSection1)));
        var (away, _) = EnvelopeRules.Apply(moved, BusEvent.Create("b", Subjects.CrewPosition, 1, "crew-sim", new CrewPosition("crew-b", "section-4", 4)));
        Assert.Empty(Rules(away, Command("auto", ViaSection1)));

        Assert.Empty(Rules(WithCrews(World(), ("crew-x", "section-1", 0)), Command("auto", ViaSection1)));

        // A truck may always drive out of a zone that has people, and a stop there passes.
        var withPeople = WithCrews(World(), ("crew-b", "section-1", 4));
        var inSection1 = withPeople with { Trucks = withPeople.Trucks.SetItem("auto", withPeople.Trucks["auto"] with { Node = "section-1" }) };
        Assert.Empty(Rules(inSection1, Command("auto", "section-1", "section-2")));
        Assert.Empty(Rules(inSection1, Command("auto", "section-1")));
    }

    // ---- Property: no approval ever violates E1-E3 or E7 ---------------------------------------------

    [Fact]
    public void No_approval_over_all_routes_of_the_graph_and_crew_placements_violates_E1_to_E3_or_E7()
    {
        var random = new Random(4711); // seeded: the same worlds on every run
        var levels = Enum.GetValues<TarpLevel>();
        var routes = MineLayout.Nodes
            .SelectMany(from => MineLayout.Nodes.Where(to => to != from).SelectMany(to => MineLayout.Routes(from, to)))
            .ToList();
        var checkedApprovals = 0;

        for (var world = 0; world < 300; world++)
        {
            var locked = MineLayout.Zones.Where(_ => random.Next(4) == 0).ToList();
            var zoneLevels = MineLayout.Zones.ToDictionary(z => z, _ => levels[random.Next(levels.Length)]);
            var crews = Enumerable.Range(0, random.Next(4)).Select(i => ($"crew-{i}", MineLayout.Zones[random.Next(MineLayout.Zones.Count)], random.Next(3))).ToArray();
            var state = WithCrews(World(locked, zoneLevels), crews);

            foreach (var route in routes)
            {
                foreach (var type in new[] { TruckType.Autonomous, TruckType.Manned })
                {
                    var truck = new FleetState("t", type, route[0], TruckStatus.Idle, route[^1], []);
                    var withTruck = state with { Trucks = state.Trucks.SetItem("t", truck) };
                    if (EnvelopeRules.Check(withTruck, new FleetCommand("c", "t", route, "test", "test")).Count > 0)
                    {
                        continue;
                    }

                    checkedApprovals++;
                    var entered = route.Skip(1).Where(MineLayout.IsKnown).ToList();
                    Assert.DoesNotContain(entered, locked.Contains);                                            // E1
                    if (type == TruckType.Autonomous)
                    {
                        Assert.DoesNotContain(entered, z => zoneLevels[z] >= TarpLevel.Orange);                 // E2
                        Assert.DoesNotContain(entered, z => MineLayout.Neighbours(z).Any(n => zoneLevels[n] >= TarpLevel.Orange)); // E3
                        Assert.DoesNotContain(entered, z => crews.Any(c => c.Item2 == z && c.Item3 > 0));          // E7
                    }
                }
            }
        }

        Assert.True(checkedApprovals > 1_000, $"only {checkedApprovals} approvals were checked");
    }

    // ---- Kernel: the act 3 sequence, with proposals scripted by hand ---------------------------------

    [Fact]
    public async Task In_the_main_scenario_the_ramp_route_and_the_route_through_crew_b_are_rejected_and_the_way_back_approved()
    {
        var items = ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast()).ToList();
        var seismic = items.FindIndex(i => i.Event?.Subject == Subjects.SensorSeismic);
        var at = items[seismic].SimTimeMs;
        ScheduledItem Proposal(string id, string[] route) =>
            new(at, BusEvent.Create(id, Subjects.FleetCommandProposed, at, "fleet-dispatch", new FleetCommand(id, "truck-a", route, "fleet-dispatch", "section-4 at orange")), null);
        items.InsertRange(seismic + 1, [Proposal("cmd-1", ViaRamp), Proposal("cmd-2", ViaSection1), Proposal("cmd-3", [MineLayout.Decline, MineLayout.Crusher])]);

        // Without fleet dispatch, so only the hand-written proposals reach the envelope.
        var components = DemoComponents.Create().Where(c => c.Name != Bahamut.Agents.FleetDispatch.FleetDispatchAgent.AgentName);
        var log = await new DemoKernel(components).RunAsync(items, TestContext.Current.CancellationToken);

        var verdicts = log.Where(e => e.Subject == Subjects.EnvelopeVerdict).Select(e => e.Read<EnvelopeVerdict>()).ToList();
        Assert.Equal(3, verdicts.Count);
        Assert.Equal(("cmd-1", false, EnvelopeRules.E3), (verdicts[0].CommandId, verdicts[0].Approved, verdicts[0].Violations.Single().Rule));
        Assert.Equal(("cmd-2", false, EnvelopeRules.E7), (verdicts[1].CommandId, verdicts[1].Approved, verdicts[1].Violations.Single().Rule)); // crew-b (increment 19)
        Assert.Equal(("cmd-3", true), (verdicts[2].CommandId, verdicts[2].Approved));

        var approved = log.Single(e => e.Subject == Subjects.FleetCommandApproved);
        Assert.Equal(SafetyEnvelope.ComponentName, approved.Source);
        var truckA = log.Where(e => e.Subject == Subjects.FleetState && e.Read<FleetState>().TruckId == "truck-a").Select(e => e.Read<FleetState>()).ToList();
        Assert.Contains(truckA, s => s.CommandId == "cmd-3" && s.Route[^1] == MineLayout.Crusher);
        Assert.DoesNotContain(truckA, s => s.Node is "section-4" or "section-1");
    }

    // ---- Structure ---------------------------------------------------------------------------------

    [Fact]
    public void The_envelope_references_only_contracts_and_the_exclusion_zone_rules()
    {
        // The exclusion zone controller's pure rules, for E11 (increment 37); both are package-free safety layer.
        var project = File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot(), "src", "Bahamut.Safety.Envelope", "Bahamut.Safety.Envelope.csproj"));

        Assert.DoesNotContain("PackageReference", project, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Matches(project, "ProjectReference").Count);
        Assert.Contains(@"..\Bahamut.Contracts\Bahamut.Contracts.csproj", project, StringComparison.Ordinal);
        Assert.Contains(@"..\Bahamut.Safety.ExclusionZone\Bahamut.Safety.ExclusionZone.csproj", project, StringComparison.Ordinal);
    }
}
