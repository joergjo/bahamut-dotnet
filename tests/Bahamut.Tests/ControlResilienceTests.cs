using System.Collections.Immutable;
using Bahamut.Agents.FleetDispatch;
using Bahamut.Contracts;
using Bahamut.Demo.Kernel;
using Bahamut.Safety.Envelope;
using Bahamut.Safety.ExclusionZone;
using Bahamut.Scenario;

namespace Bahamut.Tests;

/// <summary>Increment 9 (act 5): cloud disconnect, dispatch kill switch and fallback to manual dispatch.</summary>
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

    // ---- Scenario steps ----------------------------------------------------------------------------

    [Fact]
    public void Kill_and_resume_steps_go_to_the_agents_kill_switch_and_cloud_steps_to_control()
    {
        var items = ScenarioCompiler.Compile(new ScenarioDefinition
        {
            Scenario = "control",
            Start = "T+00:00",
            Steps =
            [
                new() { At = "T+01:00", Action = "cloud.disconnect" },
                new() { At = "T+02:00", Action = "kill", Target = Dispatch },
                new() { At = "T+03:00", Action = "resume", Target = Dispatch },
                new() { At = "T+04:00", Action = "cloud.reconnect" },
            ],
        });

        Assert.Equal(
            [Subjects.Control, Subjects.KillSwitch(Dispatch), Subjects.KillSwitch(Dispatch), Subjects.Control],
            items.Select(i => i.Event!.Subject));
        Assert.Equal(
            ["cloud.disconnect", "kill", "resume", "cloud.reconnect"],
            items.Select(i => i.Event!.Read<ControlCommand>().Action));
        Assert.Equal(Dispatch, items[1].Event!.Read<ControlCommand>().Target);
    }

    [Theory]
    [InlineData("kill", null, "missing 'target'")]
    [InlineData("resume", " ", "missing 'target'")]
    [InlineData("reboot", null, "unknown action 'reboot'")]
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
    public void Main_scenario_engages_the_dispatch_kill_switch_after_the_act_5_pause()
    {
        var items = MainScenario();
        var pause = items.FindLastIndex(i => i.IsPause);
        var kill = items[pause + 1].Event!;

        Assert.Equal(SimClock.Parse("T+20:30"), items[pause].SimTimeMs);
        Assert.Equal(Subjects.KillSwitch(Dispatch), kill.Subject);
        Assert.Equal(ControlCommand.Kill, kill.Read<ControlCommand>().Action);
        Assert.Equal(pause + 2, items.Count);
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

    // ---- Cloud link ----------------------------------------------------------------------------------

    [Fact]
    public async Task Cloud_link_reports_changes_only()
    {
        var link = new CloudLinkSimulator();
        var ct = TestContext.Current.CancellationToken;
        async Task<IReadOnlyList<BusEvent>> Send(string action) =>
            await link.HandleAsync(Event(Subjects.Control, "T+01:00", "presenter", new ControlCommand(action)), ct);

        Assert.True(link.Connected);
        Assert.Empty(await Send(ControlCommand.CloudReconnect));

        var lost = Assert.Single(await Send(ControlCommand.CloudDisconnect));
        Assert.Equal(Subjects.CloudStatus, lost.Subject);
        Assert.Equal(CloudLinkSimulator.ComponentName, lost.Source);
        Assert.False(lost.Read<CloudStatus>().Connected);
        Assert.Empty(await Send(ControlCommand.CloudDisconnect));
        Assert.Empty(await link.HandleAsync(KillSwitch(Dispatch, ControlCommand.Kill, "T+01:00"), ct));

        var back = Assert.Single(await Send(ControlCommand.CloudReconnect));
        Assert.True(back.Read<CloudStatus>().Connected);
        Assert.Equal("cloud-link-0002", back.Id);
    }

    [Fact]
    public async Task No_component_depends_on_the_cloud_link()
    {
        // Baseline: the main scenario. Variant: the cloud drops before the blast and comes back during act 2.
        var baseline = await Run(MainScenario());

        var items = MainScenario();
        var blast = items.FindIndex(i => i.Event?.Subject == Subjects.BlastFired);
        items.Insert(blast, Item(Event(Subjects.Control, "T+00:00", "presenter", new ControlCommand(ControlCommand.CloudDisconnect))));
        var seismic = items.FindIndex(i => i.Event?.Subject == Subjects.SensorSeismic);
        items.Insert(seismic, Item(Event(Subjects.Control, "T+12:00", "presenter", new ControlCommand(ControlCommand.CloudReconnect))));
        var variant = await Run(items);

        static List<string> WithoutCloud(IEnumerable<BusEvent> log) =>
        [
            .. log.Where(e => e.Subject is not (Subjects.Control or Subjects.CloudStatus))
                .Select(e => EventLog.ToJsonLines([e])),
        ];

        Assert.Equal(WithoutCloud(baseline), WithoutCloud(variant));
        Assert.Equal(3, variant.Count(e => e.Subject == Subjects.CloudStatus));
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

        // Time passes: manual trucks stay where they are, the manned truck drives on.
        await fleet.HandleAsync(Event(Subjects.BlastFired, "T+30:00", "simulator", new BlastFired("section-3")), ct);
        Assert.Equal(MineLayout.Crusher, fleet.Trucks["auto-run"].Node);
        Assert.Equal("section-1", fleet.Trucks["manned"].Node);
    }

    [Fact]
    public async Task A_truck_in_manual_dispatch_ignores_dispatch_even_after_resume_but_obeys_a_person()
    {
        var ct = TestContext.Current.CancellationToken;
        var fleet = await FleetWithEveryStatus(ct);
        await fleet.HandleAsync(KillSwitch(Dispatch, ControlCommand.Kill, "T+01:00"), ct);

        Assert.Empty(await fleet.HandleAsync(KillSwitch(Dispatch, ControlCommand.Resume, "T+02:00"), ct));
        Assert.Empty(await fleet.HandleAsync(Event(Subjects.FleetCommandApproved, "T+02:00", SafetyEnvelope.ComponentName,
            Approved("auto-idle", Dispatch, "section-2", "section-1")), ct));
        Assert.Equal(TruckStatus.ManualDispatch, fleet.Trucks["auto-idle"].Status);

        var moved = Assert.Single(await fleet.HandleAsync(Event(Subjects.FleetCommandApproved, "T+02:00", SafetyEnvelope.ComponentName,
            Approved("auto-idle", "control-room", "section-2", "section-1")), ct)).Read<FleetState>();
        Assert.Equal(TruckStatus.EnRoute, moved.Status);
        Assert.Equal("cmd-control-room", moved.CommandId);
    }

    // ---- Act 5 in the kernel ----------------------------------------------------------------------------

    [Fact]
    public async Task Main_scenario_ends_with_truck_a_in_manual_dispatch_and_dispatch_silent()
    {
        var log = await Run(MainScenario());
        var kill = log.Single(e => e.Subject == Subjects.KillSwitch(Dispatch));
        var after = log.SkipWhile(e => e != kill).Skip(1).ToList();

        var truck = Assert.Single(after).Read<FleetState>();
        Assert.Equal(("truck-a", TruckStatus.ManualDispatch, "section-1"), (truck.TruckId, truck.Status, truck.Node));
        Assert.False(log.Single(e => e.Subject == Subjects.CloudStatus).Read<CloudStatus>().Connected);
    }

    /// <summary>
    /// After the kill switch: a seismic event and a blast later in act 5, plus a dispatch proposal still in
    /// flight when the switch was pulled (live, rationale latency makes that possible).
    /// </summary>
    private List<ScheduledItem> Act5WithAftershocks(bool kill)
    {
        var items = MainScenario();
        if (!kill)
        {
            items.RemoveAll(i => i.Event?.Subject == Subjects.KillSwitch(Dispatch));
        }

        var late = new FleetCommand("fleet-dispatch-cmd-late", "truck-a", ["section-1", "section-2"], Dispatch, "in flight");
        items.Add(Item(Event(Subjects.FleetCommandProposed, "T+20:30", Dispatch, late)));
        items.Add(Item(Event(Subjects.BlastFired, "T+21:00", "presenter", new BlastFired("section-2"))));
        items.Add(Item(Event(Subjects.SensorSeismic, "T+21:30", "presenter", new SeismicEvent("section-1", 1.6))));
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

        // The halt still stops truck-a, which waits for manual dispatch in section-1.
        var last = killed.Last(e => e.Subject == Subjects.FleetState).Read<FleetState>();
        Assert.Equal(("truck-a", TruckStatus.Halted), (last.TruckId, last.Status));
    }

    private static ScheduledItem Item(BusEvent evt) => new(evt.SimTimeMs, evt, null);
}
