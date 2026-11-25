using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Bahamut.Contracts;
using Bahamut.Presentation;
using Bahamut.Safety.Envelope;

namespace Bahamut.Tests;

/// <summary>
/// Plain language in the control room (increment 18f, <c>docs/storyboard.md</c> "On-screen language"): the rule catalogue,
/// short texts without codes, merged proposal and verdict lines, short "Needs a person" cards, the end card on confirmation.
/// </summary>
public partial class PlainLanguageTests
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

    private static FeedSnapshot FeedOf(IEnumerable<BusEvent> events)
    {
        var feed = new Feed();
        foreach (var evt in events)
        {
            feed.Add(evt);
        }

        return feed.Snapshot;
    }

    // ---- Rule catalogue -------------------------------------------------------------------------------

    [Fact]
    public void Every_safety_rule_has_a_plain_text()
    {
        string[] envelope =
        [
            .. typeof(EnvelopeRules).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.IsLiteral && f.FieldType == typeof(string) && f.Name is not (nameof(EnvelopeRules.RiskSource) or nameof(EnvelopeRules.LockSource)))
                .Select(f => (string)f.GetRawConstantValue()!),
        ];
        Assert.Equal(["E1", "E10", "E11", "E2", "E3", "E4", "E6", "E7", "E8", "E9"], envelope.Order(StringComparer.Ordinal));

        // Every rule the control room could name: the envelope's, and every rule a safety event in the golden logs carries.
        string[] fromLogs =
        [
            .. Logs.Values.SelectMany(l => l).Select(Origins.SafetyRuleOf).OfType<string>()
                .SelectMany(r => r is RuleText.AllChecks or RuleText.BookingChecks ? [r] : r.Split(' ')),
        ];
        Assert.All(envelope.Concat(fromLogs).Distinct(), rule => Assert.False(string.IsNullOrWhiteSpace(RuleText.Of(rule)), $"no plain text for rule {rule}"));
        Assert.All(envelope, rule => Assert.StartsWith("✗ ", RuleText.Badge(rule), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("E3", "section-5-ramp is adjacent to section-4 at orange", "runs next to orange section-4")]
    [InlineData("E2", "section-4 is at red", "enters red section-4")]
    [InlineData("E1", "section-3 is locked", "runs through locked section-3")]
    [InlineData("E4", "no risk assessment received yet", "cannot be checked safely")]
    [InlineData("E6", "fleet-dispatch is switched off", "its agent is switched off")]
    [InlineData("E7", "section-1 has people (crew-b)", "enters section-1, where people work")]
    [InlineData("E11", "section-4 is halted", "enters halted section-4")]
    public void A_broken_rule_names_the_zone_in_words(string rule, string detail, string expected) =>
        Assert.Equal(expected, RuleText.Of(new RuleViolation(rule, detail)));

    // ---- Short texts -------------------------------------------------------------------------------------

    [GeneratedRegex(@"\b[EX]\d+\b|-\d{4}\b|\b\d\.\d\d\b|TARP-|\bcmd\b|\[|\]")]
    private static partial Regex Code();

    [Theory]
    [InlineData(Seismic)]
    [InlineData(Methane)]
    public void Control_room_texts_carry_no_rule_ids_event_ids_or_scores(string scenario)
    {
        var feed = FeedOf(Logs[scenario]);
        var live = new[]
        {
            BusEvent.Create("s-1", Subjects.SimStatus, 0, "simulator", new SimStatus(SimState.Waiting, "x", "safety-officer", "rec-section-4-orange-sim-0007")),
            BusEvent.Create("c-1", Subjects.SimCaption, 0, "simulator", new SimCaption("Act 1: safety reflexes need no AI")),
        };

        Assert.All(feed.Entries.Select(e => e.Plain).Concat(live.Select(e => PlainText.Short(e))), text =>
        {
            Assert.DoesNotMatch(Code(), text);
            Assert.True(text.Length <= 75, $"too long for one line: {text}");
        });
        Assert.All(ActivityStream.Lines(feed.Entries), line => Assert.DoesNotMatch(Code(), line.Text));

        var inbox = new Inbox();
        foreach (var evt in Logs[scenario])
        {
            inbox.Add(evt);
        }

        Assert.All(inbox.Snapshot.Open.Concat(inbox.Snapshot.Decided), item =>
            Assert.All(new[] { item.Title, item.Why ?? "", item.Flag ?? "" }, text => Assert.DoesNotMatch(Code(), text)));
    }

    [Fact]
    public void The_main_scenario_reads_as_a_story_in_the_activity_column()
    {
        Assert.Equal(
            [
                "Safety layer: section-3 locked for 30 min after the blast",
                "Safety Risk: section-4 is yellow: blast",
                "Fleet Dispatch: Advice to truck-d's driver: load at section-2", // the blast locked its loading point (increment 26b)
                "Maintenance: Booked: service fan-4b at the shift change", // the agent books it, the envelope checks it (increment 23)
                "Safety layer: section-4 closed to autonomous trucks (seismic event)",
                "Safety Risk: section-4 is orange: blast, fan and seismic event together",
                "Safety Risk: Withdraw everyone from section-4",
                "Fleet Dispatch: Route via the ramp: rejected, runs next to orange section-4",
                "Fleet Dispatch: Route via section-1: rejected, enters section-1, where people work",
                "Fleet Dispatch: Route via the ramp and 2 more: rejected, runs through locked section-3",
                "Fleet Dispatch: Stop truck-a: approved",
                "Fleet Dispatch: No safe route for truck-a: a person takes over",
                "T. Mokoena, safety officer: Approved the withdrawal",
                "Maintenance: Repair fan-4b now, needs a fitter",
                "Shift Planning: crew-a to section-1 for the rest of the shift; flags the fitter",
                "T. Mokoena, safety officer: Rejected the maintenance work",
                "survey: Survey report: section-3 cleared for re-entry",
                "Fleet Dispatch: Route via the ramp and section-4: rejected, runs through locked section-3",
                "Fleet Dispatch: Route via the ramp and section-2: rejected, runs through locked section-3",
                "Fleet Dispatch: Route via section-1 and section-2: rejected, runs through locked section-3",
                "Fleet Dispatch: Stop truck-c: approved",
                "Fleet Dispatch: No safe route for truck-c: a person takes over",
                "presenter: Fleet Dispatch switched off",
                // Act 6 (increment 37): the fan reading ages out, the blast window ends, a person switches dispatch back on.
                "Safety Risk: section-4 is yellow: blast and seismic event together",
                "Safety layer: section-3 open again after the blast",
                "presenter: Fleet Dispatch switched back on",
                "Fleet Dispatch: Route via the ramp to section-2: approved",
                "Fleet Dispatch: Route via the ramp and section-4: rejected, enters halted section-4",
                "Fleet Dispatch: Route via the ramp and section-2 to section-3: approved",
                "Safety layer: section-4 open to autonomous trucks again (quiet for 30 min)",
                "Safety Risk: section-4 is green again",
                "Safety layer: Route via the ramp to crusher: approved", // truck-a's first autonomous load
                "Fleet Dispatch: Advice to truck-d's driver: load at section-1",
                "Safety layer: Route via section-4 and the ramp to crusher: approved", // truck-c's
                "Safety layer: Route via the ramp to section-2: approved",
            ],
            ActivityStream.Lines(FeedOf(Logs[Seismic]).Entries).Reverse().Select(l => $"{l.Entry.By}: {l.Text}"));
    }

    // ---- Proposal and verdict as one line ----------------------------------------------------------------

    [Fact]
    public void A_proposal_shows_alone_until_its_verdict_completes_the_line()
    {
        var log = Logs[Seismic];
        var proposal = log.Single(e => e.Id == "fleet-dispatch-0002");
        var verdict = log.Single(e => e.Id == "safety-envelope-0003");
        var upToProposal = log.TakeWhile(e => e.Id != proposal.Id).Append(proposal).ToList();

        var before = ActivityStream.Lines(FeedOf(upToProposal).Entries)[0];
        Assert.Equal(("fleet-dispatch-0002", "Route via the ramp to section-2", (FeedEntry?)null), (before.Entry.Id, before.Text, before.Verdict));

        var lines = ActivityStream.Lines(FeedOf([.. upToProposal, verdict]).Entries);
        var after = lines[0];
        Assert.Equal(("fleet-dispatch-0002", "Route via the ramp: rejected, runs next to orange section-4"), (after.Entry.Id, after.Text));
        Assert.Equal(["fleet-dispatch-0002", "safety-envelope-0003"], after.Ids);
        Assert.Equal((FeedTone.Warning, "E3"), (after.Tone, after.Rule));
        Assert.DoesNotContain(lines, l => l.Entry.Id == verdict.Id); // no line of its own
    }

    // ---- Needs a person ----------------------------------------------------------------------------------

    [Fact]
    public void Cards_say_the_action_why_and_at_most_one_flag()
    {
        var inbox = new Inbox();
        foreach (var evt in Logs[Seismic])
        {
            inbox.Add(evt);
        }

        var items = inbox.Snapshot.Open.Concat(inbox.Snapshot.Decided).ToDictionary(i => i.Id);
        Assert.Equal(
            ("Withdraw crew-a from section-4", "section-4 is orange: blast, fan and seismic event together", (string?)null),
            (items["rec-section-4-orange-sim-0007"].Title, items["rec-section-4-orange-sim-0007"].Why, items["rec-section-4-orange-sim-0007"].Flag));
        Assert.Equal(
            ("Repair fan-4b in section-4 now", "section-4 is empty and closed anyway; the work needs a fitter", "Fitter would work 10 h 35 min (limit 10 h)"),
            (items["maint-fan-4b-crew-sim-0001"].Title, items["maint-fan-4b-crew-sim-0001"].Why, items["maint-fan-4b-crew-sim-0001"].Flag));
        Assert.Equal(
            ("Move crew-a to section-1 for the rest of the shift", "Fitter would work 10 h 35 min (limit 10 h)"),
            (items["roster-crew-a-crew-sim-0001"].Title, items["roster-crew-a-crew-sim-0001"].Flag));
        Assert.Equal(
            ("truck-a waits safely at the decline", "No agent drives it; a person dispatches it by hand", "Fleet Dispatch"),
            (items["dispatch-truck-a-fleet-sim-0011"].Title, items["dispatch-truck-a-fleet-sim-0011"].Why, items["dispatch-truck-a-fleet-sim-0011"].By));
        Assert.Equal(
            ("truck-c waits safely at the crusher", "Fleet Dispatch found no safe route for truck-c"),
            (items["rec-truck-c-manual-safety-envelope-0010"].Title, items["rec-truck-c-manual-safety-envelope-0010"].Why));
    }

    // ---- End card on confirmation ------------------------------------------------------------------------

    [Fact]
    public void The_end_card_waits_for_the_presenter()
    {
        var summary = new SummaryToggle();
        var act = new MapCaption("Act 5: without agents, the safety layer still protects", SimClock.Parse("T+20:30"));
        var card = new MapCaption("End of the show", SimClock.Parse("T+23:00"), ["One.", "Two."]);

        summary.Toggle(act); // nothing to show yet
        Assert.False(SummaryToggle.IsReady(act));
        Assert.False(summary.IsShown(act));

        Assert.True(SummaryToggle.IsReady(card));
        Assert.False(summary.IsShown(card)); // the script's end card alone shows nothing
        summary.Toggle(card);
        Assert.True(summary.IsShown(card));
        summary.Toggle(card);
        Assert.False(summary.IsShown(card));

        // A new run's end card waits for the presenter again.
        summary.Toggle(card);
        Assert.False(summary.IsShown(card with { SimTimeMs = card.SimTimeMs + 1 }));
    }
}
