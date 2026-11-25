using System.Text.Json;
using Bahamut.Contracts;
using Bahamut.Presentation;
using Bahamut.Scenario;
using Bahamut.Simulator;

namespace Bahamut.Tests;

/// <summary>
/// The storyline (increment 18e, <c>docs/storyboard.md</c>): the step-by-step reveal of a busy moment, the quiet maintenance
/// window, maintenance meeting fatigue in the inbox, the second gate's callout and the end card.
/// </summary>
public class StorylineTests
{
    private const string Seismic = "seismic-after-blast";
    private const string Methane = "methane-section-2";

    private static readonly Dictionary<string, IReadOnlyList<BusEvent>> Logs = new()
    {
        [Seismic] = Load(Seismic),
        [Methane] = Load(Methane),
    };

    private static IReadOnlyList<BusEvent> Load(string scenario) =>
        [.. File.ReadAllLines(Path.Combine(TestPaths.RepositoryRoot(), "tests", "golden", $"{scenario}.jsonl"))
            .Where(l => l.Length > 0)
            .Select(l => JsonSerializer.Deserialize<BusEvent>(l, BahamutJson.Options)!)];

    private static ScenarioDefinition Yaml(string scenario) =>
        ScenarioLoader.Load(Path.Combine(AppContext.BaseDirectory, "scenarios", $"{scenario}.yaml"));

    // ---- Step-by-step reveal ----------------------------------------------------------------------------

    /// <summary>
    /// Plays a log through a reveal queue as the web host does: each event arrives at its simulated time at the stage's time
    /// scale of 30 (all events of one moment at once, as they do within milliseconds live). Returns when each was revealed.
    /// </summary>
    private static List<(string Id, long At)> Reveal(IReadOnlyList<BusEvent> log, RevealQueue? queue = null)
    {
        queue ??= new RevealQueue();
        var start = log[0].SimTimeMs;
        var arrivals = log.Select(e => (Event: e, At: (e.SimTimeMs - start) / 30)).ToList();
        var revealed = new List<(string, long)>();
        var next = 0;
        var now = 0L;
        while (next < arrivals.Count || queue.Pending > 0)
        {
            while (next < arrivals.Count && arrivals[next].At <= now)
            {
                queue.Add(arrivals[next++].Event, now);
            }

            revealed.AddRange(queue.TakeDue(now).Select(e => (e.Id, now)));
            var candidates = new[] { next < arrivals.Count ? arrivals[next].At : (long?)null, queue.NextDueMs(now) }.OfType<long>().ToList();
            if (candidates.Count == 0)
            {
                break;
            }

            now = Math.Max(now + 1, candidates.Min());
        }

        return revealed;
    }

    [Fact]
    public void The_T_12_chain_of_the_main_scenario_is_revealed_step_by_step_in_order()
    {
        var revealed = Reveal(Logs[Seismic]);

        // Nothing is lost or duplicated, and only act 4's roster moves ahead of the window (increment 22c).
        var expected = Logs[Seismic].Select(e => e.Id).ToList();
        var window = expected.IndexOf("maintenance-0002");
        expected.RemoveAt(expected.IndexOf("shift-planning-0001"));
        expected.Insert(window, "shift-planning-0001");
        Assert.Equal(expected, revealed.Select(r => r.Id));

        // T+12:00 arrives at 34 s (17 simulated minutes at 30x after T-05:00). The sensor shows after the settle time, then one
        // step every 1.5 s; the approved stop and the truck's new state ride along with the verdict that approved them.
        var at = revealed.ToDictionary(r => r.Id, r => r.At);
        Assert.Equal(
            [
                ("sim-0007", 34_300L),             // seismic event
                ("exclusion-zone-0002", 35_800L),  // halt (X2)
                ("safety-risk-0002", 37_300L),     // orange
                ("safety-risk-0003", 38_800L),     // recommendation
                ("fleet-dispatch-0002", 40_300L),  // ramp route
                ("safety-envelope-0003", 41_800L), // rejected (E3)
                ("fleet-dispatch-0003", 43_300L),  // route via section-1
                ("safety-envelope-0004", 44_800L), // rejected (E7, crew-b; increment 19)
                ("fleet-dispatch-0004", 46_300L),  // the long way round
                ("safety-envelope-0005", 47_800L), // rejected (E1, E2, E3, E7)
                ("fleet-dispatch-0005", 49_300L),  // stop at the decline
                ("fleet-dispatch-0006", 50_800L),  // manual dispatch: a person takes over
                ("safety-envelope-0006", 52_300L), // the stop approved
                ("safety-envelope-0007", 52_300L),
                ("fleet-sim-0005", 52_300L),
            ],
            Logs[Seismic].Where(e => e.SimTimeMs == SimClock.Parse("T+12:00")).Select(e => (e.Id, at[e.Id])));
    }

    [Fact]
    public void A_moment_with_few_outputs_shows_at_once_after_the_settle_time()
    {
        var at = Reveal(Logs[Seismic]).ToDictionary(r => r.Id, r => r.At);

        // T+00:00: the blast, its lock and the yellow level (two outputs) together, 0.3 s after they arrived (10 s).
        Assert.All(["sim-0005", "exclusion-zone-0001", "safety-risk-0001"], id => Assert.Equal(10_300L, at[id]));

        // T+15:00, act 4: the decision, the crew's walk and Shift Planning's roster together; the window that needs the fitter the
        // roster flags one step later (increment 22c).
        Assert.All(["sim-0008", "crew-sim-0001", "shift-planning-0001"], id => Assert.Equal(at["sim-0008"], at[id]));
        Assert.Equal(at["shift-planning-0001"] + (long)RevealQueue.DefaultStep.TotalMilliseconds, at["maintenance-0002"]);
    }

    [Fact]
    public void The_methane_scenario_reveals_its_busy_moment_too()
    {
        var at = Reveal(Logs[Methane]).ToDictionary(r => r.Id, r => r.At);
        var busy = Logs[Methane].Where(e => e.SimTimeMs == SimClock.Parse("T+06:00") && RevealQueue.IsStep(e)).Select(e => at[e.Id]).ToList();

        Assert.True(Logs[Methane].Count(e => e.SimTimeMs == SimClock.Parse("T+06:00") && RevealQueue.Counts(e)) > RevealQueue.DefaultThreshold);
        Assert.Equal(busy.Count, busy.Distinct().Count());
        Assert.All(busy.Zip(busy.Skip(1)), p => Assert.Equal(1_500L, p.Second - p.First));
    }

    [Fact]
    public void A_new_run_drops_what_the_old_run_still_had_queued()
    {
        var queue = new RevealQueue();
        foreach (var evt in Logs[Seismic].Where(e => e.SimTimeMs == SimClock.Parse("T+12:00")))
        {
            queue.Add(evt, 0);
        }

        Assert.Equal(["sim-0007"], queue.TakeDue(300).Select(e => e.Id));
        queue.Add(Logs[Seismic][0], 400); // sim-0001: a new run
        Assert.Equal(1, queue.Pending);
        Assert.Equal(["sim-0001"], queue.TakeDue(400).Select(e => e.Id));
    }

    [Fact]
    public void Ticks_status_and_captions_ride_along_and_never_count()
    {
        var tick = BusEvent.Create("tick-T+00:13:00", Subjects.SimTick, SimClock.Parse("T+13:00"), ScenarioRun.Source, new SimTick());
        var caption = BusEvent.Create("caption-0001", Subjects.SimCaption, 0, ScenarioRun.Source, new SimCaption("x"));
        Assert.All([tick, caption], e => Assert.False(RevealQueue.IsStep(e)));
        Assert.False(RevealQueue.Counts(Logs[Seismic].Single(e => e.Id == "safety-envelope-0007"))); // the approved command (the stop)
        Assert.True(RevealQueue.IsStep(Logs[Seismic].Single(e => e.Id == "sim-0009")));                  // a person's decision
        Assert.False(RevealQueue.Counts(Logs[Seismic].Single(e => e.Id == "sim-0009")));

        var queue = new RevealQueue();
        queue.Add(tick, 0);
        Assert.Equal([tick.Id], queue.TakeDue(0).Select(e => e.Id)); // nothing to wait for
    }

    // ---- Act 2: maintenance quiet; act 4: maintenance meets fatigue ------------------------------------------

    private static InboxSnapshot InboxUntil(string lastId)
    {
        var inbox = new Inbox();
        foreach (var evt in Logs[Seismic].TakeWhile(e => e.Id != lastId).Append(Logs[Seismic].Single(e => e.Id == lastId)))
        {
            inbox.Add(evt);
        }

        return inbox.Snapshot;
    }

    [Fact]
    public void The_window_at_the_shift_change_is_booked_by_the_agent_and_the_repair_now_needs_a_person()
    {
        // Increment 23: Maintenance books the routine window itself, so nothing about it waits for a person.
        var act2 = InboxUntil("safety-risk-0003");
        Assert.Empty(NeedsAPerson.Later(act2));
        Assert.DoesNotContain(NeedsAPerson.Items(act2), i => i.Kind == InboxItemKind.MaintenanceWindow);
        var booked = Logs[Seismic].Single(e => e.Subject == Subjects.MaintenanceWindowBooked).Read<MaintenanceWindow>();
        Assert.Equal(("maint-fan-4b-sim-0006", SimClock.Parse("T+08:00:00"), "fitter"), (booked.Id, booked.StartSimTimeMs, booked.RequiredQualification));

        var act4 = InboxUntil("shift-planning-0001");
        Assert.Empty(NeedsAPerson.Later(act4));
        var repair = NeedsAPerson.Items(act4).Single(i => i.Kind == InboxItemKind.MaintenanceWindow);
        Assert.Equal(("maint-fan-4b-crew-sim-0001", "Repair fan-4b in section-4 now"), (repair.Id, repair.Title));
        Assert.Contains("needs a fitter", repair.Summary, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("T+08:00:00", false)] // the window starts in exactly an hour: it needs a person now
    [InlineData("T+07:59:59", true)] // more than an hour ahead
    public void Later_means_more_than_an_hour_ahead(string now, bool later)
    {
        // A window a person decides (the repair; since increment 23 the routine window is the agent's booking).
        var item = InboxUntil("maintenance-0002").Open.Single(i => i.Kind == InboxItemKind.MaintenanceWindow) with { StartsAtSimTimeMs = SimClock.Parse("T+09:00:00") };
        var inbox = new InboxSnapshot(1, [item], [], SimClock.Parse(now), null);
        Assert.Equal(later, NeedsAPerson.IsLater(inbox, item));

        // A gate on it always puts it under "Needs a person".
        var gate = inbox with { Gate = new SimStatus(SimState.Waiting, null, Inbox.Role, item.Id) };
        Assert.False(NeedsAPerson.IsLater(gate, item));
    }

    [Fact]
    public void The_repair_shows_shift_plannings_flag_on_the_fitter_once_the_roster_arrives()
    {
        // Maintenance publishes before Shift Planning at T+15:00: no flag yet, then the join fills it in.
        Assert.Empty(InboxUntil("maintenance-0002").Open.Single(i => i.Id == "maint-fan-4b-crew-sim-0001").ConflictFlags);

        var repair = InboxUntil("shift-planning-0001").Open.Single(i => i.Id == "maint-fan-4b-crew-sim-0001");
        Assert.Equal(["Shift Planning flags a-fitter (fitter) would work 10 h 35 min by T+08:00:00, more than 10 h per shift"], repair.ConflictFlags);

        // Only people with the qualification the work needs: the miners' and supervisor's hours are not flags on the repair.
        var roster = InboxUntil("shift-planning-0001").Open.Single(i => i.Kind == InboxItemKind.ShiftRoster);
        Assert.Empty(roster.ConflictFlags);
    }

    [Fact]
    public void Only_flags_on_people_with_the_required_qualification_join_the_repair()
    {
        var window = Logs[Seismic].Single(e => e.Id == "maintenance-0002");
        var roster = Logs[Seismic].Single(e => e.Id == "shift-planning-0001");
        var proposal = roster.Read<ShiftRosterProposal>();
        var tired = proposal with
        {
            Members = [.. proposal.Members.Select(m => m.PersonId == "a-miner-4" ? m with { FatigueViolation = true } : m)],
            Violations = [.. proposal.Violations, "a-miner-4 (miner) would work 11.0 h by T+08:00:00, more than 10 h per shift"],
        };

        var inbox = new Inbox();
        inbox.Add(Logs[Seismic][0]);
        inbox.Add(window);
        inbox.Add(BusEvent.Create(roster.Id, roster.Subject, roster.SimTimeMs, roster.Source, tired));

        var flags = inbox.Snapshot.Open.Single(i => i.Kind == InboxItemKind.MaintenanceWindow).ConflictFlags;
        Assert.Equal(["Shift Planning flags a-fitter (fitter) would work 10 h 35 min by T+08:00:00, more than 10 h per shift"], flags);
    }

    [Fact]
    public void The_scripted_rejection_at_T_16_names_the_repair_and_turns_its_callout()
    {
        var rejection = Logs[Seismic].Single(e => e.Id == "sim-0009");
        Assert.Equal(
            new HumanDecision("maint-fan-4b-crew-sim-0001", DecisionOutcome.Rejected, "safety-officer", "Section-4 is orange and the fitter would exceed the 10-hour limit", "Thandi Mokoena"),
            rejection.Read<HumanDecision>());
        Assert.Equal(SimClock.Parse("T+16:00"), rejection.SimTimeMs);

        var map = new MineMap();
        foreach (var evt in Logs[Seismic].TakeWhile(e => e.SimTimeMs <= rejection.SimTimeMs))
        {
            map.Add(evt);
        }

        var fan = map.Snapshot.Callouts.Single(c => c.Kind == CalloutKind.Maintenance);
        Assert.Equal(("sim-0009", "repair rejected", "by the safety officer"), (fan.Id, fan.Lines[1], fan.Lines[2]));
        Assert.Equal(["maint-fan-4b-crew-sim-0001"], fan.Evidence);
    }

    // ---- End card ---------------------------------------------------------------------------------------

    [Fact]
    public void The_end_card_follows_the_script_with_the_six_key_sentences_and_moves_nobodys_clock()
    {
        var withCaptions = ScenarioCompiler.Schedule(Yaml(Seismic), captions: true);
        var end = withCaptions.Last(i => i.IsCaption);
        var card = end.Event!.Read<SimCaption>();

        Assert.Equal((SimClock.Parse("T+33:00"), ScenarioCompiler.EndCardText, 6), (end.SimTimeMs, card.Text, card.EndCard?.Count)); // after act 6 (increment 37)
        Assert.Equal("Once the danger has passed, the agents bring production back, within the same guard rails.", card.EndCard![^1]);
        Assert.All(card.EndCard!, line => Assert.EndsWith(".", line, StringComparison.Ordinal));
        Assert.True(withCaptions.Where(i => !i.IsCaption && !ClockTicks.IsTick(i)).All(i => i.SimTimeMs < end.SimTimeMs));

        // The clock runs on an hour after the last scripted step, with or without the end card.
        Assert.Equal(
            ScenarioCompiler.Schedule(Yaml(Seismic)).Last().SimTimeMs,
            withCaptions.Last(ClockTicks.IsTick).SimTimeMs);

        var map = new MineMap();
        map.Add(Logs[Seismic][0]);
        map.Add(end.Event);
        Assert.Equal(card.EndCard, map.Snapshot.Caption?.EndCard);
    }

    [Fact]
    public void An_end_card_step_has_nothing_else()
    {
        var scenario = BuiltInScenarios.SeismicAfterBlast();
        scenario.Steps.Add(new ScenarioStep { At = "T+23:00", EndCard = ["One."], Caption = "Two" });
        Assert.Throws<InvalidOperationException>(() => ScenarioCompiler.Compile(scenario));

        scenario.Steps[^1] = new ScenarioStep { At = "T+23:00", EndCard = [] };
        Assert.Throws<InvalidOperationException>(() => ScenarioCompiler.Compile(scenario));

        // Without captions (the kernel), an end card compiles to nothing.
        scenario.Steps[^1] = new ScenarioStep { At = "T+23:00", EndCard = ["One."] };
        Assert.Equal(ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast()).Count, ScenarioCompiler.Compile(scenario).Count);
    }
}
