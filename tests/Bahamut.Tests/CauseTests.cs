using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Demo.Kernel;
using Bahamut.Presentation;
using Bahamut.Scenario;

namespace Bahamut.Tests;

/// <summary>
/// Increment 30a: the record names what a person's action caused (<see cref="BusEvent.Cause"/>), so an incident report reads
/// the effect instead of inferring it. Stamped where the kernel and the live hosts hand an event to a component, carried down
/// the cascade, and never on the fleet's haul-cycle progress that a person's action only happened to trigger.
/// </summary>
public class CauseTests
{
    private int sequence;

    private BusEvent Command(string time, string kind, string role, string? zone = null, string? item = null, string source = Inbox.Source) =>
        BusEvent.Create($"cmd-{++sequence:D4}", Subjects.HumanCommand, SimClock.Parse(time), source, new HumanCommand(kind, role, zone, Item: item, Person: "Test Person"));

    private static BusEvent Dispatch(string time, string truck, params string[] route) =>
        BusEvent.Create("inbox-dispatch-0001", Subjects.FleetCommandProposed, SimClock.Parse(time), Inbox.Source,
            new FleetCommand("controller-cmd-0001", truck, route, FleetCommand.Controller, "dispatched by hand from the inbox by Test Person"));

    private static List<ScheduledItem> With(List<ScheduledItem> items, params BusEvent[] events)
    {
        foreach (var evt in events)
        {
            var at = items.FindIndex(i => i.SimTimeMs > evt.SimTimeMs);
            items.Insert(at < 0 ? items.Count : at, new ScheduledItem(evt.SimTimeMs, evt, null));
        }

        return items;
    }

    private static Task<IReadOnlyList<BusEvent>> Run(IReadOnlyList<ScheduledItem> items) =>
        new DemoKernel(DemoComponents.Create()).RunAsync(items, TestContext.Current.CancellationToken);

    private static string[] CausedBy(IEnumerable<BusEvent> log, string id) =>
        [.. log.Where(e => e.Cause == id).Select(e => $"{e.Id} {EventText.ShortSubject(e.Subject)} {EventText.Describe(e)}")];

    private static Task<IReadOnlyList<BusEvent>> Show(string scenario) => Run(ScenarioCompiler.Schedule(BuiltInScenarios.ByName(scenario)));

    [Fact]
    public void A_persons_action_is_a_decision_a_command_or_a_dispatch_by_hand_from_a_people_source()
    {
        Assert.True(Causes.IsPersonsAction(Command("T+16:00", HumanCommand.StopWork, Inbox.Role, "section-3")));
        Assert.True(Causes.IsPersonsAction(Dispatch("T+21:00", "truck-c", MineLayout.Crusher)));
        Assert.True(Causes.IsPersonsAction(BusEvent.Create("sim-0008", Subjects.HumanDecision, 0, ScenarioRun.Source, new HumanDecision("rec-1", DecisionOutcome.Approved, Inbox.Role))));

        Assert.False(Causes.IsPersonsAction(Command("T+16:00", HumanCommand.StopWork, Inbox.Role, "section-3", source: "safety-risk"))); // an agent
        Assert.False(Causes.IsPersonsAction(Command("T+16:00", HumanCommand.StopWork, Inbox.Role, "nowhere"))); // not a valid command
        Assert.False(Causes.IsPersonsAction(BusEvent.Create("fleet-dispatch-0001", Subjects.FleetCommandProposed, 0, "fleet-dispatch",
            new FleetCommand("fleet-dispatch-cmd-0001", "truck-a", [MineLayout.Decline], "fleet-dispatch", "agent")))); // an agent's proposal
        Assert.False(Causes.IsPersonsAction(BusEvent.Create("sim-0011", Subjects.KillSwitch("fleet-dispatch"), 0, ScenarioRun.Source, new ControlCommand(ControlCommand.Kill))));
    }

    [Fact]
    public async Task In_the_main_show_the_approved_withdrawal_caused_the_crew_move_and_what_the_agents_made_of_it()
    {
        var log = await Show(BuiltInScenarios.SeismicAfterBlastName);
        Assert.Equal(["crew-sim-0001", "maintenance-0002", "shift-planning-0001"], log.Where(e => e.Cause == "sim-0008").Select(e => e.Id));

        // The rejected repair changed nothing, and the trucks that arrived in the same minute did so on their own.
        Assert.DoesNotContain(log, e => e.Cause == "sim-0009");
        Assert.All(log.Where(e => e.Id is "fleet-sim-0006" or "fleet-sim-0007"), e => Assert.Null(e.Cause));
    }

    [Theory]
    [InlineData(BuiltInScenarios.SeismicAfterBlastName)]
    [InlineData(BuiltInScenarios.MethaneSection2Name)]
    public async Task Every_cause_in_a_show_is_a_persons_action_earlier_in_the_same_moment(string scenario)
    {
        var log = await Show(scenario);
        Assert.Contains(log, e => e.Cause is not null);
        for (var i = 0; i < log.Count; i++)
        {
            if (log[i].Cause is not { } cause)
            {
                continue;
            }

            var action = Assert.Single(log.Take(i), e => e.Id == cause);
            Assert.True(Causes.IsPersonsAction(action), $"{log[i].Id} names {cause}, which is not a person's action");
            Assert.Equal(action.SimTimeMs, log[i].SimTimeMs);
        }
    }

    [Fact]
    public async Task Each_kind_of_persons_action_names_its_own_effects()
    {
        var evacuate = Command("T+09:00", HumanCommand.Evacuate, Inbox.Role, "section-4");
        var cancel = Command("T+13:00", HumanCommand.CancelBooking, Inbox.Role, item: "maint-fan-4b-sim-0006");
        var stop = Command("T+16:00", HumanCommand.StopWork, Inbox.Role, "section-3");
        var autonomyOff = Command("T+16:30", HumanCommand.AutonomyOff, FleetCommand.Controller);
        var dispatch = Dispatch("T+21:00", "truck-c", MineLayout.Crusher, MineLayout.Decline, "section-1");
        var resume = Command("T+35:00", HumanCommand.ResumeWork, Inbox.Role, "section-3");
        var log = await Run(With(TestScenarios.MainScheduleWithoutAct6(), evacuate, cancel, stop, autonomyOff, dispatch, resume));

        Assert.Equal(
        [
            "crew-sim-0001 crew.position crew-a (6 people) in section-1",
            "safety-risk-0002 risk.zone section-4: green, score 0.15",
        ], CausedBy(log, evacuate.Id));
        Assert.Empty(CausedBy(log, cancel.Id)); // Maintenance drops the booking; nothing goes on the bus
        Assert.Equal(
        [
            "exclusion-zone-0003 zone.lock section-3 LOCKED (stop-work by safety-officer) until further notice",
            "exclusion-zone-0004 fleet.halt HALT autonomous vehicles in section-3 (stop-work by safety-officer)",
        ], CausedBy(log, stop.Id));
        Assert.Equal(
        [
            "fleet-sim-0008 fleet.state truck-a (autonomous) manual-dispatch at decline",
            "fleet-sim-0009 fleet.state truck-c (autonomous) manual-dispatch at crusher",
        ], CausedBy(log, autonomyOff.Id));
        Assert.Equal(["safety-envelope-0008 envelope.verdict controller-cmd-0001 REJECTED: E7 section-1 has people (crew-a, crew-b)"], CausedBy(log, dispatch.Id));
        Assert.Equal(
        [
            "exclusion-zone-0005 zone.lock section-3 released (work resumed by safety-officer)",
            "exclusion-zone-0006 fleet.halt.lifted halt lifted in section-3 (work resumed by safety-officer)",
        ], CausedBy(log, resume.Id));
    }
}
