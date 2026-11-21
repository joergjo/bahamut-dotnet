using Bahamut.Contracts;
using Bahamut.Demo.Kernel;
using Bahamut.Presentation;
using Bahamut.Safety.Envelope;
using Bahamut.Scenario;

namespace Bahamut.Tests;

/// <summary>
/// Increment 22a: show mode and Q&amp;A mode (<see cref="ShowMode"/>, <see cref="ModeControls"/>), the route pre-check
/// (<see cref="RouteCheck"/>) against the envelope, and one card per waiting truck.
/// </summary>
public class ShowModeTests
{
    private static BusEvent Status(string id, SimState state) =>
        BusEvent.Create(id, Subjects.SimStatus, 0, ScenarioRun.Source, new SimStatus(state));

    private static BusEvent RunStart() =>
        BusEvent.Create(ScenarioRun.FirstEventId, Subjects.CrewPosition, SimClock.Parse("T-05:00"), ScenarioRun.Source, new CrewPosition("crew-a", "section-4", 6));

    // ---- Modes -----------------------------------------------------------------------------------------

    [Fact]
    public void Show_mode_from_the_start_q_and_a_after_show_summary_and_show_mode_again_with_the_next_run_or_a_reset()
    {
        var mode = new ShowMode();
        var changes = 0;
        mode.Changed += () => changes++;
        Assert.Equal(ControlRoomMode.Show, mode.Mode);

        mode.EnterQandA();
        mode.EnterQandA(); // once is enough
        Assert.Equal((ControlRoomMode.QandA, 1), (mode.Mode, changes));

        mode.Add(Status("sim-status-0001", SimState.Paused)); // nothing else ends it
        mode.Add(BusEvent.Create("sim-0002", Subjects.CrewPosition, 0, ScenarioRun.Source, new CrewPosition("crew-b", "section-1", 4)));
        Assert.Equal(ControlRoomMode.QandA, mode.Mode);

        mode.Add(RunStart());
        Assert.Equal((ControlRoomMode.Show, 2), (mode.Mode, changes));

        mode.EnterQandA();
        mode.Add(Status("sim-status-0002", SimState.Ready)); // a reset
        Assert.Equal((ControlRoomMode.Show, 4), (mode.Mode, changes));
    }

    [Fact]
    public void Show_mode_offers_only_what_an_act_uses()
    {
        var show = ModeControls.For(ControlRoomMode.Show);
        Assert.Equal((false, false, false, false, false, false), (show.SiteSwitches, show.ZoneCommands, show.EveryAgentSwitch, show.HandOverDecisions, show.Dispatch, show.Ask));
        Assert.False(show.ShowsSwitchOf("fleet-dispatch", null));
        Assert.True(show.ShowsSwitchOf("fleet-dispatch", "kill fleet-dispatch")); // act 5's gate
        Assert.False(show.ShowsSwitchOf("safety-risk", "kill fleet-dispatch"));

        var qa = ModeControls.For(ControlRoomMode.QandA);
        Assert.Equal((true, true, true, true, true, true), (qa.SiteSwitches, qa.ZoneCommands, qa.EveryAgentSwitch, qa.HandOverDecisions, qa.Dispatch, qa.Ask));
        Assert.True(qa.ShowsSwitchOf("safety-risk", null));
    }

    // ---- Route pre-check against the envelope ------------------------------------------------------------

    private static List<ScheduledItem> Until(string time) =>
        [.. ScenarioCompiler.Schedule(BuiltInScenarios.SeismicAfterBlast()).Where(i => i.SimTimeMs <= SimClock.Parse(time))];

    private static Task<IReadOnlyList<BusEvent>> Run(IEnumerable<ScheduledItem> items) =>
        new DemoKernel(DemoComponents.Create()).RunAsync(items, TestContext.Current.CancellationToken);

    /// <summary>
    /// At <paramref name="time"/> in the main scenario: the pre-check of every route for <paramref name="truckId"/>, and the
    /// envelope's verdict on each route sent as a person's command at that moment (a kernel run per route).
    /// </summary>
    private static async Task<IReadOnlyList<(DispatchRoute Route, EnvelopeVerdict Verdict)>> Judged(string time, string truckId)
    {
        var state = EnvelopeState.Initial;
        foreach (var evt in await Run(Until(time)))
        {
            state = EnvelopeRules.Apply(state, evt).State;
        }

        var judged = new List<(DispatchRoute, EnvelopeVerdict)>();
        foreach (var route in RouteCheck.For(state, truckId))
        {
            var command = new FleetCommand("controller-cmd-0001", truckId, route.Nodes, FleetCommand.Controller, "test");
            var proposal = BusEvent.Create("inbox-dispatch-0001", Subjects.FleetCommandProposed, SimClock.Parse(time), Inbox.Source, command);
            var log = await Run([.. Until(time), new ScheduledItem(proposal.SimTimeMs, proposal, null)]);
            judged.Add((route, log.Single(e => e.Subject == Subjects.EnvelopeVerdict && e.Read<EnvelopeVerdict>().CommandId == command.Id).Read<EnvelopeVerdict>()));
        }

        return judged;
    }

    [Theory]
    [InlineData("T+12:00", "truck-a", new[] { MineLayout.Crusher })] // act 3: only back up to the crusher
    [InlineData("T+20:30", "truck-a", new[] { MineLayout.Crusher })] // after the kill switch
    [InlineData("T+20:30", "truck-c", new string[0])]                // nothing at all: "No safe route right now"
    public async Task The_pre_check_says_what_the_envelope_will_say(string time, string truckId, string[] allowed)
    {
        var judged = await Judged(time, truckId);

        // One route per destination other than where the truck is (the decline is none; the crusher is truck-c's node).
        Assert.Equal(RouteCheck.Destinations.Count - (truckId == "truck-c" ? 1 : 0), judged.Select(j => j.Route.Destination).Distinct().Count());
        Assert.Equal(judged.Count, judged.Select(j => j.Route.Destination).Distinct().Count());
        Assert.All(judged, j =>
        {
            Assert.Equal(j.Verdict.Approved, j.Route.Allowed);
            Assert.Equal(j.Verdict.Approved ? null : RuleText.Of(j.Verdict.Violations[0]), j.Route.Blocked);
        });
        Assert.Equal(allowed, judged.Where(j => j.Route.Allowed).Select(j => j.Route.Destination));
        Assert.True(judged.SkipWhile(j => j.Route.Allowed).All(j => !j.Route.Allowed)); // allowed first
    }

    // ---- One card per waiting truck ----------------------------------------------------------------------

    [Fact]
    public async Task A_waiting_truck_has_one_card_named_after_where_it_waits_and_who_stopped_it()
    {
        var inbox = new Inbox();
        var actThree = false;
        List<InboxItem>? beforeAct6 = null;
        foreach (var evt in await Run(ScenarioCompiler.Schedule(BuiltInScenarios.SeismicAfterBlast())))
        {
            if (evt.Id == "safety-risk-0004") // after act 5, until section-4 drops to yellow at T+27:00 and routes open (increment 37)
            {
                beforeAct6 = [.. inbox.Snapshot.Open.Where(i => i.IsWaitingTruck).OrderBy(i => i.TruckId)];
            }

            inbox.Add(evt);
            var waiting = inbox.Snapshot.Open.Where(i => i.IsWaitingTruck).GroupBy(i => i.TruckId).ToList();
            Assert.All(waiting, g => Assert.Single(g));
            if (evt.Id == "fleet-dispatch-0006") // act 3, T+12:00: the hand-over is the card
            {
                actThree = true;
                var card = Assert.Single(inbox.Snapshot.Open, i => i.IsWaitingTruck);
                Assert.Equal((InboxItemKind.ManualDispatch, "truck-a waits safely at the decline", "Fleet Dispatch"), (card.Kind, card.Title, card.By));
            }
        }

        Assert.True(actThree);
        var cards = Assert.IsType<List<InboxItem>>(beforeAct6);
        Assert.Equal(
            [("truck-a waits safely at the decline", "Fleet Dispatch", false), ("truck-c waits safely at the crusher", "Fleet Dispatch", true)],
            cards.Select(c => (c.Title, c.By, c.NoSafeRoute)));
        Assert.All(cards, c => Assert.Equal(InboxItemKind.DispatchTruck, c.Kind));

        // Act 6 hands both back to Fleet Dispatch: no truck waits for a person any more.
        Assert.DoesNotContain(inbox.Snapshot.Open, i => i.IsWaitingTruck);
    }
}
