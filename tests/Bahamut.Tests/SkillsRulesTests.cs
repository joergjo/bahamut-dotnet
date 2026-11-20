using System.Text.Json;
using Bahamut.Agents.Core;
using Bahamut.Agents.ShiftPlanning;
using Bahamut.Contracts;
using Bahamut.Presentation;

namespace Bahamut.Tests;

/// <summary>
/// Increment 24, skills rules in Shift Planning: the section a withdrawn crew is rostered to needs a supervisor, and failing
/// equipment needs someone on shift with the qualification its work needs (a fitter for a fan), flagged like fatigue. Visible
/// in the methane scenario: fan-2a is failing and nobody on shift is a fitter.
/// </summary>
public class SkillsRulesTests
{
    private int sequence;

    private BusEvent Event<T>(string subject, string time, T payload, string source = "simulator") =>
        BusEvent.Create($"e-{++sequence:D4}", subject, SimClock.Parse(time), source, payload);

    private static CrewMember[] Crew(params string[] qualifications) =>
        [.. qualifications.Select((q, i) => new CrewMember($"p-{q}-{i}", q, 0.5))];

    private BusEvent Position(string id, string zone, CrewMember[]? members = null, string time = "T-05:00") =>
        Event(Subjects.CrewPosition, time, new CrewPosition(id, zone, members?.Length ?? 3, members));

    private BusEvent Orange(string zone) => Event(Subjects.RiskZone, "T+06:00", new RiskZone(zone, 0.9, TarpLevel.Orange, []), "safety-risk");

    private BusEvent Rising(string fan, string zone) => Event(Subjects.SensorVentVibration, "T+04:00", new VentVibration(fan, zone, "rising"));

    private ShiftRosterProposal Roster(params BusEvent[] before) =>
        Assert.Single(AgentReplay.Run(new ShiftPlanningAgent(), [.. before, Position("crew-c", "section-1", time: "T+08:00")])
            .Where(o => o.Subject == Subjects.ShiftRosterProposed)
            .Select(o => (ShiftRosterProposal)o.Payload));

    [Fact]
    public void A_failing_fan_with_nobody_on_shift_qualified_is_flagged_like_fatigue()
    {
        var vibration = Rising("fan-2a", "section-2");
        var roster = Roster(
            Position("crew-c", "section-2", Crew("supervisor", "miner", "miner")),
            Position("crew-b", "section-1", Crew("supervisor", "miner", "electrician")),
            vibration,
            Orange("section-2"));

        var gap = Assert.Single(roster.SkillGaps!);
        Assert.Equal((SkillGap.EquipmentRule, "fitter", "fan-2a", "section-2"), (gap.Rule, gap.Qualification, gap.Equipment, gap.Zone));
        Assert.Equal(["fan-2a is failing and nobody on shift is a fitter"], roster.Violations);
        Assert.Contains(vibration.Id, roster.Evidence);
    }

    [Fact]
    public void Someone_qualified_anywhere_on_shift_is_enough_whatever_their_hours()
    {
        // Act 4 keeps its point: crew-a's fitter exists (his hours are the fatigue rule's business), so the skills rule is quiet.
        var tired = new CrewMember("a-fitter", "fitter", 9.5);
        var roster = Roster(
            Position("crew-c", "section-2", Crew("supervisor", "miner")),
            Position("crew-a", "section-3", [new("a-supervisor", "supervisor", 0.5), tired]),
            Rising("fan-2a", "section-2"),
            Orange("section-2"));

        Assert.Null(roster.SkillGaps);
        Assert.Empty(roster.Violations);
    }

    [Fact]
    public void A_section_without_a_supervisor_after_the_move_is_flagged()
    {
        var alone = Roster(Position("crew-c", "section-2", Crew("miner", "miner")), Orange("section-2"));
        Assert.Equal(("supervisor", "section-1 would have no supervisor"), (alone.SkillGaps!.Single().Rule, alone.Violations.Single()));

        // A supervisor already working in the section covers it.
        var covered = Roster(
            Position("crew-c", "section-2", Crew("miner", "miner")),
            Position("crew-b", "section-1", Crew("supervisor", "miner")),
            Orange("section-2"));
        Assert.Null(covered.SkillGaps);
    }

    [Fact]
    public void Without_gaps_the_roster_reads_as_before()
    {
        var roster = Roster(Position("crew-c", "section-2", Crew("supervisor", "miner")), Orange("section-2"));

        Assert.Null(roster.SkillGaps);
        Assert.DoesNotContain("skillGaps", JsonSerializer.Serialize(roster, BahamutJson.Options), StringComparison.Ordinal);
    }

    [Fact]
    public void The_methane_roster_shows_the_gap_on_its_line_card_and_callout()
    {
        var log = File.ReadAllLines(Path.Combine(TestPaths.RepositoryRoot(), "tests", "golden", "methane-section-2.jsonl"))
            .Where(l => l.Length > 0)
            .Select(l => JsonSerializer.Deserialize<BusEvent>(l, BahamutJson.Options)!)
            .ToList();
        var roster = log.Single(e => e.Subject == Subjects.ShiftRosterProposed);

        Assert.Equal("crew-c to section-1 for the rest of the shift; flags: no fitter on shift", PlainText.Short(roster));

        var inbox = new Inbox();
        foreach (var evt in log)
        {
            inbox.Add(evt);
        }

        var card = inbox.Snapshot.Open.Single(i => i.Kind == InboxItemKind.ShiftRoster);
        Assert.Equal(("No fitter on shift for failing fan-2a", null), (card.Flag, card.Person));
        Assert.Equal(FeedTone.Warning, Feed.ToneOf(roster));

        var supervisor = new SkillGap(SkillGap.SupervisorRule, "supervisor", "section-1 would have no supervisor", Zone: "section-1");
        Assert.Equal(("no supervisor in section-1", "No supervisor in section-1"), (PlainText.SkillShort(supervisor), PlainText.SkillFlag(supervisor)));
    }
}
