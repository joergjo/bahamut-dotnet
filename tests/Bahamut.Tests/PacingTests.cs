using System.Text.Json;
using Bahamut.Contracts;
using Bahamut.Presentation;
using Bahamut.Scenario;
using Bahamut.Simulator;

namespace Bahamut.Tests;

/// <summary>
/// Pacing and agent chips (increment 18g, <c>docs/storyboard.md</c>): one pause at T+12:00 whose act 3 is a chapter the
/// presenter's first Continue reveals, and chips that light up with the reveal.
/// </summary>
public class PacingTests
{
    private static readonly IReadOnlyList<BusEvent> Golden =
        [.. File.ReadAllLines(Path.Combine(TestPaths.RepositoryRoot(), "tests", "golden", "seismic-after-blast.jsonl"))
            .Where(l => l.Length > 0)
            .Select(l => JsonSerializer.Deserialize<BusEvent>(l, BahamutJson.Options)!)];

    private static readonly long Act3 = SimClock.Parse("T+12:00");

    private static ScenarioDefinition Yaml() =>
        ScenarioLoader.Load(Path.Combine(AppContext.BaseDirectory, "scenarios", "seismic-after-blast.yaml"));

    // The T+12:00 moment as the web receives it live: the simulator publishes the seismic event, act 2's caption, act 3's
    // chapter and the pause status at once; the safety layer's and agents' reactions follow within milliseconds.
    private static List<BusEvent> Moment()
    {
        var script = ScenarioCompiler.Compile(Yaml(), captions: true).Where(i => i.SimTimeMs == Act3 && !i.IsPause).Select(i => i.Event!).ToList();
        var status = BusEvent.Create("sim-status-0001", Subjects.SimStatus, Act3, ScenarioRun.Source, new SimStatus(SimState.Paused, "Act 2"));
        var reactions = Golden.Where(e => e.SimTimeMs == Act3 && e.Source != ScenarioRun.Source);
        return [.. script, status, .. reactions];
    }

    private static List<string> TakeAll(RevealQueue queue, long from, long until)
    {
        var revealed = new List<string>();
        for (var now = from; now <= until; now += 100)
        {
            revealed.AddRange(queue.TakeDue(now).Select(e => e.Id));
        }

        return revealed;
    }

    [Fact]
    public void The_script_has_one_pause_at_T_12_and_act_3_is_a_chapter_that_holds_dispatch_the_envelope_and_the_fleet()
    {
        var items = ScenarioCompiler.Compile(Yaml(), captions: true);

        Assert.Single(items, i => i.IsPause && i.SimTimeMs == Act3);
        var chapter = Assert.Single(items, i => i.IsCaption && i.Event!.Read<SimCaption>().IsChapter).Event!;
        Assert.Equal(Act3, chapter.SimTimeMs);
        Assert.StartsWith("Act 3:", chapter.Read<SimCaption>().Text, StringComparison.Ordinal);
        Assert.Equal(["fleet-dispatch", "safety-envelope", "fleet-sim"], chapter.Read<SimCaption>().Holds);
        Assert.True(items.ToList().IndexOf(items.Single(i => i.IsPause && i.SimTimeMs == Act3)) > items.ToList().IndexOf(items.Single(i => i.Event == chapter)));
    }

    [Fact]
    public void The_reveal_stops_after_the_recommendation_and_the_first_Continue_reveals_act_3_step_by_step()
    {
        var queue = new RevealQueue();
        foreach (var evt in Moment())
        {
            queue.Add(evt, 0);
        }

        // Act 2: the seismic event, the halt, the orange level and the recommendation, one step every 1.5 s; captions and the
        // status ride along. Then nothing more, however long the presenter talks.
        var act2 = TakeAll(queue, 0, 60_000);
        Assert.Equal(
            ["sim-0007", "caption-0004", "sim-status-0001", "exclusion-zone-0002", "safety-risk-0002", "safety-risk-0003"],
            act2);
        Assert.True(queue.ChapterHeld);
        Assert.Null(queue.NextDueMs(60_000));

        // Continue: the chapter's caption first, then dispatch, the envelope and the truck, step by step.
        Assert.True(queue.Release());
        Assert.False(queue.ChapterHeld);
        var revealedAt = new List<(string Id, long At)>();
        for (var now = 60_000L; now <= 80_000; now += 100)
        {
            revealedAt.AddRange(queue.TakeDue(now).Select(e => (e.Id, now)));
        }

        Assert.Equal(
            [
                ("caption-0005", 60_000L),
                ("fleet-dispatch-0002", 60_000L),
                ("safety-envelope-0003", 61_500L),
                ("fleet-dispatch-0003", 63_000L),
                ("safety-envelope-0004", 64_500L),
                ("fleet-dispatch-0004", 66_000L),
                ("safety-envelope-0005", 67_500L),
                ("fleet-dispatch-0005", 69_000L),
                ("fleet-dispatch-0006", 70_500L),
                ("safety-envelope-0006", 72_000L),
                ("safety-envelope-0007", 72_000L),
                ("fleet-sim-0005", 72_000L),
            ],
            revealedAt);
        Assert.Equal(0, queue.Pending);
        Assert.False(queue.Release()); // nothing held any more: the next Continue goes to the simulator
    }

    [Fact]
    public void Events_of_other_sources_flow_past_a_held_chapter()
    {
        var queue = new RevealQueue();
        foreach (var evt in Moment())
        {
            queue.Add(evt, 0);
        }

        TakeAll(queue, 0, 10_000);

        // A gate's status, a person's decision or a kill switch arriving while the chapter is held is revealed at once.
        var gate = BusEvent.Create("sim-status-0002", Subjects.SimStatus, Act3, ScenarioRun.Source, new SimStatus(SimState.Waiting, "x", "presenter", "kill fleet-dispatch"));
        var kill = BusEvent.Create("presenter-panel-0001", Subjects.KillSwitch("fleet-dispatch"), Act3, LiveControl.Source, new ControlCommand(ControlCommand.Kill, "fleet-dispatch"));
        queue.Add(gate, 10_000);
        queue.Add(kill, 10_000);
        Assert.Equal(["sim-status-0002", "presenter-panel-0001"], TakeAll(queue, 10_000, 12_000));
        Assert.True(queue.ChapterHeld);
    }

    [Fact]
    public void A_later_event_or_a_new_run_ends_the_hold()
    {
        // Without a Continue at the chapter (a run with --no-pause): the next moment's first event releases it, in order.
        var queue = new RevealQueue();
        foreach (var evt in Moment())
        {
            queue.Add(evt, 0);
        }

        TakeAll(queue, 0, 10_000);
        var tick = BusEvent.Create("tick-T+00:13:00", Subjects.SimTick, SimClock.Parse("T+13:00"), ScenarioRun.Source, new SimTick());
        queue.Add(tick, 10_000);
        Assert.False(queue.ChapterHeld);
        var rest = TakeAll(queue, 10_000, 30_000);
        Assert.Equal("caption-0005", rest[0]);
        Assert.Equal("tick-T+00:13:00", rest[^1]);

        // A new run drops the chapter with the rest of the queue.
        var again = new RevealQueue();
        foreach (var evt in Moment())
        {
            again.Add(evt, 0);
        }

        again.Add(Golden[0], 1_000); // sim-0001
        Assert.False(again.ChapterHeld);
        Assert.Equal(1, again.Pending);
    }

    [Fact]
    public void A_chip_lights_up_with_the_reveal_not_with_the_arrival()
    {
        // The feed is fed by the reveal (RevealPump): while act 3 is held, Fleet Dispatch has no revealed output yet.
        var queue = new RevealQueue();
        var feed = new Feed();
        foreach (var evt in Golden.Where(e => e.SimTimeMs < Act3))
        {
            feed.Add(evt);
        }

        foreach (var evt in Moment())
        {
            queue.Add(evt, 0);
        }

        int Outputs(string agent) => feed.Snapshot.Agents.Single(a => a.Name == agent).Outputs;
        var dispatchBefore = Outputs("fleet-dispatch");
        var riskBefore = Outputs("safety-risk");
        foreach (var id in TakeAll(queue, 0, 60_000))
        {
            feed.Add(Moment().Single(e => e.Id == id));
        }

        Assert.Equal((riskBefore + 2, dispatchBefore), (Outputs("safety-risk"), Outputs("fleet-dispatch")));
        Assert.Equal("Withdraw everyone from section-4", feed.Snapshot.Agents.Single(a => a.Name == "safety-risk").Last);

        queue.Release();
        foreach (var id in TakeAll(queue, 60_000, 60_000))
        {
            feed.Add(Moment().Single(e => e.Id == id));
        }

        // The first proposal is revealed with the chapter: the chip lights up now, not when the proposal arrived.
        Assert.Equal(dispatchBefore + 1, Outputs("fleet-dispatch"));
        Assert.Equal("Route via the ramp to section-2", feed.Snapshot.Agents.Single(a => a.Name == "fleet-dispatch").Last);
    }
}
