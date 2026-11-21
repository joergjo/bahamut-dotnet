using Bahamut.Agents.SafetyRisk;
using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Demo.Kernel;
using Bahamut.Safety.ExclusionZone;
using Bahamut.Scenario;

namespace Bahamut.Tests;

public class ExclusionZoneTests
{
    private static readonly long Window = ExclusionZoneRules.ReentryWindow;
    private int sequence;

    private BusEvent World<T>(string subject, string time, T payload) =>
        BusEvent.Create($"sim-{++sequence:D4}", subject, SimClock.Parse(time), ScenarioCompiler.Source, payload);

    private BusEvent Blast(string time, string zone = "section-3") => World(Subjects.BlastFired, time, new BlastFired(zone));

    private BusEvent Seismic(string time, double magnitude, string zone = "section-4") => World(Subjects.SensorSeismic, time, new SeismicEvent(zone, magnitude));

    private BusEvent Crew(string time) => World(Subjects.CrewPosition, time, new CrewPosition("crew-b", "section-1", 4));

    private static List<SafetyOutput> Run(params BusEvent[] events)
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

    private static ZoneLock Lock(SafetyOutput output)
    {
        Assert.Equal(Subjects.ZoneLock, output.Subject);
        return Assert.IsType<ZoneLock>(output.Payload);
    }

    // ---- X1: blast locks the zone, released only after the re-entry window -----------------------

    [Fact]
    public void X1_blast_locks_only_the_blast_zone_for_the_reentry_window()
    {
        var output = Assert.Single(Run(Blast("T+00:00")));

        Assert.Equal(new ZoneLock("section-3", true, "blast re-entry", Window), Lock(output));
        Assert.Equal(SimClock.Minutes(30), Window);
    }

    [Fact]
    public void X1_lock_is_released_with_the_first_world_event_at_or_after_the_window()
    {
        var outputs = Run(Blast("T+00:00"), Crew("T+29:59"), Crew("T+45:00"), Crew("T+50:00"));

        Assert.Equal(2, outputs.Count);
        Assert.Equal(new ZoneLock("section-3", false, ExclusionZoneRules.ReentryWindowElapsed), Lock(outputs[1]));
    }

    [Fact]
    public void X1_release_happens_exactly_at_the_end_of_the_window()
    {
        var outputs = Run(Blast("T+00:00"), Crew("T+30:00"));

        Assert.False(Lock(outputs[^1]).Locked);
    }

    [Fact]
    public void X1_a_new_blast_extends_the_lock_instead_of_releasing_it()
    {
        var outputs = Run(Blast("T+00:00"), Blast("T+20:00"), Crew("T+35:00"), Blast("T+50:00"), Crew("T+79:00"), Crew("T+80:00"));

        Assert.Equal(
            [
                new ZoneLock("section-3", true, "blast re-entry", SimClock.Parse("T+30:00")),
                new ZoneLock("section-3", true, "blast re-entry", SimClock.Parse("T+50:00")),
                new ZoneLock("section-3", true, "blast re-entry", SimClock.Parse("T+80:00")),
                new ZoneLock("section-3", false, ExclusionZoneRules.ReentryWindowElapsed),
            ],
            outputs.Select(Lock));
    }

    [Fact]
    public void X1_never_releases_early_over_a_long_seeded_event_sequence()
    {
        // Seeded, so the sequence is the same on every run.
        var random = new Random(4711);
        var zones = MineLayout.Zones;
        var state = ExclusionZoneState.Initial;
        var lockedAt = new Dictionary<string, long>();
        var now = 0L;

        for (var i = 0; i < 2_000; i++)
        {
            now += random.Next(0, 6) * 60_000L;
            var zone = zones[random.Next(zones.Count)];
            var evt = random.Next(4) == 0
                ? BusEvent.Create($"e{i}", Subjects.BlastFired, now, "simulator", new BlastFired(zone))
                : BusEvent.Create($"e{i}", Subjects.CrewPosition, now, "simulator", new CrewPosition("crew-x", zone, 1));

            (state, var outputs) = ExclusionZoneRules.Apply(state, evt);
            foreach (var zoneLock in outputs.Select(o => o.Payload).OfType<ZoneLock>())
            {
                if (zoneLock.Locked)
                {
                    lockedAt[zoneLock.Zone] = now;
                }
                else
                {
                    Assert.True(lockedAt.Remove(zoneLock.Zone, out var since), $"{zoneLock.Zone} released without a lock");
                    Assert.True(now - since >= Window, $"{zoneLock.Zone} released after {now - since} ms");
                }
            }
        }

        Assert.Equal(lockedAt.Keys.Order(StringComparer.Ordinal), state.LockedUntil.Keys);
    }

    // ---- X2: seismic magnitude >= 1.5 halts autonomous vehicles immediately ----------------------

    [Theory]
    [InlineData(1.4, false)]
    [InlineData(1.5, true)]
    [InlineData(1.8, true)]
    [InlineData(2.6, true)]
    public void X2_halt_from_magnitude_1_5(double magnitude, bool halts)
    {
        var outputs = Run(Seismic("T+12:00", magnitude, "section-2"));

        if (halts)
        {
            var output = Assert.Single(outputs);
            Assert.Equal(Subjects.FleetHalt, output.Subject);
            var halt = Assert.IsType<FleetHalt>(output.Payload);
            Assert.Equal("section-2", halt.Zone);
            Assert.Contains(FormattableString.Invariant($"M{magnitude:0.0}"), halt.Reason, StringComparison.Ordinal);
        }
        else
        {
            Assert.Empty(outputs);
        }
    }

    [Fact]
    public async Task X2_halt_is_stamped_with_the_time_of_the_seismic_event()
    {
        var controller = new ExclusionZoneController();
        var seismic = Seismic("T+12:00", 1.8);

        var halt = Assert.Single(await controller.HandleAsync(seismic, TestContext.Current.CancellationToken));

        Assert.Equal(seismic.SimTimeMs, halt.SimTimeMs);
        Assert.Equal("exclusion-zone-0001", halt.Id);
        Assert.Equal(ExclusionZoneController.ComponentName, halt.Source);
    }

    // ---- X6: people and an autonomous truck in one zone (increment 19) --------------------------------

    private BusEvent People(string time, string zone, int headcount = 4, string crew = "crew-b") =>
        World(Subjects.CrewPosition, time, new CrewPosition(crew, zone, headcount));

    private BusEvent Truck(string time, string node, TruckType type = TruckType.Autonomous, string id = "truck-a") =>
        World(Subjects.FleetState, time, new FleetState(id, type, node, TruckStatus.EnRoute, "section-2", []));

    private static FleetHalt Halt(SafetyOutput output)
    {
        Assert.Equal(Subjects.FleetHalt, output.Subject);
        return Assert.IsType<FleetHalt>(output.Payload);
    }

    [Fact]
    public void X6_people_and_an_autonomous_truck_in_one_zone_halt_autonomous_vehicles_there_once()
    {
        var outputs = Run(People("T+00:00", "section-1"), Truck("T+01:00", "decline"), Truck("T+02:00", "section-1"), Truck("T+03:00", "section-1"));

        var halt = Halt(Assert.Single(outputs));
        Assert.Equal(("section-1", "people and an autonomous truck in section-1"), (halt.Zone, halt.Reason));

        // Either order: people walking into a zone where an autonomous truck stands halt it too.
        Assert.Equal("section-2", Halt(Assert.Single(Run(Truck("T+00:00", "section-2"), People("T+01:00", "section-2")))).Zone);
    }

    [Fact]
    public void X6_manned_trucks_and_empty_crews_do_not_halt()
    {
        Assert.Empty(Run(People("T+00:00", "section-1"), Truck("T+01:00", "section-1", TruckType.Manned)));
        Assert.Empty(Run(People("T+00:00", "section-1", headcount: 0), Truck("T+01:00", "section-1")));
    }

    [Fact]
    public void X6_the_halt_is_lifted_when_the_people_have_left_unless_another_cause_holds_it()
    {
        var outputs = Run(People("T+00:00", "section-1"), Truck("T+01:00", "section-1"), People("T+05:00", "section-2"));

        Assert.Equal([Subjects.FleetHalt, Subjects.FleetHaltLifted], outputs.Select(o => o.Subject));
        var lifted = Assert.IsType<FleetHaltLifted>(outputs[1].Payload);
        Assert.Equal(("section-1", "no people in section-1 any more"), (lifted.Zone, lifted.Reason));

        // A seismic halt in the same zone still holds after the people left (X5 lifts only when every cause has cleared).
        var both = Run(Seismic("T+00:00", 1.8, "section-1"), People("T+00:00", "section-1"), Truck("T+01:00", "section-1"), People("T+05:00", "section-2"));
        Assert.DoesNotContain(both, o => o.Subject == Subjects.FleetHaltLifted);
    }

    // ---- A survey report is no release (increment 18g) ----------------------------------------------

    [Fact]
    public void A_survey_report_that_clears_the_zone_does_not_lift_the_lock()
    {
        var outputs = Run(
            Blast("T+00:00"),
            World(Subjects.SurveyReport, "T+20:00", new SurveyReport("section-3", SurveyReport.Cleared)),
            Crew("T+29:59"));

        Assert.Single(outputs); // the blast's lock, nothing else: the report released nothing

        // The lock ends by its own rule, at the end of the re-entry window.
        var released = Run(Blast("T+00:00"), World(Subjects.SurveyReport, "T+20:00", new SurveyReport("section-3", SurveyReport.Cleared)), Crew("T+30:00"));
        Assert.False(Lock(released[^1]).Locked);
        Assert.Equal(ExclusionZoneRules.ReentryWindowElapsed, Lock(released[^1]).Reason);
    }

    // ---- X3: only sensor and blast data, never agent output --------------------------------------

    [Fact]
    public void X3_agent_output_and_control_commands_change_nothing_not_even_the_clock()
    {
        var blast = Blast("T+00:00");
        var (locked, _) = ExclusionZoneRules.Apply(ExclusionZoneState.Initial, blast);
        var late = SimClock.Parse("T+45:00");
        BusEvent[] ignored =
        [
            BusEvent.Create("safety-risk-0001", Subjects.RiskZone, late, "safety-risk", new RiskZone("section-3", 0.0, TarpLevel.Green, [])),
            BusEvent.Create("safety-risk-0002", Subjects.RiskRecommendation, late, "safety-risk", new { zone = "section-3" }),
            BusEvent.Create("dispatch-0001", Subjects.FleetCommandProposed, late, "fleet-dispatch", new { zone = "section-3" }),
            BusEvent.Create("sim-ctl", Subjects.Control, late, "simulator", new ControlCommand("noop")),
            BusEvent.Create("ctl-kill", Subjects.KillSwitch(ExclusionZoneController.ComponentName), late, "presenter", new ControlCommand("kill")),
            BusEvent.Create("human-1", Subjects.HumanDecision, late, "inbox", new { approved = true }),
        ];

        foreach (var evt in ignored)
        {
            var (state, outputs) = ExclusionZoneRules.Apply(locked, evt);
            Assert.Empty(outputs);
            Assert.Same(locked, state);
        }
    }

    [Fact]
    public async Task X3_controller_output_is_the_same_with_and_without_agents_running()
    {
        // With the clock (decision 0013): the lock and the halt are lifted on its ticks, with or without anything else running.
        var items = ScenarioCompiler.Schedule(BuiltInScenarios.SeismicAfterBlast());

        var alone = await new DemoKernel([new ExclusionZoneController()]).RunAsync(items, TestContext.Current.CancellationToken);
        var withAgents = await new DemoKernel(DemoComponents.Create()).RunAsync(items, TestContext.Current.CancellationToken);

        static IEnumerable<string> Mine(IEnumerable<BusEvent> log) =>
            log.Where(e => e.Source == ExclusionZoneController.ComponentName).Select(e => $"{e.Id}|{e.Subject}|{e.SimTimeMs}|{e.Payload.GetRawText()}");

        Assert.NotEmpty(Mine(alone));
        Assert.Equal(Mine(alone), Mine(withAgents));
    }

    [Fact]
    public void X3_the_controller_cannot_reference_agents_or_llm_code()
    {
        var project = File.ReadAllText(Path.Combine(TestPaths.RepositoryRoot(), "src", "Bahamut.Safety.ExclusionZone", "Bahamut.Safety.ExclusionZone.csproj"));

        Assert.DoesNotContain("PackageReference", project, StringComparison.Ordinal);
        Assert.Contains(@"..\Bahamut.Contracts\Bahamut.Contracts.csproj", project, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(project, "ProjectReference"));
    }

    // ---- Kernel and host -------------------------------------------------------------------------

    [Fact]
    public async Task Lock_and_halt_precede_agent_output_at_the_same_simulated_time()
    {
        var log = await new DemoKernel(DemoComponents.Create())
            .RunAsync(ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast()), TestContext.Current.CancellationToken);

        var safety = log.Where(e => e.Source == ExclusionZoneController.ComponentName).ToList();
        Assert.Equal([Subjects.ZoneLock, Subjects.FleetHalt, Subjects.ZoneLock], safety.Select(e => e.Subject)); // without the clock, section-3 opens with act 6's switch at T+30:30

        foreach (var group in log.Select((e, i) => (Event: e, Index: i)).GroupBy(x => x.Event.SimTimeMs))
        {
            var lastSafety = group.Where(x => x.Event.Source == ExclusionZoneController.ComponentName).Select(x => x.Index).DefaultIfEmpty(-1).Max();
            var firstAgent = group.Where(x => x.Event.Source == SafetyRiskAgent.AgentName).Select(x => x.Index).DefaultIfEmpty(int.MaxValue).Min();
            Assert.True(lastSafety < firstAgent, $"at {SimClock.Format(group.Key)} agent output precedes the safety layer");
        }
    }

    [Fact]
    public async Task Host_publishes_the_lock_on_the_bus()
    {
        await using var bus = new InMemoryEventBus();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        var run = new ComponentHost(new ExclusionZoneController(), bus, TextWriter.Null).RunAsync(cts.Token);
        while (bus.SubscriberCount == 0)
        {
            await Task.Delay(10, cts.Token);
        }

        var observed = bus.SubscribeAsync(Subjects.ZoneLock, cts.Token).GetAsyncEnumerator(cts.Token);
        await bus.PublishAsync(Blast("T+00:00"), cts.Token);

        Assert.True(await observed.MoveNextAsync());
        Assert.Equal(new ZoneLock("section-3", true, "blast re-entry", Window), observed.Current.Read<ZoneLock>());

        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        await observed.DisposeAsync();
    }
}
