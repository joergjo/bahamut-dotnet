using System.Collections.Immutable;
using Bahamut.Agents.FleetDispatch;
using Bahamut.Contracts;
using Bahamut.Demo.Kernel;
using Bahamut.Safety.Envelope;
using Bahamut.Safety.ExclusionZone;
using Bahamut.Scenario;

namespace Bahamut.Tests;

/// <summary>Increment 9 (act 5): dispatch kill switch and fallback to manual dispatch.</summary>
public class ControlResilienceTests
{
    private static readonly string Dispatch = FleetDispatchAgent.AgentName;

    private int sequence;

    private BusEvent Event<T>(string subject, string time, string source, T payload) =>
        BusEvent.Create($"e-{++sequence:D4}", subject, SimClock.Parse(time), source, payload);

    private BusEvent KillSwitch(string agent, string action, string time) =>
        Event(Subjects.KillSwitch(agent), time, "presenter", new ControlCommand(action, agent));

    private static Task<IReadOnlyList<BusEvent>> Run(IReadOnlyList<ScheduledItem> items) =>
        new DemoKernel(DemoComponents.Create()).RunAsync(items, TestContext.Current.CancellationToken);

    private static List<ScheduledItem> MainScenario() => [.. ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast())];

    /// <summary>The main scenario with its clock ticks (decision 0013), as the golden log and a live run play it.</summary>
    private static List<ScheduledItem> MainSchedule() => [.. ScenarioCompiler.Schedule(BuiltInScenarios.SeismicAfterBlast())];

    /// <summary>Inserts <paramref name="item"/> after every item at or before its time, so the schedule stays in time order.</summary>
    private static void Insert(List<ScheduledItem> items, ScheduledItem item)
    {
        var at = items.FindIndex(i => i.SimTimeMs > item.SimTimeMs);
        items.Insert(at < 0 ? items.Count : at, item);
    }

    // ---- Scenario steps ----------------------------------------------------------------------------

    [Fact]
    public void Kill_and_resume_steps_go_to_the_agents_kill_switch()
    {
        var items = ScenarioCompiler.Compile(new ScenarioDefinition
        {
            Scenario = "control",
            Start = "T+00:00",
            Steps =
            [
                new() { At = "T+02:00", Action = "kill", Target = Dispatch },
                new() { At = "T+03:00", Action = "resume", Target = Dispatch },
            ],
        });

        Assert.Equal(
            [Subjects.KillSwitch(Dispatch), Subjects.KillSwitch(Dispatch)],
            items.Select(i => i.Event!.Subject));
        Assert.Equal(
            ["kill", "resume"],
            items.Select(i => i.Event!.Read<ControlCommand>().Action));
        Assert.All(items, i => Assert.Equal(Dispatch, i.Event!.Read<ControlCommand>().Target));
    }

    [Theory]
    [InlineData("kill", null, "missing 'target'")]
    [InlineData("resume", " ", "missing 'target'")]
    [InlineData("reboot", null, "unknown action 'reboot'")]
    [InlineData("cloud.disconnect", null, "unknown action 'cloud.disconnect'")] // the cloud link is gone (increment 18a)
    public void Control_steps_are_validated(string action, string? target, string message)
    {
        var scenario = new ScenarioDefinition
        {
            Scenario = "bad",
            Steps = [new() { At = "T+01:00", Action = action, Target = target }],
        };

        var ex = Assert.Throws<InvalidOperationException>(() => ScenarioCompiler.Compile(scenario));
        Assert.Contains(message, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Main_scenario_switches_dispatch_off_after_the_act_5_pause_and_on_after_the_act_6_pause()
    {
        var items = MainScenario();
        var pauses = items.Select((item, index) => (item, index)).Where(p => p.item.IsPause).Select(p => p.index).ToList();
        var (act5, act6) = (pauses[^2], pauses[^1]);

        Assert.Equal((SimClock.Parse("T+20:30"), SimClock.Parse("T+30:30")), (items[act5].SimTimeMs, items[act6].SimTimeMs));
        Assert.Equal((Subjects.KillSwitch(Dispatch), ControlCommand.Kill), (items[act5 + 1].Event!.Subject, items[act5 + 1].Event!.Read<ControlCommand>().Action));
        Assert.Equal((Subjects.KillSwitch(Dispatch), ControlCommand.Resume), (items[act6 + 1].Event!.Subject, items[act6 + 1].Event!.Read<ControlCommand>().Action));
        Assert.Equal(act6 + 2, items.Count);
    }

    [Fact]
    public void Kill_switch_subjects_name_their_agent()
    {
        Assert.True(Subjects.IsKillSwitch(Subjects.KillSwitch(Dispatch), out var agent));
        Assert.Equal(Dispatch, agent);
        Assert.False(Subjects.IsKillSwitch(Subjects.Control, out _));
        Assert.False(Subjects.IsKillSwitch(Subjects.KillSwitchPrefix, out _));
        Assert.Equal(FleetSimulator.Dispatcher, FleetDispatchAgent.AgentName);
    }

    // ---- Envelope: E6 --------------------------------------------------------------------------------

    private static EnvelopeState EnvelopeWorld() =>
        EnvelopeState.Initial with
        {
            RiskFeedSeen = true,
            Trucks = ImmutableSortedDictionary.CreateRange(StringComparer.Ordinal, new Dictionary<string, FleetState>
            {
                ["auto"] = new("auto", TruckType.Autonomous, MineLayout.Decline, TruckStatus.EnRoute, "section-2", []),
            }),
        };

    private static FleetCommand Proposal(string proposedBy) =>
        new($"{proposedBy}-cmd", "auto", [MineLayout.Decline, "section-1", "section-2"], proposedBy, "test");

    [Fact]
    public void E6_rejects_every_proposal_of_a_switched_off_agent_until_it_resumes()
    {
        var state = EnvelopeWorld();
        Assert.Empty(EnvelopeRules.Check(state, Proposal(Dispatch)));

        (state, var outputs) = EnvelopeRules.Apply(state, KillSwitch(Dispatch, ControlCommand.Kill, "T+20:30"));
        Assert.Empty(outputs);
        Assert.Contains(Dispatch, state.SwitchedOff);

        (_, outputs) = EnvelopeRules.Apply(state, Event(Subjects.FleetCommandProposed, "T+20:30", Dispatch, Proposal(Dispatch)));
        var verdict = Assert.IsType<EnvelopeVerdict>(Assert.Single(outputs).Payload);
        Assert.False(verdict.Approved);
        Assert.Equal(EnvelopeRules.E6, Assert.Single(verdict.Violations).Rule);

        // Other proposers are judged as before; even a valid stop command of the switched-off agent is rejected.
        Assert.Empty(EnvelopeRules.Check(state, Proposal("control-room")));
        Assert.Equal([EnvelopeRules.E6], EnvelopeRules.Check(state, Proposal(Dispatch) with { Route = [MineLayout.Decline] }).Select(v => v.Rule));

        // Killing another agent does not touch dispatch; resume lifts E6.
        var other = EnvelopeRules.Apply(EnvelopeWorld(), KillSwitch("maintenance", ControlCommand.Kill, "T+20:30")).State;
        Assert.Empty(EnvelopeRules.Check(other, Proposal(Dispatch)));
        (state, _) = EnvelopeRules.Apply(state, KillSwitch(Dispatch, ControlCommand.Resume, "T+21:00"));
        Assert.Empty(EnvelopeRules.Check(state, Proposal(Dispatch)));
    }

    [Fact]
    public void E6_does_not_hide_the_other_rules_for_other_agents()
    {
        var state = EnvelopeRules.Apply(EnvelopeWorld(), KillSwitch(Dispatch, ControlCommand.Kill, "T+20:30")).State;
        state = state with { LockedZones = state.LockedZones.Add("section-1") };

        Assert.Equal([EnvelopeRules.E1], EnvelopeRules.Check(state, Proposal("control-room")).Select(v => v.Rule));
    }

    // ---- Fleet: fallback to manual dispatch ------------------------------------------------------------

    private static FleetCommand Approved(string truck, string proposedBy, params string[] route) =>
        new($"cmd-{proposedBy}", truck, route, proposedBy, "test");

    /// <summary>Trucks: autonomous en route and idle, autonomous halted in section-3, manned en route.</summary>
    private async Task<FleetSimulator> FleetWithEveryStatus(CancellationToken ct)
    {
        var fleet = new FleetSimulator();
        var definition = new ScenarioDefinition
        {
            Scenario = "fleet",
            Start = "T+00:00",
            Trucks =
            [
                new() { Id = "auto-run", Type = "autonomous", Start = MineLayout.Crusher, LoadingPoint = "section-4" },
                new() { Id = "auto-idle", Type = "autonomous", Start = "section-2", LoadingPoint = "section-2" },
                new() { Id = "auto-halt", Type = "autonomous", Start = "section-3", LoadingPoint = "section-3" },
                new() { Id = "manned", Type = "manned", Start = MineLayout.Crusher, LoadingPoint = "section-1" },
            ],
        };
        foreach (var item in ScenarioCompiler.Compile(definition))
        {
            await fleet.HandleAsync(item.Event!, ct);
        }

        await fleet.HandleAsync(Event(Subjects.FleetHalt, "T+00:00", ExclusionZoneController.ComponentName, new FleetHalt("section-3", "test")), ct);
        Assert.Equal(TruckStatus.Halted, fleet.Trucks["auto-halt"].Status);
        return fleet;
    }

    [Fact]
    public async Task Killing_dispatch_stops_autonomous_trucks_for_manual_dispatch()
    {
        var ct = TestContext.Current.CancellationToken;
        var fleet = await FleetWithEveryStatus(ct);

        Assert.Empty(await fleet.HandleAsync(KillSwitch("maintenance", ControlCommand.Kill, "T+01:00"), ct));

        var stopped = (await fleet.HandleAsync(KillSwitch(Dispatch, ControlCommand.Kill, "T+01:00"), ct)).Select(e => e.Read<FleetState>()).ToList();
        Assert.Equal(["auto-idle", "auto-run"], stopped.Select(s => s.TruckId));
        Assert.All(stopped, s =>
        {
            Assert.Equal(TruckStatus.ManualDispatch, s.Status);
            Assert.Empty(s.Route);
        });

        Assert.Equal(TruckStatus.Halted, fleet.Trucks["auto-halt"].Status);
        Assert.Equal(TruckStatus.EnRoute, fleet.Trucks["manned"].Status);

        // Time passes: manual trucks stay where they are, the manned truck works its haul cycle (increment 26a): in section-1 at
        // T+20:00, loaded by T+24:00, back at the decline by T+29:00.
        await fleet.HandleAsync(Event(Subjects.BlastFired, "T+30:00", "simulator", new BlastFired("section-3")), ct);
        Assert.Equal(MineLayout.Crusher, fleet.Trucks["auto-run"].Node);
        Assert.Equal((MineLayout.Decline, true), (fleet.Trucks["manned"].Node, fleet.Trucks["manned"].Loaded));
    }

    [Fact]
    public async Task A_truck_in_manual_dispatch_ignores_dispatch_but_obeys_a_person()
    {
        var ct = TestContext.Current.CancellationToken;
        var fleet = await FleetWithEveryStatus(ct);
        await fleet.HandleAsync(KillSwitch(Dispatch, ControlCommand.Kill, "T+01:00"), ct);

        Assert.Empty(await fleet.HandleAsync(Event(Subjects.FleetCommandApproved, "T+02:00", SafetyEnvelope.ComponentName,
            Approved("auto-idle", Dispatch, "section-2", "section-1")), ct));
        Assert.Equal(TruckStatus.ManualDispatch, fleet.Trucks["auto-idle"].Status);

        var moved = Assert.Single(await fleet.HandleAsync(Event(Subjects.FleetCommandApproved, "T+02:00", SafetyEnvelope.ComponentName,
            Approved("auto-idle", "control-room", "section-2", "section-1")), ct)).Read<FleetState>();
        Assert.Equal(TruckStatus.EnRoute, moved.Status);
        Assert.Equal("cmd-control-room", moved.CommandId);
    }

    [Fact]
    public async Task Switching_dispatch_back_on_hands_back_the_trucks_people_hold_unless_a_person_dispatched_them()
    {
        // Increment 37: the person who switches Fleet Dispatch on gives it back the trucks it gave up; a truck a person has
        // dispatched by hand since stays with people. A halted truck is handed back too and waits for its halt to end.
        var ct = TestContext.Current.CancellationToken;
        var fleet = await FleetWithEveryStatus(ct);
        await fleet.HandleAsync(KillSwitch(Dispatch, ControlCommand.Kill, "T+01:00"), ct);
        await fleet.HandleAsync(Event(Subjects.FleetCommandApproved, "T+02:00", SafetyEnvelope.ComponentName,
            Approved("auto-idle", FleetCommand.Controller, "section-2", "section-1")), ct);

        var back = (await fleet.HandleAsync(KillSwitch(Dispatch, ControlCommand.Resume, "T+03:00"), ct)).Select(e => e.Read<FleetState>()).ToList();

        Assert.Equal([("auto-run", TruckStatus.Idle)], back.Select(s => (s.TruckId, s.Status)));
        Assert.Equal(TruckStatus.Halted, fleet.Trucks["auto-halt"].Status);

        // Dispatch's commands move auto-run again; the truck a person sent stays with people.
        Assert.Single(await fleet.HandleAsync(Event(Subjects.FleetCommandApproved, "T+03:00", SafetyEnvelope.ComponentName,
            Approved("auto-run", Dispatch, MineLayout.Crusher, MineLayout.Decline)), ct));
        Assert.Empty(await fleet.HandleAsync(Event(Subjects.FleetCommandApproved, "T+03:00", SafetyEnvelope.ComponentName,
            Approved("auto-idle", Dispatch, "section-1", "section-2")), ct));

        // A second "on" changes nothing: dispatch was not off.
        Assert.Empty(await fleet.HandleAsync(KillSwitch(Dispatch, ControlCommand.Resume, "T+04:00"), ct));
    }

    // ---- Act 5 in the kernel ----------------------------------------------------------------------------

    [Fact]
    public async Task After_act_5_both_autonomous_trucks_wait_in_manual_dispatch_and_dispatch_is_silent_until_act_6()
    {
        var log = await Run(MainSchedule());
        var kill = log.Single(e => e.Subject == Subjects.KillSwitch(Dispatch) && e.Read<ControlCommand>().SwitchesOff);
        var resume = log.Single(e => e.Subject == Subjects.KillSwitch(Dispatch) && !e.Read<ControlCommand>().SwitchesOff);
        var after = log.SkipWhile(e => e != kill).Skip(1).TakeWhile(e => e != resume).ToList();

        // Right after the kill only the autonomous trucks report (manual dispatch: truck-a at the decline where act 3 stopped
        // it, increment 19; truck-c at the crusher where act 5 stopped it); then only the safety layer's releases follow, and the
        // manned truck-b working its haul cycle (increment 26a).
        Assert.Equal(
            [("truck-a", TruckStatus.ManualDispatch, MineLayout.Decline), ("truck-c", TruckStatus.ManualDispatch, MineLayout.Crusher)],
            after.Take(2).Select(e => e.Read<FleetState>()).Select(t => (t.TruckId, t.Status, t.Node)));
        Assert.All(
            after.Skip(2).Where(e => e.Subject != Subjects.FleetState || e.Read<FleetState>().Type != TruckType.Manned),
            e => Assert.Contains(e.Source, new[] { ExclusionZoneController.ComponentName, "safety-risk" })); // section-4 back to yellow at T+27:00 (increment 37)

        // Act 6: switched back on, dispatch gets both trucks back and sends them to work (increment 37).
        var handedBack = log.SkipWhile(e => e != resume).Skip(1).Take(2).Select(e => e.Read<FleetState>());
        Assert.Equal([("truck-a", TruckStatus.Idle), ("truck-c", TruckStatus.Idle)], handedBack.Select(t => (t.TruckId, t.Status)));
    }

    /// <summary>
    /// After the kill switch: a seismic event and a blast later in act 5, plus a dispatch proposal still in
    /// flight when the switch was pulled (live, rationale latency makes that possible).
    /// </summary>
    private List<ScheduledItem> Act5WithAftershocks(bool kill)
    {
        var items = MainSchedule().Where(i => i.SimTimeMs < TestScenarios.Act6).ToList(); // act 5 only: nobody switches dispatch back on
        if (!kill)
        {
            items.RemoveAll(i => i.Event?.Subject == Subjects.KillSwitch(Dispatch));
        }

        var late = new FleetCommand("fleet-dispatch-cmd-late", "truck-a", [MineLayout.Decline, MineLayout.Crusher], Dispatch, "in flight");
        Insert(items, Item(Event(Subjects.FleetCommandProposed, "T+20:30", Dispatch, late)));
        Insert(items, Item(Event(Subjects.BlastFired, "T+21:00", "presenter", new BlastFired("section-2"))));
        Insert(items, Item(Event(Subjects.SensorSeismic, "T+21:30", "presenter", new SeismicEvent("section-1", 1.6))));
        return items;
    }

    [Fact]
    public async Task After_the_kill_switch_no_dispatch_proposal_is_approved_and_the_safety_layer_works_unchanged()
    {
        var killed = await Run(Act5WithAftershocks(kill: true));
        var running = await Run(Act5WithAftershocks(kill: false));
        var killAt = killed.ToList().FindIndex(e => e.Subject == Subjects.KillSwitch(Dispatch));

        // No approval of a dispatch proposal after the kill switch; the in-flight one is rejected by E6.
        Assert.DoesNotContain(killed.Skip(killAt), e => e.Subject == Subjects.FleetCommandApproved && e.Read<FleetCommand>().ProposedBy == Dispatch);
        Assert.DoesNotContain(killed.Skip(killAt), e => e.Id.StartsWith(Dispatch, StringComparison.Ordinal));
        var verdict = killed.Single(e => e.Subject == Subjects.EnvelopeVerdict && e.Read<EnvelopeVerdict>().CommandId == "fleet-dispatch-cmd-late").Read<EnvelopeVerdict>();
        Assert.Equal(EnvelopeRules.E6, Assert.Single(verdict.Violations).Rule);

        // Without the kill switch the same proposal is approved, so E6 made the difference.
        Assert.Contains(running, e => e.Subject == Subjects.FleetCommandApproved && e.Read<FleetCommand>().Id == "fleet-dispatch-cmd-late");

        // The exclusion zone controller does exactly the same with and without the kill switch.
        static List<string> Exclusion(IEnumerable<BusEvent> log) =>
            [.. log.Where(e => e.Source == ExclusionZoneController.ComponentName).Select(e => EventLog.ToJsonLines([e]))];
        Assert.Equal(Exclusion(running), Exclusion(killed));
        Assert.Contains(killed, e => e.Subject == Subjects.ZoneLock && e.Read<ZoneLock>().Zone == "section-2");
        Assert.Contains(killed, e => e.Subject == Subjects.FleetHalt && e.Read<FleetHalt>().Zone == "section-1");

        // truck-a stays where the kill switch found it, waiting for a person at the decline.
        var truckA = killed.Where(e => e.Subject == Subjects.FleetState).Select(e => e.Read<FleetState>()).Last(s => s.TruckId == "truck-a");
        Assert.Equal((TruckStatus.ManualDispatch, MineLayout.Decline), (truckA.Status, truckA.Node));
    }

    private static ScheduledItem Item(BusEvent evt) => new(evt.SimTimeMs, evt, null);
}
