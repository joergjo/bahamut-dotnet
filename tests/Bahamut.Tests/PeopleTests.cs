using System.Text.Json;
using Bahamut.Contracts;
using Bahamut.Presentation;

namespace Bahamut.Tests;

/// <summary>
/// Same fitter, visible (increment 22c, <c>docs/storyboard.md</c> act 4): crew-a's fitter is a figure on the map that walks
/// with the crew and gets Shift Planning's flag; the repair brought forward draws a line to him while it is open; both cards
/// carry the same person chip; the roster is revealed before the window; no person id reaches the screen.
/// </summary>
public class PeopleTests
{
    private const string Fitter = "a-fitter";
    private const string Chip = "crew-a's fitter ⚠ 10 h 35 min";

    private static readonly IReadOnlyList<BusEvent> Seismic = Load("seismic-after-blast");
    private static readonly IReadOnlyList<BusEvent> Methane = Load("methane-section-2");

    private static IReadOnlyList<BusEvent> Load(string scenario) =>
        [.. File.ReadAllLines(Path.Combine(TestPaths.RepositoryRoot(), "tests", "golden", $"{scenario}.jsonl"))
            .Where(l => l.Length > 0)
            .Select(l => JsonSerializer.Deserialize<BusEvent>(l, BahamutJson.Options)!)];

    // The map after the golden log up to and including the event with this id.
    private static MapSnapshot MapUntil(string id, IReadOnlyList<BusEvent>? log = null)
    {
        var map = new MineMap();
        foreach (var evt in Until(log ?? Seismic, id))
        {
            map.Add(evt);
        }

        return map.Snapshot;
    }

    private static InboxSnapshot InboxUntil(string id)
    {
        var inbox = new Inbox();
        foreach (var evt in Until(Seismic, id))
        {
            inbox.Add(evt);
        }

        return inbox.Snapshot;
    }

    private static IEnumerable<BusEvent> Until(IReadOnlyList<BusEvent> log, string id)
    {
        var index = log.ToList().FindIndex(e => e.Id == id);
        Assert.True(index >= 0, $"{id} is not in the golden log");
        return log.Take(index + 1);
    }

    [Fact]
    public void The_fitter_is_a_figure_at_crew_as_badge_and_walks_with_it_to_section_1()
    {
        var before = MapUntil("sim-0008"); // the withdrawal approved, crew-a still in section-4
        var figure = Assert.Single(before.People);
        Assert.Equal((Fitter, "crew-a", "fitter", "crew-a's fitter"), (figure.PersonId, figure.CrewId, figure.Qualification, figure.Name));
        Assert.Equal("section-4", before.Crews.Single(c => c.CrewId == "crew-a").Zone);
        AssertAtBadge(before);

        var after = MapUntil("crew-sim-0001"); // crew-a reaches section-1
        Assert.Equal("section-1", after.Crews.Single(c => c.CrewId == "crew-a").Zone);
        Assert.NotEqual(MapLayout.FigurePoints(before)[Fitter], MapLayout.FigurePoints(after)[Fitter]);
        AssertAtBadge(after);

        // Nobody else in either crew is a figure: they stay part of the crew's count.
        Assert.Equal([Fitter], after.People.Select(p => p.PersonId));
    }

    private static void AssertAtBadge(MapSnapshot map)
    {
        var badge = MapLayout.CrewPoints(map)["crew-a"];
        var point = MapLayout.FigurePoints(map)[Fitter];
        Assert.Equal((badge.X - MapLayout.FigureOffset, badge.Y), (point.X, point.Y));
        var zone = MapLayout.PositionOf(map.Crews.Single(c => c.CrewId == "crew-a").Zone);
        Assert.InRange(point.X, zone.X - (MapLayout.ZoneWidth / 2), zone.X + (MapLayout.ZoneWidth / 2));
    }

    [Fact]
    public void The_figure_gets_its_warning_mark_with_the_roster()
    {
        Assert.Null(MapUntil("maintenance-0002").Person(Fitter)!.Flag);

        var flagged = MapUntil("shift-planning-0001").Person(Fitter)!;
        Assert.Equal(("10 h 35 min", "shift-planning-0001"), (flagged.Flag, flagged.FlagEventId));
    }

    [Fact]
    public void The_line_from_the_fan_to_the_fitter_exists_only_while_the_repair_is_open()
    {
        Assert.Empty(MapUntil("sim-0008").PersonLines);

        var open = MapUntil("shift-planning-0001");
        var line = Assert.Single(open.PersonLines);
        Assert.Equal(("maintenance-0002", "maint-fan-4b-crew-sim-0001", Fitter, "needs this fitter"), (line.CalloutId, line.WindowId, line.PersonId, line.Label));
        Assert.Contains(open.Callouts, c => c.Id == line.CalloutId && c.Zone == "section-4");

        // The safety officer rejects the repair at T+16:00: the line goes, the callout says so.
        var decided = MapUntil("sim-0009");
        Assert.Empty(decided.PersonLines);
        Assert.NotNull(decided.Person(Fitter));

        // The window at the shift change is not brought forward: no line to anyone, at any point.
        Assert.All(Seismic.TakeWhile(e => e.Id != "maintenance-0002").Select(e => e.Id), id => Assert.Empty(MapUntil(id).PersonLines));
    }

    [Fact]
    public void Both_cards_carry_the_same_person_chip_and_the_repair_says_it_is_the_same_person()
    {
        var inbox = InboxUntil("shift-planning-0001");
        var roster = inbox.Open.Single(i => i.Kind == InboxItemKind.ShiftRoster);
        var repair = inbox.Open.Single(i => i.Id == "maint-fan-4b-crew-sim-0001");

        Assert.Equal(Chip, roster.Person!.Text);
        Assert.Equal(roster.Person, repair.Person);
        Assert.Equal(Fitter, repair.Person!.PersonId);
        Assert.Equal("Fitter would work 10 h 35 min (limit 10 h)", repair.Person.FlagText);
        Assert.Equal("Same person, flagged by Shift Planning", repair.SamePerson);
        Assert.Null(roster.SamePerson);

        // The figure on the map has the same name and hours.
        var figure = MapUntil("shift-planning-0001").Person(Fitter)!;
        Assert.Equal(Chip, $"{figure.Name} ⚠ {figure.Flag}");
    }

    [Fact]
    public void Before_the_roster_arrives_the_repair_has_no_chip()
    {
        var repair = InboxUntil("maintenance-0002").Open.Single(i => i.Id == "maint-fan-4b-crew-sim-0001");
        Assert.Null(repair.Person);
        Assert.Null(repair.SamePerson);
    }

    [Theory]
    [InlineData("seismic-after-blast")]
    [InlineData("methane-section-2")]
    public void No_person_id_reaches_the_screen(string scenario)
    {
        var log = scenario == "methane-section-2" ? Methane : Seismic;
        string[] ids =
        [
            .. log.Where(e => e.Subject == Subjects.CrewPosition)
                .SelectMany(e => e.Read<CrewPosition>().Members ?? [])
                .Select(m => m.Id)
                .Distinct(StringComparer.Ordinal),
        ];
        Assert.NotEmpty(ids);

        var map = new MineMap();
        var inbox = new Inbox();
        foreach (var evt in log)
        {
            map.Add(evt);
            inbox.Add(evt);
            var snapshot = map.Snapshot;
            var items = inbox.Snapshot;
            string[] texts =
            [
                .. snapshot.People.SelectMany(p => new[] { p.Name, p.Flag ?? "" }),
                .. snapshot.PersonLines.Select(l => l.Label),
                .. items.Open.Concat(items.Decided).SelectMany(i => new[] { i.Person?.Text ?? "", i.Person?.FlagText ?? "", i.SamePerson ?? "" }),
            ];
            Assert.All(texts, text => Assert.DoesNotContain(ids, id => text.Contains(id, StringComparison.Ordinal)));
        }
    }

    [Fact]
    public void The_methane_scenario_has_no_fitter_and_so_no_figure_or_line()
    {
        var map = MapUntil(Methane[^1].Id, Methane);
        Assert.Empty(map.People);
        Assert.Empty(map.PersonLines);
    }

    // ---- Reveal order at T+15:00 ------------------------------------------------------------------------

    [Fact]
    public void The_golden_log_has_the_window_before_the_roster_so_the_reveal_orders_them()
    {
        var moment = Seismic.Where(e => e.SimTimeMs == SimClock.Parse("T+15:00")).ToList();
        Assert.True(moment.FindIndex(e => e.Id == "maintenance-0002") < moment.FindIndex(e => e.Id == "shift-planning-0001"));

        var revealed = RevealAll(moment.Select(e => (e, 0L)));
        AssertRosterFirst(revealed);
    }

    [Fact]
    public void A_roster_that_arrives_just_after_the_window_is_still_revealed_first()
    {
        // Live, both agents react to the same crew position; the roster may arrive a little later than the window (within the settle time).
        var moment = Seismic.Where(e => e.SimTimeMs == SimClock.Parse("T+15:00")).ToList();
        var arrivals = moment.Select(e => (e, e.Id == "shift-planning-0001" ? 100L : 0L)).OrderBy(a => a.Item2).ToList();
        AssertRosterFirst(RevealAll(arrivals));
    }

    [Fact]
    public void A_window_with_no_roster_in_its_moment_waits_only_the_settle_time()
    {
        var window = Seismic.Single(e => e.Id == "maintenance-0002");
        var revealed = RevealAll([(window, 0L)]);
        Assert.Equal(("maintenance-0002", (long)RevealQueue.DefaultSettle.TotalMilliseconds), Assert.Single(revealed));
    }

    private static void AssertRosterFirst(IReadOnlyList<(string Id, long At)> revealed)
    {
        var ids = revealed.Select(r => r.Id).ToList();
        Assert.True(ids.IndexOf("shift-planning-0001") < ids.IndexOf("maintenance-0002"), string.Join(", ", ids));
        var gap = revealed.Single(r => r.Id == "maintenance-0002").At - revealed.Single(r => r.Id == "shift-planning-0001").At;
        Assert.Equal((long)RevealQueue.DefaultStep.TotalMilliseconds, gap);
    }

    // Plays arrivals (event, real-time ms) through a reveal queue; returns when each event was revealed.
    private static List<(string Id, long At)> RevealAll(IEnumerable<(BusEvent Event, long At)> arrivals)
    {
        var queue = new RevealQueue();
        var pending = new Queue<(BusEvent Event, long At)>(arrivals);
        var revealed = new List<(string, long)>();
        var now = 0L;
        while (pending.Count > 0 || queue.Pending > 0)
        {
            while (pending.TryPeek(out var next) && next.At <= now)
            {
                queue.Add(pending.Dequeue().Event, now);
            }

            revealed.AddRange(queue.TakeDue(now).Select(e => (e.Id, now)));
            var candidates = new[] { pending.TryPeek(out var a) ? a.At : (long?)null, queue.NextDueMs(now) }.OfType<long>().ToList();
            if (candidates.Count == 0)
            {
                break;
            }

            now = Math.Max(now + 1, candidates.Min());
        }

        return revealed;
    }
}
