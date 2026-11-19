using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Demo.Kernel;
using Bahamut.Presentation;
using Bahamut.Safety.ExclusionZone;
using Bahamut.Scenario;

namespace Bahamut.Tests;

/// <summary>Increment 16: lifting halts (rule X5) and a person's dispatch command (fleet simulator, inbox).</summary>
public class DispatchAndHaltTests
{
    private int sequence;

    private BusEvent World<T>(string subject, string time, T payload, string source = ScenarioCompiler.Source) =>
        BusEvent.Create($"e-{++sequence:D4}", subject, SimClock.Parse(time), source, payload);

    private BusEvent Seismic(string time, double magnitude, string zone = "section-4") => World(Subjects.SensorSeismic, time, new SeismicEvent(zone, magnitude));

    private BusEvent Gas(string time, double percent, string zone = "section-4") => World(Subjects.SensorGas, time, new GasReading("gas-4", zone, GasReading.Methane, percent));

    private BusEvent Crew(string time) => World(Subjects.CrewPosition, time, new CrewPosition("crew-b", "section-1", 4));

    private static List<object> Safety(params BusEvent[] events)
    {
        var state = ExclusionZoneState.Initial;
        var outputs = new List<object>();
        foreach (var evt in events)
        {
            (state, var step) = ExclusionZoneRules.Apply(state, evt);
            outputs.AddRange(step.Select(o => o.Payload));
        }

        return outputs;
    }

    private const string QuietReason = "no seismic event of M1.5 or more for 30 min";

    // ---- X5: lifting halts ---------------------------------------------------------------------------

    [Fact]
    public void X5_seismic_halt_is_lifted_with_the_first_world_event_after_30_quiet_minutes()
    {
        var outputs = Safety(Seismic("T+12:00", 1.8), Crew("T+41:59"), Crew("T+42:00"), Crew("T+50:00"));

        Assert.Equal([new FleetHaltLifted("section-4", QuietReason)], outputs.OfType<FleetHaltLifted>());
        Assert.Equal(SimClock.Minutes(30), ExclusionZoneRules.SeismicQuietWindow);
    }

    [Fact]
    public void X5_another_strong_event_restarts_the_quiet_window_a_weak_one_does_not()
    {
        Assert.Empty(Safety(Seismic("T+12:00", 1.8), Seismic("T+30:00", 1.6), Crew("T+59:59")).OfType<FleetHaltLifted>());
        Assert.Single(Safety(Seismic("T+12:00", 1.8), Seismic("T+30:00", 1.2), Crew("T+42:00")).OfType<FleetHaltLifted>());

        // A strong event in the zone exactly when the window ends: halted again, never lifted in between.
        var atTheEnd = Safety(Seismic("T+12:00", 1.8), Seismic("T+42:00", 1.9));
        Assert.Empty(atTheEnd.OfType<FleetHaltLifted>());
        Assert.Equal(2, atTheEnd.OfType<FleetHalt>().Count());
    }

    [Fact]
    public void X5_a_halt_held_by_seismic_and_gas_is_lifted_only_when_both_have_cleared()
    {
        // Gas clears first; the seismic window ends later.
        var gasFirst = Safety(Seismic("T+12:00", 1.8), Gas("T+13:00", 1.4), Gas("T+20:00", 0.2), Crew("T+42:00"));
        Assert.Equal([new FleetHaltLifted("section-4", QuietReason)], gasFirst.OfType<FleetHaltLifted>());

        // The seismic window ends first; gas clears later.
        var seismicFirst = Safety(Seismic("T+12:00", 1.8), Gas("T+13:00", 1.4), Crew("T+42:00"), Gas("T+50:00", 0.3));
        Assert.Equal([new FleetHaltLifted("section-4", "methane 0.3%, below 0.5%")], seismicFirst.OfType<FleetHaltLifted>());
    }

    [Fact]
    public void X5_nothing_is_lifted_in_a_zone_that_was_never_halted()
    {
        Assert.Empty(Safety(Seismic("T+12:00", 1.2), Crew("T+50:00")).OfType<FleetHaltLifted>());
    }

    // ---- Fleet simulator --------------------------------------------------------------------------------

    private static readonly FleetState TruckA = new("truck-a", TruckType.Autonomous, "section-4", TruckStatus.Idle, "section-4", []);

    private BusEvent Initial(FleetState truck) => World(Subjects.FleetState, "T-05:00", truck);

    private BusEvent Command(string id, string proposedBy, params string[] route) =>
        World(Subjects.FleetCommandApproved, "T+20:00", new FleetCommand(id, "truck-a", route, proposedBy, "test"), "safety-envelope");

    private static async Task<FleetState> Run(FleetSimulator fleet, params BusEvent[] events)
    {
        foreach (var evt in events)
        {
            await fleet.HandleAsync(evt, TestContext.Current.CancellationToken);
        }

        return fleet.Trucks["truck-a"];
    }

    [Fact]
    public async Task A_lifted_halt_leaves_the_truck_idle_where_it_stopped_and_dispatch_can_move_it_again()
    {
        var fleet = new FleetSimulator();
        var halted = await Run(fleet, Initial(TruckA), World(Subjects.FleetHalt, "T+12:00", new FleetHalt("section-4", "test"), "exclusion-zone"));
        Assert.Equal(TruckStatus.Halted, halted.Status);

        var lifted = await Run(fleet, World(Subjects.FleetHaltLifted, "T+42:00", new FleetHaltLifted("section-4", "test"), "exclusion-zone"));
        Assert.Equal((TruckStatus.Idle, "section-4"), (lifted.Status, lifted.Node));

        var moving = await Run(fleet, Command("cmd-1", FleetSimulator.Dispatcher, "section-4", "section-3"));
        Assert.Equal((TruckStatus.EnRoute, "cmd-1"), (moving.Status, moving.CommandId));
    }

    [Fact]
    public async Task A_halted_truck_whose_dispatcher_was_killed_returns_to_manual_dispatch_when_the_halt_is_lifted()
    {
        var fleet = new FleetSimulator();
        var truck = await Run(
            fleet,
            Initial(TruckA),
            World(Subjects.FleetHalt, "T+12:00", new FleetHalt("section-4", "test"), "exclusion-zone"),
            World(Subjects.KillSwitch(FleetSimulator.Dispatcher), "T+20:30", new ControlCommand(ControlCommand.Kill), "presenter"),
            World(Subjects.FleetHaltLifted, "T+42:00", new FleetHaltLifted("section-4", "test"), "exclusion-zone"));

        Assert.Equal(TruckStatus.ManualDispatch, truck.Status);
    }

    [Fact]
    public async Task A_person_dispatches_a_manual_truck_and_it_stays_out_of_the_dispatchers_hands()
    {
        var fleet = new FleetSimulator();
        await Run(fleet, Initial(TruckA), World(Subjects.KillSwitch(FleetSimulator.Dispatcher), "T+20:30", new ControlCommand(ControlCommand.Kill), "presenter"));

        var dispatched = await Run(fleet, Command("controller-cmd-0001", FleetCommand.Controller, "section-4", "section-3"));
        Assert.Equal((TruckStatus.EnRoute, "controller-cmd-0001"), (dispatched.Status, dispatched.CommandId));

        // Even after a resume, the dispatcher's commands are ignored; a person's next command is executed.
        await Run(fleet, World(Subjects.KillSwitch(FleetSimulator.Dispatcher), "T+21:00", new ControlCommand(ControlCommand.Resume), "presenter"));
        Assert.Equal("controller-cmd-0001", (await Run(fleet, Command("cmd-9", FleetSimulator.Dispatcher, "section-4", "section-5-ramp"))).CommandId);
        Assert.Equal("controller-cmd-0002", (await Run(fleet, Command("controller-cmd-0002", FleetCommand.Controller, "section-4"))).CommandId);
    }

    private BusEvent Recommendation(string id) =>
        World(Subjects.FleetRecommendation, "T+12:00", new FleetRecommendation(id, "fleet-dispatch", "0.1.0", "truck-a", "Manual dispatch", DecisionType.HumanDecision, [], "sha256:x"), "fleet-dispatch");

    private BusEvent Decision(string id, DecisionOutcome outcome) =>
        World(Subjects.HumanDecision, "T+13:00", new HumanDecision(id, outcome, "safety-officer"), Inbox.Source);

    [Theory]
    [InlineData(DecisionOutcome.Approved, "rec-1", TruckStatus.ManualDispatch)]
    [InlineData(DecisionOutcome.Rejected, "rec-1", TruckStatus.Idle)]
    [InlineData(DecisionOutcome.Approved, "rec-other", TruckStatus.Idle)]
    public async Task Approving_a_manual_dispatch_recommendation_hands_the_truck_to_people(DecisionOutcome outcome, string decidedOn, TruckStatus expected)
    {
        var truck = await Run(new FleetSimulator(), Initial(TruckA), Recommendation("rec-1"), Decision(decidedOn, outcome));

        Assert.Equal(expected, truck.Status);
    }

    // ---- Inbox: dispatch items -----------------------------------------------------------------------

    private static Inbox Fill(IEnumerable<BusEvent> events)
    {
        var inbox = new Inbox();
        foreach (var evt in events)
        {
            inbox.Add(evt);
        }

        return inbox;
    }

    private static async Task<IReadOnlyList<BusEvent>> RunMain(params BusEvent[] extra)
    {
        var items = ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast()).ToList();
        items.AddRange(extra.Select(e => new ScheduledItem(e.SimTimeMs, e, null)));
        return await new DemoKernel(DemoComponents.Create()).RunAsync(items, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task After_the_kill_switch_truck_a_is_offered_for_dispatch_with_its_fixed_routes()
    {
        var item = Assert.Single(Fill(await RunMain()).Snapshot.Open, i => i.Kind == InboxItemKind.DispatchTruck && i.TruckId == "truck-a");

        Assert.Equal(("truck-a", "fleet-sim-0007", "T+00:20:30"), (item.TruckId, item.EventId, item.SimTime));
        Assert.Equal(["section-1", "section-2"], item.DispatchRoutes[0].Nodes);
        Assert.Equal("to section-2 via section-1 > section-2 (900 m)", item.DispatchRoutes[0].Text);
        Assert.All(item.DispatchRoutes, r => Assert.Equal("section-1", r.Nodes[0]));
        Assert.True(item.DispatchRoutes.Select(r => r.Metres).SequenceEqual(item.DispatchRoutes.Select(r => r.Metres).Order()));
    }

    [Fact]
    public async Task A_dispatch_from_the_inbox_is_judged_by_the_envelope_and_driven_by_the_fleet_in_the_kernel()
    {
        var inbox = Fill(await RunMain());
        var item = inbox.Snapshot.Open.Single(i => i.Kind == InboxItemKind.DispatchTruck && i.TruckId == "truck-a");

        var command = inbox.Dispatch(item.Id, ["section-1", "section-2"])!;
        Assert.Null(inbox.Dispatch(item.Id, ["section-1", "section-2"]));   // a second click sends nothing
        Assert.Equal((Subjects.FleetCommandProposed, SimClock.Parse("T+20:30")), (command.Subject, command.SimTimeMs));
        var proposal = command.Read<FleetCommand>();
        Assert.Equal(("controller-cmd-0001", FleetCommand.Controller, item.EventId), (proposal.Id, proposal.ProposedBy, proposal.Evidence!.Single()));

        var log = await RunMain(command);
        var verdict = log.Single(e => e.Subject == Subjects.EnvelopeVerdict && e.Read<EnvelopeVerdict>().CommandId == proposal.Id).Read<EnvelopeVerdict>();
        Assert.True(verdict.Approved);
        var truck = log.Last(e => e.Subject == Subjects.FleetState && e.Read<FleetState>().TruckId == "truck-a").Read<FleetState>();
        Assert.Equal((TruckStatus.EnRoute, proposal.Id, "section-2"), (truck.Status, truck.CommandId, truck.LoadingPoint));

        foreach (var evt in log.SkipWhile(e => e.Id != command.Id))
        {
            inbox.Add(evt);
        }

        var done = Assert.Single(inbox.Snapshot.Decided, i => i.Id == item.Id);
        Assert.Equal((InboxItemState.Approved, "controller (inbox)", "via section-1 > section-2"), (done.State, done.DecidedBy, done.Comment));
        Assert.DoesNotContain(inbox.Snapshot.Open, i => i.Kind == InboxItemKind.DispatchTruck && i.TruckId == "truck-a");
    }

    [Fact]
    public async Task A_rejected_dispatch_reopens_the_item_with_the_broken_rules()
    {
        var inbox = Fill(await RunMain());
        var item = inbox.Snapshot.Open.Single(i => i.Kind == InboxItemKind.DispatchTruck && i.TruckId == "truck-a");
        var toSection4 = item.DispatchRoutes.First(r => r.Destination == "section-4").Nodes;

        var command = inbox.Dispatch(item.Id, toSection4)!;
        var log = await RunMain(command);
        foreach (var evt in log.SkipWhile(e => e.Id != command.Id))
        {
            inbox.Add(evt);
        }

        var reopened = Assert.Single(inbox.Snapshot.Open, i => i.Id == item.Id);
        Assert.Equal((InboxItemState.Open, null), (reopened.State, reopened.CommandId));
        Assert.Contains("E2", reopened.Rejection, StringComparison.Ordinal);
        Assert.Equal(TruckStatus.ManualDispatch, log.Last(e => e.Subject == Subjects.FleetState).Read<FleetState>().Status);
    }

    [Fact]
    public async Task Dispatch_items_take_no_decision_only_offered_routes_and_reopen_when_publishing_fails()
    {
        var inbox = Fill(await RunMain());
        var item = inbox.Snapshot.Open.Single(i => i.Kind == InboxItemKind.DispatchTruck && i.TruckId == "truck-a");

        Assert.Null(inbox.Decide(item.Id, DecisionOutcome.Approved));
        Assert.Null(inbox.Dispatch(item.Id, ["section-1", "decline", "crusher"]));
        Assert.NotNull(inbox.Dispatch(item.Id, item.DispatchRoutes[0].Nodes));

        inbox.Revert(item.Id);
        var reverted = inbox.Snapshot.Open.Single(i => i.Id == item.Id);
        Assert.Equal((InboxItemState.Open, null, null), (reverted.State, reverted.CommandId, reverted.Comment));
    }

    [Fact]
    public void A_truck_leaving_manual_dispatch_without_the_inbox_supersedes_its_item()
    {
        var waiting = TruckA with { Status = TruckStatus.ManualDispatch };
        var inbox = Fill([
            World(Subjects.FleetState, "T+20:30", waiting, FleetSimulator.ComponentName),
            World(Subjects.FleetState, "T+21:00", waiting with { Status = TruckStatus.Halted }, FleetSimulator.ComponentName),
        ]);

        Assert.Empty(inbox.Snapshot.Open);
        Assert.Equal(InboxItemState.Superseded, Assert.Single(inbox.Snapshot.Decided).State);
    }

    // ---- Presentation ---------------------------------------------------------------------------------

    [Fact]
    public void Feed_and_map_show_a_lifted_halt()
    {
        var lifted = World(Subjects.FleetHaltLifted, "T+14:00", new FleetHaltLifted("section-2", "methane 0.4%, below 0.5%"), "exclusion-zone");

        Assert.Equal("halt lifted in section-2 (methane 0.4%, below 0.5%)", EventText.Describe(lifted));
        Assert.Equal((FeedCategory.Safety, FeedTone.Notice), (Feed.CategoryOf(lifted), Feed.ToneOf(lifted)));

        var map = new MineMap();
        map.Add(World(Subjects.FleetHalt, "T+10:00", new FleetHalt("section-2", "test"), "exclusion-zone"));
        Assert.True(map.Snapshot.Zone("section-2").Halted);
        map.Add(lifted);
        Assert.False(map.Snapshot.Zone("section-2").Halted);
    }

    [Fact]
    public void A_persons_dispatch_command_is_a_decision_in_the_feed()
    {
        var command = World(Subjects.FleetCommandProposed, "T+21:00", new FleetCommand("controller-cmd-0001", "truck-a", ["section-1", "section-2"], FleetCommand.Controller, "test"), Inbox.Source);

        Assert.Equal(FeedCategory.Decision, Feed.CategoryOf(command));
    }
}
