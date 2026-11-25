using System.Text.Json;
using Bahamut.Contracts;
using Bahamut.Demo.Kernel;
using Bahamut.Presentation;
using Bahamut.Safety.ExclusionZone;
using Bahamut.Scenario;

namespace Bahamut.Tests;

/// <summary>
/// Increment 22: the success measures from the event stream (<see cref="KpiMeter"/>), the radio baseline (<see cref="RadioBaseline"/>,
/// <see cref="RadioPeople"/>) and the control room's KPI strip (<see cref="KpiStrip"/>, <see cref="KpiTiles"/>). All demo values.
/// </summary>
public class KpiTests
{
    private const string Seismic = BuiltInScenarios.SeismicAfterBlastName;
    private const string Methane = BuiltInScenarios.MethaneSection2Name;

    private static List<BusEvent> Golden(string scenario) =>
        [.. File.ReadAllLines(Path.Combine(TestPaths.RepositoryRoot(), "tests", "golden", $"{scenario}.jsonl"))
            .Select(line => JsonSerializer.Deserialize<BusEvent>(line, BahamutJson.Options)!)];

    private static long End(string scenario) => RadioBaseline.End(BuiltInScenarios.ByName(scenario));

    private static BusEvent Event(string id, string subject, string time, string source, object payload) =>
        BusEvent.Create(id, subject, SimClock.Parse(time), source, payload);

    /// <summary>What the people on the radio did.</summary>
    private static string[] RadioCalls(IEnumerable<BusEvent> log) =>
        [.. log.Where(e => e.Id.StartsWith(RadioPeople.ComponentName + "-", StringComparison.Ordinal))
            .Select(e => $"{e.SimTime} | {EventText.ShortSubject(e.Subject)} | {EventText.Describe(e)}")];

    // ---- Pinned against the golden logs ----------------------------------------------------------------

    [Fact]
    public void Main_scenario_with_agents_measures_as_pinned()
    {
        var kpis = KpiMeter.Measure(Golden(Seismic), End(Seismic));

        Assert.Equal(SimClock.Parse("T+1:30:00"), kpis.UntilSimTimeMs); // the last clock tick: the script ends at T+30:30 (act 6), an hour after
        // Loads dumped at the crusher (increment 26a): truck-b at T+41:00 and T+1:27:00, truck-d at T+47:00, which Fleet Dispatch advised to
        // load in section-2 when the blast locked section-3 (increment 26b), and truck-a at T+1:08:00, the first autonomous load (act 6,
        // increment 37). truck-c dumps from T+1:29:00, too late for the run.
        Assert.Equal(4, kpis.Trips);
        Assert.Equal(4 * 95 / 60.0, kpis.TruckHours, 6); // 4 trucks x 95 min
        Assert.Equal(240 / (4 * 95 / 60.0), kpis.TonnesPerTruckHour, 6);
        // Increment 32: only driving to work counts. truck-a drives from T-05:00 until it stops at the decline at T+12:00 (17 min);
        // truck-c waits at the crusher. The kill switch at T+20:30 hands two idle trucks to people and costs nothing. Act 6 hands
        // them back at T+30:30, and both work until the end (59.5 min each, increment 37).
        Assert.Equal(190 - 136, kpis.StoppedMinutes, 6);
        Assert.Equal(136.0 / 190, kpis.AutonomousUtilization, 6);
        Assert.Equal(18, kpis.ExposureMinutes, 6); // crew-a (6) in halted section-4 from T+12:00 until the withdrawal at T+15:00
        Assert.Equal(120, kpis.FanDowntimeMinutes); // the window Maintenance booked for the shift change; the rejected repair changes nothing (increment 23)
    }

    [Fact]
    public void Methane_scenario_with_agents_measures_as_pinned()
    {
        var kpis = KpiMeter.Measure(Golden(Methane), End(Methane));

        Assert.Equal(SimClock.Parse("T+1:27:00"), kpis.UntilSimTimeMs); // the script ends with the proximity alert at T+27:00 (increment 25)
        // Increment 26a: loads dumped at the crusher. truck-b at T+41:00 and T+1:27:00; truck-a, re-planned to section-4, at T+1:04:00;
        // truck-d, advised to section-4 when section-2 turned orange (increment 26b), at T+46:00.
        Assert.Equal(4, kpis.Trips);
        Assert.Equal(3 * 92 / 60.0, kpis.TruckHours, 6);
        // truck-a works all the time (driving, loading in section-4 from T+35:00, hauling, dumping, driving back) except while a
        // proximity alert halts it on the ramp, T+27:00 to T+32:00 (increment 25).
        Assert.Equal(5, kpis.StoppedMinutes, 6);
        Assert.Equal(87.0 / 92, kpis.AutonomousUtilization, 6);
        Assert.Equal(0, kpis.ExposureMinutes, 6); // crew-c left at T+08:00, before the lock at T+10:00
        // fan-2a's window was booked for the shift change (increment 23), but the envelope withdrew the booking when section-2 was
        // locked at T+10:00 (increment 34); nobody approves the window in the show, so the fan is expected to fail: 4 h unplanned.
        Assert.Equal(240, kpis.FanDowntimeMinutes);
    }

    [Theory]
    [InlineData(Seismic)]
    [InlineData(Methane)]
    public async Task The_kernel_run_measures_like_its_golden_log(string scenario)
    {
        var events = await new DemoKernel(DemoComponents.Create())
            .RunAsync(ScenarioCompiler.Schedule(BuiltInScenarios.ByName(scenario)), TestContext.Current.CancellationToken);

        Assert.Equal(KpiMeter.Measure(Golden(scenario), End(scenario)), KpiMeter.Measure(events, End(scenario)));
    }

    // ---- Radio baseline --------------------------------------------------------------------------------

    [Fact]
    public void Main_scenario_radio_baseline_measures_and_acts_as_pinned()
    {
        var log = RadioBaseline.LogOf(Seismic);
        var kpis = KpiMeter.Measure(log, End(Seismic));

        // Increment 33: the people geofence halts truck-a on the ramp at T+15:00 (crew-a is in section-4 ahead), before the
        // controller's radio stop is due at T+17:00; the halt is lifted when crew-a has left. Increment 26b: the controller stops the
        // manned truck-d, on its way to section-3, at the crusher 5 minutes after the blast lock. Increment 36: 10 minutes after the
        // lock the controller sends it to the nearest open loading point, section-1. Nobody re-plans an autonomous truck by radio, so
        // act 6 has no counterpart here.
        Assert.Equal(
        [
            "T+00:05:00 | fleet.cmd.approved | radio-cmd-0001: truck-d via crusher (by controller)",
            "T+00:10:00 | fleet.cmd.approved | radio-cmd-0002: truck-d via crusher > decline > section-1 (by controller)",
            "T+00:22:00 | human.command | shift-boss (Sipho Ndlovu) EVACUATE section-4: radio: section-4 is closed, everybody out",
        ], RadioCalls(log));
        Assert.Contains(log, e => e.Subject == Subjects.FleetHalt && e.Read<FleetHalt>() is { TruckId: "truck-a", Zone: "section-5-ramp" } && e.SimTime == "T+00:15:00");
        Assert.Contains(log, e => e.Subject == Subjects.FleetHaltLifted && e.Read<FleetHaltLifted>() is { TruckId: "truck-a" } && e.SimTime == "T+00:22:00");
        // truck-b at T+41:00 and T+1:27:00, truck-d at T+56:00, nine minutes after its load with agents (T+47:00; increment 36).
        // truck-a stopped on the ramp before section-4, truck-c parked: no autonomous load, unlike act 6 with agents (increment 37).
        Assert.Equal(3, kpis.Trips);
        Assert.Equal(1, RadioBaseline.At(Seismic, SimClock.Parse("T+56:00")).Trips);
        Assert.Equal(2, RadioBaseline.At(Seismic, SimClock.Parse("T+56:01")).Trips);
        // Increment 32: truck-a drives to work until the halt of section-4 at T+12:00 (17 min, as with agents); from then on it
        // heads for a closed zone, and from T+15:00 it stands on the ramp. truck-c never leaves the crusher.
        Assert.Equal(190 - 17, kpis.StoppedMinutes, 6);
        Assert.Equal(17.0 / 190, kpis.AutonomousUtilization, 6);
        Assert.Equal(60, kpis.ExposureMinutes, 6); // crew-a (6) in halted section-4 from T+12:00 until the radio call at T+22:00
        Assert.Equal(240, kpis.FanDowntimeMinutes); // nobody books the fan by radio: it is expected to fail (increment 23)
    }

    [Fact]
    public void Methane_radio_baseline_measures_and_acts_as_pinned()
    {
        var log = RadioBaseline.LogOf(Methane);
        var kpis = KpiMeter.Measure(log, End(Methane));

        // Increment 33: section-2 opened again at T+14:00, so no radio call is made. truck-a reaches the ramp at T+15:00 with
        // crew-c still in section-2 ahead, and the people geofence halts it there (before, it drove in among them at T+18:00).
        // Nobody calls crew-c out and nobody re-plans the truck: it waits on the ramp and loads nothing. truck-b works its haul
        // cycle as with agents (increment 26a).
        Assert.Empty(RadioCalls(log));
        Assert.Contains(log, e => e.Subject == Subjects.FleetHalt && e.Read<FleetHalt>() is { TruckId: "truck-a", Zone: "section-5-ramp" } && e.SimTime == "T+00:15:00");
        Assert.DoesNotContain(log, e => e.Subject == Subjects.FleetState && e.Read<FleetState>() is { TruckId: "truck-a", Node: "section-2" });
        Assert.Equal(3, kpis.Trips); // truck-b at T+41:00 and T+1:27:00; truck-d, which loads in section-2 once the lock is lifted, at T+47:00
        // truck-a drives to work T-05:00 to T+10:00 and T+14:00 to T+15:00 (16 min): section-2 is locked in between.
        // Increment 25: the proximity alert at T+27:00 halts it again where it stands; that halt changes nothing.
        Assert.Equal(92 - 16, kpis.StoppedMinutes, 6);
        Assert.Equal(16.0 / 92, kpis.AutonomousUtilization, 6);
        Assert.Equal(12, kpis.ExposureMinutes, 6); // crew-c (3) in locked section-2, T+10:00 to T+14:00
    }

    [Theory]
    [InlineData(Seismic)]
    [InlineData(Methane)]
    public async Task The_baseline_plays_under_the_kernels_rules(string scenario)
    {
        var definition = BuiltInScenarios.ByName(scenario);
        var kernel = await new DemoKernel(RadioBaseline.Components()).RunAsync(RadioBaseline.Schedule(definition), TestContext.Current.CancellationToken);

        Assert.Equal(EventLog.ToJsonLines(kernel), EventLog.ToJsonLines(RadioBaseline.Run(definition)));
        Assert.Equal(EventLog.ToJsonLines(RadioBaseline.Run(definition)), EventLog.ToJsonLines(RadioBaseline.Run(definition)));
    }

    [Theory]
    [InlineData(Seismic)]
    [InlineData(Methane)]
    public void The_baseline_keeps_only_the_worlds_steps_and_ends_with_the_demo_run(string scenario)
    {
        var definition = BuiltInScenarios.ByName(scenario);
        var schedule = RadioBaseline.Schedule(definition);
        var world = ScenarioCompiler.Compile(definition).Where(i => i is { IsPause: false, Actor: StepActor.World }).Select(i => i.Event!.Id).ToList();

        Assert.Equal(world, schedule.Where(i => !ClockTicks.IsTick(i)).Select(i => i.Event!.Id));
        Assert.DoesNotContain(schedule, i => i.Event?.Subject == Subjects.HumanDecision || Subjects.IsKillSwitch(i.Event?.Subject ?? "", out _));
        Assert.Equal(ScenarioCompiler.Schedule(definition)[^1].SimTimeMs, schedule[^1].SimTimeMs);
        Assert.DoesNotContain(RadioBaseline.Components(), c => c.Name is "safety-envelope" or "safety-risk" or "fleet-dispatch" or "maintenance" or "shift-planning");
    }

    [Fact]
    public async Task Radio_delays_decide_the_baselines_exposure()
    {
        // With a 3-minute withdrawal the radio is as fast as the scripted approval: the same exposure as with agents.
        var definition = BuiltInScenarios.SeismicAfterBlast();
        IReadOnlyList<Contracts.Messaging.IEventComponent> components =
            [.. RadioBaseline.Components().Where(c => c is not RadioPeople), new RadioPeople(withdrawalDelay: SimClock.Minutes(3))];
        var log = await new DemoKernel(components).RunAsync(RadioBaseline.Schedule(definition), TestContext.Current.CancellationToken);

        Assert.Equal(18, KpiMeter.Measure(log, End(Seismic)).ExposureMinutes, 6);
        Assert.Equal(SimClock.Minutes(5), new RadioPeople().DispatchDelay);
        Assert.Equal(SimClock.Minutes(10), new RadioPeople().WithdrawalDelay);
        Assert.Equal(SimClock.Minutes(10), new RadioPeople().RedispatchDelay);
    }

    [Fact]
    public async Task Radio_people_react_only_to_the_exclusion_zone_controller_and_only_while_the_zone_is_closed()
    {
        var radio = new RadioPeople();
        var ct = TestContext.Current.CancellationToken;
        async Task<IReadOnlyList<BusEvent>> Feed(BusEvent evt) => await radio.HandleAsync(evt, ct);
        BusEvent Beat(string time) => Heartbeat.At(Heartbeat.SafetyLayer, SimClock.Parse(time));

        await Feed(Event("sim-0001", Subjects.CrewPosition, "T+00:00", ScenarioRun.Source, new CrewPosition("crew-a", "section-4", 6)));
        await Feed(Event("x-0001", Subjects.FleetHalt, "T+01:00", "safety-risk", new FleetHalt("section-4", "not the safety layer")));
        Assert.Empty(await Feed(Beat("T+20:00")));

        await Feed(Event("exclusion-zone-0001", Subjects.FleetHalt, "T+01:00", ExclusionZoneController.ComponentName, new FleetHalt("section-4", "seismic")));
        Assert.Empty(await Feed(Beat("T+10:00"))); // not due yet
        var calls = await Feed(Beat("T+11:00"));
        var call = Assert.Single(calls);
        Assert.Equal(ScenarioRun.Source, call.Source);
        Assert.NotNull(HumanCommand.FromPerson(call)); // a person's command, the crew simulator obeys it
        Assert.Equal(SimClock.Parse("T+11:00"), call.SimTimeMs);

        await Feed(Event("exclusion-zone-0002", Subjects.ZoneLock, "T+12:00", ExclusionZoneController.ComponentName, new ZoneLock("section-4", Locked: true, "stop-work")));
        await Feed(Event("exclusion-zone-0003", Subjects.ZoneLock, "T+13:00", ExclusionZoneController.ComponentName, new ZoneLock("section-4", Locked: false, "resumed")));
        await Feed(Event("exclusion-zone-0004", Subjects.FleetHaltLifted, "T+13:00", ExclusionZoneController.ComponentName, new FleetHaltLifted("section-4", "clear")));
        Assert.Empty(await Feed(Beat("T+30:00"))); // the lock at T+12:00 came while the zone was closed; open again when anything was due
    }

    // ---- Meter -----------------------------------------------------------------------------------------

    [Fact]
    public void A_load_is_a_load_dumped_at_the_crusher_and_loading_and_dumping_are_work()
    {
        var meter = new KpiMeter();
        FleetState Truck(string node, TruckStatus status, bool loaded = false) =>
            new("truck-a", TruckType.Autonomous, node, status, "section-1", status == TruckStatus.EnRoute ? ["section-1", "decline", "crusher"] : [], Loaded: loaded);

        meter.Add(Event("sim-0001", Subjects.FleetState, "T+00:00", ScenarioRun.Source, Truck("section-1", TruckStatus.Idle))); // no task yet
        meter.Add(Event("fleet-sim-0001", Subjects.FleetState, "T+10:00", "fleet-sim", Truck("section-1", TruckStatus.Loading)));
        meter.Add(Event("fleet-sim-0002", Subjects.FleetState, "T+14:00", "fleet-sim", Truck("section-1", TruckStatus.EnRoute, loaded: true)));
        meter.Add(Event("fleet-sim-0003", Subjects.FleetState, "T+20:00", "fleet-sim", Truck("crusher", TruckStatus.Dumping, loaded: true)));
        Assert.Equal(0, meter.At(SimClock.Parse("T+20:00")).Trips); // arriving loaded is no load yet
        meter.Add(Event("fleet-sim-0004", Subjects.FleetState, "T+22:00", "fleet-sim", Truck("crusher", TruckStatus.Idle)));
        meter.Add(Event("fleet-sim-0005", Subjects.FleetState, "T+25:00", "fleet-sim", Truck("crusher", TruckStatus.Halted)));

        var kpis = meter.At(SimClock.Parse("T+30:00"));
        Assert.Equal(1, kpis.Trips);
        Assert.Equal(0.5, kpis.TruckHours, 6);
        Assert.Equal(120, kpis.TonnesPerTruckHour, 6);
        Assert.Equal(18, kpis.StoppedMinutes, 6); // idle T+00:00 to T+10:00 and T+22:00 to T+25:00, halted T+25:00 to T+30:00
        Assert.Equal(12.0 / 30, kpis.AutonomousUtilization, 6); // loading, hauling and dumping count as work
        Assert.Equal(SimClock.Parse("T+25:00"), meter.LatestSimTimeMs);
        Assert.Equal(25.0 / 60, meter.At(0).TruckHours, 6); // never before the latest event (T+25:00)
    }

    [Fact]
    public void Exposure_counts_people_in_zones_the_exclusion_zone_controller_closed()
    {
        var meter = new KpiMeter();
        meter.Add(Event("sim-0001", Subjects.CrewPosition, "T+00:00", ScenarioRun.Source, new CrewPosition("crew-a", "section-4", 6)));
        meter.Add(Event("x-0001", Subjects.ZoneLock, "T+01:00", "safety-risk", new ZoneLock("section-4", Locked: true, "not the safety layer")));
        meter.Add(Event("exclusion-zone-0001", Subjects.ZoneLock, "T+02:00", ExclusionZoneController.ComponentName, new ZoneLock("section-4", Locked: true, "stop-work")));
        meter.Add(Event("crew-sim-0001", Subjects.CrewPosition, "T+05:00", "crew-sim", new CrewPosition("crew-a", "section-1", 6)));
        meter.Add(Event("exclusion-zone-0002", Subjects.FleetHalt, "T+06:00", ExclusionZoneController.ComponentName, new FleetHalt("section-1", "people and a truck")));
        meter.Add(Event("exclusion-zone-0003", Subjects.FleetHaltLifted, "T+07:00", ExclusionZoneController.ComponentName, new FleetHaltLifted("section-1", "clear")));

        Assert.Equal((6 * 3) + (6 * 1), meter.At(SimClock.Parse("T+30:00")).ExposureMinutes, 6);
    }

    [Fact]
    public void Autonomy_counts_only_driving_to_work_in_both_runs()
    {
        // Increment 32: idle with no task, a radio stop, a closed zone ahead and a kill switch on an idle truck all count as
        // stopped; only driving towards an open zone counts as autonomy.
        FleetState Truck(string node, TruckStatus status, params string[] route) => new("truck-a", TruckType.Autonomous, node, status, "section-4", route);
        BusEvent State(string id, string time, FleetState state) => Event(id, Subjects.FleetState, time, "fleet-sim", state);
        string[] toSection4 = ["crusher", "decline", "section-5-ramp", "section-4"];

        var meter = new KpiMeter();
        meter.Add(State("fleet-sim-0001", "T+00:00", Truck("crusher", TruckStatus.EnRoute, toSection4))); // driving to work
        meter.Add(Event("x-0001", Subjects.FleetHalt, "T+05:00", "safety-risk", new FleetHalt("section-4", "not the safety layer")));
        meter.Add(Event("exclusion-zone-0001", Subjects.FleetHalt, "T+10:00", ExclusionZoneController.ComponentName, new FleetHalt("section-4", "seismic")));
        meter.Add(State("fleet-sim-0002", "T+12:00", Truck("decline", TruckStatus.EnRoute, toSection4))); // still heading for the halted zone
        meter.Add(State("fleet-sim-0003", "T+15:00", Truck("section-5-ramp", TruckStatus.Idle))); // the radio's one-node stop
        meter.Add(State("fleet-sim-0004", "T+20:00", Truck("section-5-ramp", TruckStatus.ManualDispatch))); // a kill switch on an idle truck
        meter.Add(Event("exclusion-zone-0002", Subjects.FleetHaltLifted, "T+25:00", ExclusionZoneController.ComponentName, new FleetHaltLifted("section-4", "clear")));
        meter.Add(State("fleet-sim-0005", "T+30:00", Truck("section-5-ramp", TruckStatus.EnRoute, "section-5-ramp", "section-4"))); // dispatched by hand

        var kpis = meter.At(SimClock.Parse("T+40:00"));
        Assert.Equal(20, kpis.StoppedMinutes, 6); // T+10:00 to T+30:00
        Assert.Equal(0.5, kpis.AutonomousUtilization, 6);

        // A truck that has passed the closed zone's node is not heading for it any more.
        var leaving = new KpiMeter();
        leaving.Add(Event("exclusion-zone-0001", Subjects.ZoneLock, "T+00:00", ExclusionZoneController.ComponentName, new ZoneLock("decline", Locked: true, "test")));
        leaving.Add(State("fleet-sim-0001", "T+00:00", Truck("decline", TruckStatus.EnRoute, toSection4)));
        Assert.Equal(1, leaving.At(SimClock.Parse("T+10:00")).AutonomousUtilization, 6);
    }

    [Fact]
    public void Fan_downtime_compares_planned_windows_with_an_expected_failure()
    {
        MaintenanceWindow Window(string id, string from, string to, DecisionType type = DecisionType.HumanDecision, string? supersedes = null) =>
            new(id, "maintenance", "0.3.0", "fan-4b", "section-4", "fitter", SimClock.Parse(from), SimClock.Parse(to), false, "vibration", type, [], "hash", supersedes);
        KpiMeter Meter() => new();

        // A fan nobody plans for fails ten hours after its first rising reading and is out for four hours.
        var meter = Meter();
        Assert.Equal(0, meter.At(SimClock.Parse("T+00:00")).FanDowntimeMinutes);
        meter.Add(Event("sim-0001", Subjects.SensorVentVibration, "T+00:00", ScenarioRun.Source, new VentVibration("fan-4b", "section-4", "rising")));
        Assert.Equal(240, meter.At(SimClock.Parse("T+01:00")).FanDowntimeMinutes);

        // A window the envelope booked for Maintenance before the failure counts its two hours instead, whenever it lies.
        var booking = Window("maint-a", "T+08:00:00", "T+10:00:00", DecisionType.Autonomous);
        meter.Add(Event("maintenance-0001", Subjects.MaintenanceWindowProposed, "T+00:00", "maintenance", booking));
        Assert.Equal(240, meter.At(SimClock.Parse("T+01:00")).FanDowntimeMinutes); // proposed is not booked
        meter.Add(Event("maintenance-0002", Subjects.MaintenanceWindowBooked, "T+00:00", "maintenance", booking)); // not from the envelope
        Assert.Equal(240, meter.At(SimClock.Parse("T+01:00")).FanDowntimeMinutes);
        meter.Add(Event("safety-envelope-0001", Subjects.MaintenanceWindowBooked, "T+00:00", "safety-envelope", booking));
        Assert.Equal(120, meter.At(SimClock.Parse("T+01:00")).FanDowntimeMinutes);

        // A rejected repair leaves the booking; an approved one replaces it.
        var repair = Window("maint-b", "T+15:00", "T+02:15:00", supersedes: "maint-a");
        meter.Add(Event("maintenance-0003", Subjects.MaintenanceWindowProposed, "T+15:00", "maintenance", repair));
        meter.Add(Event("inbox-0001", Subjects.HumanDecision, "T+16:00", Inbox.Source, new HumanDecision("maint-b", DecisionOutcome.Rejected, Inbox.Role)));
        Assert.Equal(120, meter.At(SimClock.Parse("T+20:00")).FanDowntimeMinutes);

        var approved = Meter();
        approved.Add(Event("sim-0001", Subjects.SensorVentVibration, "T+00:00", ScenarioRun.Source, new VentVibration("fan-4b", "section-4", "rising")));
        approved.Add(Event("safety-envelope-0001", Subjects.MaintenanceWindowBooked, "T+00:00", "safety-envelope", booking));
        approved.Add(Event("maintenance-0003", Subjects.MaintenanceWindowProposed, "T+15:00", "maintenance", repair));
        approved.Add(Event("inbox-0001", Subjects.HumanDecision, "T+16:00", Inbox.Source, new HumanDecision("maint-b", DecisionOutcome.Approved, Inbox.Role)));
        Assert.Equal(120, approved.At(SimClock.Parse("T+20:00")).FanDowntimeMinutes); // the repair's two hours, not four

        // A person cancels the booking: the fan is expected to fail again. An agent's cancel does not count.
        meter.Add(Event("fleet-dispatch-0001", Subjects.HumanCommand, "T+21:00", "fleet-dispatch", new HumanCommand(HumanCommand.CancelBooking, "safety-officer", Item: "maint-a")));
        Assert.Equal(120, meter.At(SimClock.Parse("T+22:00")).FanDowntimeMinutes);
        meter.Add(Event("presenter-panel-0001", Subjects.HumanCommand, "T+22:00", "presenter-panel", new HumanCommand(HumanCommand.CancelBooking, "safety-officer", Item: "maint-a")));
        Assert.Equal(240, meter.At(SimClock.Parse("T+23:00")).FanDowntimeMinutes);

        // The envelope withdraws a booking (increment 34): the fan is expected to fail again. Only the envelope's withdrawal counts.
        var withdrawn = Meter();
        withdrawn.Add(Event("sim-0001", Subjects.SensorVentVibration, "T+00:00", ScenarioRun.Source, new VentVibration("fan-4b", "section-4", "rising")));
        withdrawn.Add(Event("safety-envelope-0001", Subjects.MaintenanceWindowBooked, "T+00:00", "safety-envelope", booking));
        var withdrawal = new MaintenanceWithdrawal("maint-a", "fan-4b", "section-4", booking.StartSimTimeMs, [new RuleViolation("E8", "section-4 is locked")]);
        withdrawn.Add(Event("maintenance-0009", Subjects.MaintenanceWindowWithdrawn, "T+10:00", "maintenance", withdrawal));
        Assert.Equal(120, withdrawn.At(SimClock.Parse("T+11:00")).FanDowntimeMinutes);
        withdrawn.Add(Event("safety-envelope-0002", Subjects.MaintenanceWindowWithdrawn, "T+10:00", "safety-envelope", withdrawal));
        Assert.Equal(240, withdrawn.At(SimClock.Parse("T+11:00")).FanDowntimeMinutes);

        // A window that starts after the failure is too late.
        var late = Meter();
        late.Add(Event("sim-0001", Subjects.SensorVentVibration, "T+00:00", ScenarioRun.Source, new VentVibration("fan-4b", "section-4", "rising")));
        late.Add(Event("safety-envelope-0001", Subjects.MaintenanceWindowBooked, "T+00:00", "safety-envelope", Window("maint-c", "T+16:00:00", "T+18:00:00", DecisionType.Autonomous)));
        Assert.Equal(240, late.At(SimClock.Parse("T+01:00")).FanDowntimeMinutes);
    }

    // ---- Live strip --------------------------------------------------------------------------------

    [Fact]
    public async Task The_strip_measures_the_live_run_and_the_baseline_at_the_same_time()
    {
        var strip = new KpiStrip();
        Assert.Same(KpiSnapshot.Empty, strip.Snapshot);

        // Live, the bus carries ticks, heartbeats and captions too; the strip takes everything up to T+15:00.
        var live = await new DemoKernel(DemoComponents.Create()).RunAsync(
            ScenarioCompiler.Schedule(BuiltInScenarios.SeismicAfterBlast()).Where(i => i.SimTimeMs <= SimClock.Parse("T+15:00")),
            TestContext.Current.CancellationToken);
        strip.Add(Event("caption-0001", Subjects.SimCaption, "T-05:00", ScenarioRun.Source, new SimCaption("Shift start")));
        foreach (var evt in live.Prepend(live[0])) // a duplicate counts once
        {
            strip.Add(evt);
        }

        strip.Add(Heartbeat.At(Heartbeat.SafetyLayer, SimClock.Parse("T+15:00")));
        var snapshot = strip.Snapshot;

        Assert.Equal(Seismic, snapshot.Scenario);
        Assert.Equal(KpiMeter.Measure(live, SimClock.Parse("T+15:00")), snapshot.Live);
        Assert.Equal(RadioBaseline.At(Seismic, SimClock.Parse("T+15:00")), snapshot.Baseline);
        Assert.Equal(18, snapshot.Live!.ExposureMinutes, 6);
        Assert.Equal(18, snapshot.Baseline!.ExposureMinutes, 6); // the radio has not called crew-a out yet: the difference comes later
        Assert.Equal(0, snapshot.Baseline.Trips); // truck-b dumps its first load at T+41:00 (increment 26a): it counts from the next moment, as live at a gate
        Assert.Equal(0, RadioBaseline.At(Seismic, SimClock.Parse("T+41:00")).Trips);
        Assert.Equal(1, RadioBaseline.At(Seismic, SimClock.Parse("T+41:01")).Trips);

        strip.Add(Event("presenter-0001", Subjects.SimStatus, "T+15:00", ScenarioRun.Source, new SimStatus(SimState.Ready)));
        Assert.Same(KpiSnapshot.Empty, strip.Snapshot);
        strip.Add(live[1]); // not a run's start: still nothing
        Assert.Same(KpiSnapshot.Empty, strip.Snapshot);
    }

    [Fact]
    public void A_scenario_of_its_own_has_no_baseline()
    {
        var strip = new KpiStrip();
        strip.Add(Event(ScenarioRun.FirstEventId, Subjects.CrewPosition, "T-05:00", ScenarioRun.Source, new CrewPosition("crew-z", "section-2", 2)));
        strip.Add(Event("sim-0002", Subjects.SensorSeismic, "T+01:00", ScenarioRun.Source, new SeismicEvent("section-2", 0.5)));

        Assert.Null(strip.Snapshot.Scenario);
        Assert.NotNull(strip.Snapshot.Live);
        Assert.Null(strip.Snapshot.Baseline);
        Assert.All(KpiTiles.Of(strip.Snapshot), t => Assert.Null(t.Baseline));
    }

    [Fact]
    public void Built_in_scenarios_are_known_by_their_start()
    {
        foreach (var name in BuiltInScenarios.Names)
        {
            var start = ScenarioCompiler.Compile(BuiltInScenarios.ByName(name), captions: true).TakeWhile(i => i.SimTimeMs == SimClock.Parse("T-05:00")).Where(i => !i.IsPause).Select(i => i.Event!);
            Assert.Equal(name, RadioBaseline.Identify(start));
        }

        Assert.Null(RadioBaseline.Identify([]));
    }

    [Fact]
    public void Tiles_compare_the_run_with_agents_to_the_baseline_in_plain_words()
    {
        var end = End(Seismic);
        var tiles = KpiTiles.Of(new KpiSnapshot(Seismic, KpiMeter.Measure(Golden(Seismic), end), RadioBaseline.At(Seismic, end)));

        Assert.Equal(
        [
            "t / truck-h: 37.9 / 28.4 Better", // four loads against three: truck-a's autonomous load after act 6 (increment 37)
            "Autonomy: 72% / 9% Better",
            "Stopped, truck-min: 54 / 173 Better",
            "Exposure, person-min: 18 / 60 Better",
            "Fan down, min: 120 / 240 Better",
        ], tiles.Select(t => $"{t.Name}: {t.Live} / {t.Baseline} {t.Comparison}"));
        Assert.All(tiles, t => Assert.Contains("Demo values", t.Tooltip, StringComparison.Ordinal));
        Assert.Empty(KpiTiles.Of(KpiSnapshot.Empty));
        Assert.Equal(
            "37.9 t/truck-h (4 loads, 6.33 truck-h) · autonomy 72% · not driving to work 54 truck-min · exposure 18 person-min · fan out of service, booked or expected 120 min",
            KpiMeter.Measure(Golden(Seismic), end).Line());
    }
}
