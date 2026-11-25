using System.Text.Json;
using System.Text.RegularExpressions;
using Bahamut.Contracts;
using Bahamut.Presentation;
using Bahamut.Safety.Envelope;

namespace Bahamut.Tests;

/// <summary>
/// Increment 23, Maintenance at L3: the agent books the routine window itself, the safety envelope checks the booking (E4, E6,
/// E8-E10), a person can cancel it in Q&amp;A mode, and the control room shows it as one line with a callout, never as a card.
/// </summary>
public partial class MaintenanceBookingTests
{
    private static readonly long ShiftChange = SimClock.Parse("T+08:00:00");

    private static MaintenanceWindow Booking(string zone = "section-4", long? start = null, string agent = "maintenance") =>
        new("maint-fan-4b-sim-0006", agent, "0.3.0", "fan-4b", zone, "fitter", start ?? ShiftChange, (start ?? ShiftChange) + SimClock.Minutes(120),
            false, "vibration on fan-4b is rising", DecisionType.Autonomous, ["sim-0006"], "hash");

    private static EnvelopeState Rated(TarpLevel level = TarpLevel.Yellow, string zone = "section-4") =>
        EnvelopeState.Initial with { RiskLevels = EnvelopeState.Initial.RiskLevels.SetItem(zone, level), RiskFeedSeen = true };

    private static readonly long Now = SimClock.Parse("T+11:30");

    // ---- The envelope's maintenance rules ----------------------------------------------------------------------

    [Fact]
    public void A_routine_window_in_a_yellow_zone_is_booked_even_while_the_crew_works_there_until_the_shift_change()
    {
        var state = Rated() with { Crews = EnvelopeState.Initial.Crews.SetItem("crew-a", new CrewPosition("crew-a", "section-4", 6)) };

        Assert.Empty(EnvelopeRules.CheckBooking(state, Booking(), Now));
    }

    [Fact]
    public void A_booking_in_a_locked_or_orange_zone_or_with_people_there_during_the_window_is_rejected()
    {
        var locked = Rated() with { LockedZones = EnvelopeState.Initial.LockedZones.Add("section-4") };
        Assert.Equal(["E8"], EnvelopeRules.CheckBooking(locked, Booking(), Now).Select(v => v.Rule));
        Assert.Equal(["E9"], EnvelopeRules.CheckBooking(Rated(TarpLevel.Orange), Booking(), Now).Select(v => v.Rule));
        Assert.Equal(["E9"], EnvelopeRules.CheckBooking(Rated(TarpLevel.Red), Booking(), Now).Select(v => v.Rule));

        // People there now whose shift is still on when the window starts.
        var crewed = Rated() with { Crews = EnvelopeState.Initial.Crews.SetItem("crew-a", new CrewPosition("crew-a", "section-4", 6)) };
        var soon = EnvelopeRules.CheckBooking(crewed, Booking(start: SimClock.Parse("T+01:00:00")), Now);
        Assert.Equal(("E10", "section-4 has people during the window (crew-a)"), (soon.Single().Rule, soon.Single().Detail));
    }

    [Fact]
    public void A_booking_is_rejected_when_its_agent_is_off_or_the_risk_levels_cannot_be_trusted()
    {
        var off = Rated() with { SwitchedOff = EnvelopeState.Initial.SwitchedOff.Add("maintenance") };
        Assert.Equal(["E6"], EnvelopeRules.CheckBooking(off, Booking(), Now).Select(v => v.Rule));
        Assert.Equal(["E6"], EnvelopeRules.CheckBooking(Rated() with { AgentsOff = true }, Booking(), Now).Select(v => v.Rule));
        Assert.Equal(["E4"], EnvelopeRules.CheckBooking(EnvelopeState.Initial, Booking(), Now).Select(v => v.Rule)); // no risk levels yet
        Assert.Equal(["E4"], EnvelopeRules.CheckBooking(Rated() with { SwitchedOff = EnvelopeState.Initial.SwitchedOff.Add(EnvelopeRules.RiskSource) }, Booking(), Now).Select(v => v.Rule));
        Assert.Equal(["E4"], EnvelopeRules.CheckBooking(Rated(), Booking(zone: "section-9"), Now).Select(v => v.Rule));
    }

    [Fact]
    public void The_envelope_books_an_approved_window_and_leaves_windows_a_person_decides_alone()
    {
        var proposal = BusEvent.Create("maintenance-0001", Subjects.MaintenanceWindowProposed, Now, "maintenance", Booking());
        var (_, outputs) = EnvelopeRules.Apply(Rated(), proposal);
        Assert.Equal([Subjects.MaintenanceVerdict, Subjects.MaintenanceWindowBooked], outputs.Select(o => o.Subject));
        Assert.Equal(JsonSerializer.Serialize(Booking(), BahamutJson.Options), JsonSerializer.Serialize(outputs[1].Payload, BahamutJson.Options)); // unchanged

        var (_, rejected) = EnvelopeRules.Apply(Rated(TarpLevel.Orange), proposal);
        var verdict = (MaintenanceVerdict)Assert.Single(rejected).Payload;
        Assert.Equal((false, "E9"), (verdict.Approved, verdict.Violations.Single().Rule));

        var forAPerson = BusEvent.Create("maintenance-0002", Subjects.MaintenanceWindowProposed, Now, "maintenance", Booking() with { DecisionType = DecisionType.HumanDecision });
        Assert.Empty(EnvelopeRules.Apply(Rated(), forAPerson).Outputs);
    }

    // ---- A person's cancel-booking ----------------------------------------------------------------------------

    [Fact]
    public void Cancel_booking_counts_only_from_a_person_and_names_the_booking()
    {
        BusEvent Command(HumanCommand command, string source = "presenter-panel") => BusEvent.Create("c-1", Subjects.HumanCommand, Now, source, command);

        Assert.NotNull(HumanCommand.FromPerson(Command(new HumanCommand(HumanCommand.CancelBooking, "safety-officer", Item: "maint-fan-4b-sim-0006"))));
        Assert.Null(HumanCommand.FromPerson(Command(new HumanCommand(HumanCommand.CancelBooking, "safety-officer"))));                // nothing named
        Assert.Null(HumanCommand.FromPerson(Command(new HumanCommand(HumanCommand.CancelBooking, "safety-officer", Item: "x"), "maintenance")));
        Assert.Null(HumanCommand.FromPerson(Command(new HumanCommand(HumanCommand.StopWork, "safety-officer", "section-4", Item: "x")))); // only cancel names an item

        // The item is left out of the JSON when there is none, so earlier commands read as before.
        Assert.DoesNotContain("item", JsonSerializer.Serialize(new HumanCommand(HumanCommand.StopWork, "safety-officer", "section-4"), BahamutJson.Options), StringComparison.Ordinal);
        var panel = new LiveControl().PersonCommand(SignedIn.SafetyOfficer, HumanCommand.CancelBooking, item: "maint-fan-4b-sim-0006")!.Read<HumanCommand>();
        Assert.Equal(("safety-officer", "maint-fan-4b-sim-0006", null), (panel.Role, panel.Item, panel.Zone));
    }

    // ---- The control room -------------------------------------------------------------------------------------

    private static IReadOnlyList<BusEvent> Golden() =>
        [.. File.ReadAllLines(Path.Combine(TestPaths.RepositoryRoot(), "tests", "golden", "seismic-after-blast.jsonl"))
            .Where(l => l.Length > 0)
            .Select(l => JsonSerializer.Deserialize<BusEvent>(l, BahamutJson.Options)!)];

    private static readonly BusEvent CancelEvent = BusEvent.Create("presenter-panel-0001", Subjects.HumanCommand, SimClock.Parse("T+24:00"), "presenter-panel",
        new HumanCommand(HumanCommand.CancelBooking, "safety-officer", Item: "maint-fan-4b-sim-0006"));

    [Fact]
    public void The_booking_is_one_line_with_its_verdict_and_a_callout_at_the_fan()
    {
        var feed = new Feed();
        var map = new MineMap();
        foreach (var evt in Golden().TakeWhile(e => e.Id != "sim-0007"))
        {
            feed.Add(evt);
            map.Add(evt);
        }

        var line = ActivityStream.Lines(feed.Snapshot.Entries).Single(l => l.Entry.Id == "maintenance-0001");
        Assert.Equal(("Booked: service fan-4b at the shift change", "safety-envelope-0001", "E8–E10"), (line.Text, line.Verdict?.Id, line.Rule));
        Assert.True(Ask.IsBooking(line));
        Assert.False(line.Entry.NeedsDecision);
        Assert.Equal(["Why did the agent book this?", Ask.WhatIsThisBasedOn, "What happens if a person cancels it?"], Ask.PresetsFor(line));
        Assert.StartsWith("Nobody needs to approve it", Ask.EffectOf(line.Entry), StringComparison.Ordinal);

        var callout = map.Snapshot.Callouts.Single(c => c.Kind == CalloutKind.Maintenance);
        Assert.Equal(["Maintenance · fan-4b", "booked for the shift change", "T+08:00:00 to T+10:00:00"], callout.Lines);
    }

    [Fact]
    public void A_cancel_replaces_the_callout_and_builds_on_the_booking()
    {
        var feed = new Feed();
        var map = new MineMap();
        foreach (var evt in Golden().Where(e => e.Subject != Subjects.HumanDecision || e.Id != "sim-0009").Append(CancelEvent))
        {
            feed.Add(evt);
            map.Add(evt);
        }

        var cancel = feed.Snapshot.Entries.Single(e => e.Id == CancelEvent.Id);
        Assert.Equal(("Cancelled Maintenance's booking", "maint-fan-4b-sim-0006"), (cancel.Plain, cancel.Decides));
        Assert.Contains("maintenance-0001", FeedFocus.ChainOf(feed.Snapshot.Entries, cancel.Id));
        Assert.Equal(["Maintenance · fan-4b", "booking cancelled", "by the safety officer"], map.Snapshot.Callouts.Single(c => c.Kind == CalloutKind.Maintenance).Lines);
    }

    [Fact]
    public void A_rejected_booking_reads_in_plain_words()
    {
        var verdict = BusEvent.Create("safety-envelope-0001", Subjects.MaintenanceVerdict, Now, "safety-envelope",
            new MaintenanceVerdict("maint-fan-4b-sim-0006", "fan-4b", "section-4", ShiftChange, false, [new RuleViolation("E9", "section-4 is at orange")]));
        var people = verdict with
        {
            Payload = JsonSerializer.SerializeToElement(new MaintenanceVerdict("m", "fan-4b", "section-4", SimClock.Parse("T+01:00:00"), false, [new RuleViolation("E10", "section-4 has people during the window (crew-a)")]), BahamutJson.Options),
        };

        Assert.Equal("Service fan-4b at the shift change: not booked, section-4 is orange", PlainText.Short(verdict));
        Assert.Equal("Service fan-4b at T+01:00:00: not booked, people work in section-4 during the window", PlainText.Short(people));
        Assert.Equal("E9", Origins.SafetyRuleOf(verdict));
        Assert.Equal(FeedTone.Warning, Feed.ToneOf(verdict));
        Assert.All(new[] { PlainText.Short(verdict), PlainText.Short(people), PlainText.Short(CancelEvent) }, text => Assert.DoesNotMatch(Code(), text));
        Assert.All(new[] { EnvelopeRules.E8, EnvelopeRules.E9, EnvelopeRules.E10, RuleText.BookingChecks }, rule => Assert.NotNull(RuleText.Of(rule)));
    }

    [Fact]
    public void Cancel_booking_is_a_QandA_control() =>
        Assert.Equal((false, true), (ModeControls.For(ControlRoomMode.Show).CancelBooking, ModeControls.For(ControlRoomMode.QandA).CancelBooking));

    /// <summary>The control room's code pattern (<see cref="PlainLanguageTests"/>): rule ids, event ids, scores.</summary>
    [GeneratedRegex(@"\b[EX]\d+\b|-\d{4}\b|\b\d\.\d\d\b|TARP-|\bcmd\b|\[|\]")]
    private static partial Regex Code();
}
