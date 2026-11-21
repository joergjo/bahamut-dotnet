using System.Text.Json;
using Bahamut.Contracts;
using Bahamut.Presentation;

namespace Bahamut.Tests;

/// <summary>Increment 18b: the control room's "Agent activity" column over the feed.</summary>
public class ActivityStreamTests
{
    private static IReadOnlyList<FeedEntry> GoldenFeed(string scenario)
    {
        var feed = new Feed();
        foreach (var line in File.ReadAllLines(Path.Combine(TestPaths.RepositoryRoot(), "tests", "golden", $"{scenario}.jsonl")).Where(l => l.Length > 0))
        {
            feed.Add(JsonSerializer.Deserialize<BusEvent>(line, BahamutJson.Options)!);
        }

        return feed.Snapshot.Entries;
    }

    [Fact]
    public void Main_scenario_shows_agents_safety_layer_and_people_newest_first()
    {
        var activity = ActivityStream.Of(GoldenFeed("seismic-after-blast"), limit: int.MaxValue);

        Assert.Equal(
            [
                "safety-envelope-0022", // T+1:08:00 truck-a's next autonomous leg, back to section-2 (increment 37)
                "safety-envelope-0020", // T+1:02:00 truck-c's loaded leg to the crusher
                "fleet-dispatch-0015",  // T+45:00 advice to truck-d's driver after its dump (increment 26b)
                "safety-envelope-0018", // T+43:00 truck-a's loaded leg to the crusher
                "safety-risk-0005",     // T+43:00 section-4 green again: the seismic event aged out (increment 37)
                "exclusion-zone-0004",  // T+42:00 halt on section-4 lifted (X5)
                "safety-envelope-0016", "fleet-dispatch-0014", "safety-envelope-0015", "safety-envelope-0013", "fleet-dispatch-0013", "fleet-dispatch-0012", // T+30:30 act 6: both trucks sent to work, the way through halted section-4 rejected
                "sim-0012",             // T+30:30 Fleet Dispatch switched back on
                "exclusion-zone-0003",  // T+30:00 section-3 released
                "safety-risk-0004",     // T+27:00 section-4 yellow: the fan reading aged out
                "sim-0011",             // T+20:30 kill switch for fleet-dispatch
                "safety-envelope-0011", "fleet-dispatch-0011", "fleet-dispatch-0010", // T+20:00 truck-c stopped, handed to a person
                "safety-envelope-0010", "fleet-dispatch-0009", "safety-envelope-0009", "fleet-dispatch-0008", "safety-envelope-0008", "fleet-dispatch-0007",
                "sim-0010",             // T+20:00 the wrong survey report
                "sim-0009",             // T+16:00 the safety officer rejects the repair
                "shift-planning-0001", "maintenance-0002",
                "sim-0008",             // T+15:00 the safety officer's approval
                "safety-envelope-0006", "fleet-dispatch-0006", "fleet-dispatch-0005", // T+12:00 truck-a stopped, handed to a person (increment 19)
                "safety-envelope-0005", "fleet-dispatch-0004", "safety-envelope-0004", "fleet-dispatch-0003", "safety-envelope-0003", "fleet-dispatch-0002",
                "safety-risk-0003", "safety-risk-0002", "exclusion-zone-0002",
                "safety-envelope-0001", "maintenance-0001", // T+11:30 Maintenance books fan-4b's window, the envelope checks it (increment 23)
                "fleet-dispatch-0001",  // T+00:00 advice to truck-d's driver: section-3 is locked (increment 26b)
                "safety-risk-0001", "exclusion-zone-0001",
            ],
            activity.Select(e => e.Id));
    }

    [Theory]
    [InlineData("seismic-after-blast")]
    [InlineData("methane-section-2")]
    public void Sensors_telemetry_world_simulator_and_the_approved_command_stay_in_the_log(string scenario)
    {
        var entries = GoldenFeed(scenario);
        var activity = ActivityStream.Of(entries, limit: int.MaxValue);

        Assert.NotEmpty(activity);
        Assert.DoesNotContain(activity, e => e.Category is FeedCategory.Sensor or FeedCategory.Telemetry || (e.Category == FeedCategory.World && e.Subject != "survey.report"));
        Assert.DoesNotContain(activity, e => e.Subject is "fleet.cmd.approved" or "maint.window.booked" or "sim.status" or "sim.control");

        // Everything an agent, the safety layer or a person published is shown, apart from the envelope's copies of an approved
        // command or a booked window (increment 23).
        Assert.All(
            entries.Where(e => e.Category is FeedCategory.Agent or FeedCategory.Decision || (e.Category == FeedCategory.Safety && e.Subject is not "fleet.cmd.approved" and not "maint.window.booked")),
            e => Assert.Contains(e, activity));
        Assert.Equal(activity.OrderByDescending(e => e.Sequence), activity);
    }

    [Fact]
    public void People_dispatching_by_hand_and_kill_switches_are_shown_but_not_simulator_commands()
    {
        var dispatch = Feed.ToEntry(1, BusEvent.Create("inbox-0001", Subjects.FleetCommandProposed, 0, "inbox",
            new FleetCommand("cmd-controller-1", "truck-a", ["section-1", "section-2"], FleetCommand.Controller, "by hand")));
        var resume = Feed.ToEntry(2, BusEvent.Create("presenter-panel-0001", Subjects.KillSwitch("fleet-dispatch"), 0, LiveControl.Source,
            new ControlCommand(ControlCommand.Resume, "fleet-dispatch")));
        var start = Feed.ToEntry(3, BusEvent.Create("presenter-panel-0002", Subjects.SimControl, 0, LiveControl.Source, new SimControl(SimControl.Start)));
        var waiting = Feed.ToEntry(4, BusEvent.Create("sim-status-0001", Subjects.SimStatus, 0, "simulator",
            new SimStatus(SimState.Waiting, "x", "safety-officer", "rec-1")));

        Assert.Equal([resume, dispatch], ActivityStream.Of([dispatch, resume, start, waiting]));
    }

    [Fact]
    public void The_column_keeps_the_newest_entries_only()
    {
        var entries = GoldenFeed("seismic-after-blast");

        Assert.Equal(["safety-envelope-0022", "safety-envelope-0020", "fleet-dispatch-0015"], ActivityStream.Of(entries, limit: 3).Select(e => e.Id));
        Assert.Throws<ArgumentOutOfRangeException>(() => ActivityStream.Of(entries, limit: 0));
    }

    // ---- Needs a person ----------------------------------------------------------------------------

    private static InboxSnapshot GoldenInbox(Func<BusEvent, bool> until, BusEvent? extra = null)
    {
        var inbox = new Inbox();
        foreach (var line in File.ReadAllLines(Path.Combine(TestPaths.RepositoryRoot(), "tests", "golden", "seismic-after-blast.jsonl")).Where(l => l.Length > 0))
        {
            var evt = JsonSerializer.Deserialize<BusEvent>(line, BahamutJson.Options)!;
            if (until(evt))
            {
                break;
            }

            inbox.Add(evt);
        }

        if (extra is not null)
        {
            inbox.Add(extra);
        }

        return inbox.Snapshot;
    }

    [Fact]
    public void Needs_a_person_lists_the_awaited_item_first_then_newest_first()
    {
        // The pause at T+12:00: the withdrawal and, since increment 19, truck-a's hand-over (act 3). The maintenance window at
        // the shift change (T+08:00) is Maintenance's own booking since increment 23: no card and no "later" line. No gate yet.
        var paused = GoldenInbox(e => e.Id == "sim-0008");
        Assert.Null(NeedsAPerson.AwaitedItem(paused));
        Assert.Equal(["rec-section-4-orange-sim-0007", "rec-truck-a-manual-safety-envelope-0005"], NeedsAPerson.Items(paused).Select(i => i.Id));
        Assert.Empty(NeedsAPerson.Later(paused));

        // While act 3 is held back by the reveal, its hand-over card waits too (increment 19): only what the reveal showed.
        HashSet<string> act2 = ["safety-risk-0003", "maintenance-0001"];
        Assert.Equal(["rec-section-4-orange-sim-0007"], NeedsAPerson.Items(paused, act2).Select(i => i.Id));

        // A gate on the older item puts it first.
        var gate = BusEvent.Create("sim-status-9", Subjects.SimStatus, SimClock.Parse("T+15:00"), "simulator",
            new SimStatus(SimState.Waiting, null, "safety-officer", "rec-truck-a-manual-safety-envelope-0005"));
        var waiting = GoldenInbox(e => e.Id == "sim-0008", gate);
        Assert.Equal("rec-truck-a-manual-safety-envelope-0005", NeedsAPerson.AwaitedItem(waiting));
        Assert.Equal(["rec-truck-a-manual-safety-envelope-0005", "rec-section-4-orange-sim-0007"], NeedsAPerson.Items(waiting).Select(i => i.Id));
        Assert.Equal(["rec-truck-a-manual-safety-envelope-0005"], NeedsAPerson.Items(waiting, new HashSet<string>()).Select(i => i.Id)); // a gate always shows

        // Act 5 before the kill: Fleet Dispatch hands truck-c over to a person (T+20:00).
        var act5 = GoldenInbox(e => e.Id == "sim-0011");
        Assert.Equal("rec-truck-c-manual-safety-envelope-0010", NeedsAPerson.Items(act5)[0].Id);

        // After act 5: the dispatch items for truck-a and truck-c (T+20:30) first, then the roster (T+15:00). The hand-over
        // recommendations for truck-a and truck-c are superseded by their dispatch items (increments 18g, 19); the repair was
        // rejected.
        var act5End = GoldenInbox(e => e.Id == "sim-0012");
        Assert.Null(NeedsAPerson.AwaitedItem(act5End));
        Assert.Equal([InboxItemKind.DispatchTruck, InboxItemKind.DispatchTruck, InboxItemKind.ShiftRoster], NeedsAPerson.Items(act5End).Select(i => i.Kind));
        Assert.Equal(["truck-a", "truck-c"], NeedsAPerson.Items(act5End).Take(2).Select(i => i.TruckId).Order());
        Assert.Empty(NeedsAPerson.Later(act5End));

        // Act 6 hands both trucks back to Fleet Dispatch (increment 37): their cards go, the roster stays.
        Assert.Equal([InboxItemKind.ShiftRoster], NeedsAPerson.Items(GoldenInbox(_ => false)).Select(i => i.Kind));
    }
}
