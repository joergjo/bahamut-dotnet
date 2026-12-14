using System.Text.Json;
using Bahamut.Contracts;
using Bahamut.Presentation;
using Bahamut.Scenario;

namespace Bahamut.Tests;

/// <summary>Agent provenance, model text, map callouts and verdicts (increment 18c), pinned against both golden logs.</summary>
public class ProvenanceTests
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

    private static IReadOnlyList<FeedEntry> FeedOf(string scenario) =>
        [.. Logs[scenario].Where(e => e.Subject != Subjects.SimTick).Select((e, i) => Feed.ToEntry(i + 1, e))];

    private static MapSnapshot MapAt(string scenario, string time)
    {
        var map = new MineMap();
        foreach (var evt in Logs[scenario].Where(e => e.SimTimeMs <= SimClock.Parse(time)))
        {
            map.Add(evt);
        }

        // The golden logs hold no ticks; one moves the clock to the time asked for, as the live simulator's ticks do.
        map.Add(BusEvent.Create("tick-probe", Subjects.SimTick, SimClock.Parse(time), ScenarioCompiler.Source, new { }));
        return map.Snapshot;
    }

    // One line per callout and proposal: what the map shows, and whether it is still fresh.
    private static string[] Describe(MapSnapshot map) =>
    [
        .. map.Callouts.Select(c => $"{c.Id} {c.Kind} {c.Zone} {Fresh(map, c.SimTimeMs)}: {string.Join(" / ", c.Lines)}".Replace(' ', ' ')),
        .. map.Proposals.Select(p => $"{p.EventId} {p.By} {string.Join('>', p.Route)} {Fresh(map, p.SimTimeMs)}: {p.VerdictText}"),
    ];

    private static string Fresh(MapSnapshot map, long simTimeMs) => map.IsFresh(simTimeMs) ? "fresh" : "old";

    // ---- Provenance ----------------------------------------------------------------------------------

    [Theory]
    [InlineData(Seismic)]
    [InlineData(Methane)]
    public void Every_subject_in_the_golden_logs_has_its_provenance(string scenario)
    {
        var expected = new Dictionary<string, Provenance>
        {
            ["crew.position"] = Provenance.World,
            ["fleet.state"] = Provenance.World,
            ["blast.fired"] = Provenance.World,
            ["sensor.seismic"] = Provenance.World,
            ["sensor.vent.vibration"] = Provenance.World,
            ["sensor.gas"] = Provenance.World,
            ["sensor.proximity"] = Provenance.World,
            ["survey.report"] = Provenance.World,
            ["zone.lock"] = Provenance.SafetyLayer,
            ["fleet.halt"] = Provenance.SafetyLayer,
            ["fleet.halt.lifted"] = Provenance.SafetyLayer,
            ["envelope.verdict"] = Provenance.SafetyLayer,
            ["fleet.cmd.approved"] = Provenance.SafetyLayer,
            ["envelope.maint.verdict"] = Provenance.SafetyLayer,
            ["maint.window.booked"] = Provenance.SafetyLayer,
            ["maint.window.withdrawn"] = Provenance.SafetyLayer,
            ["risk.zone"] = Provenance.Agent,
            ["risk.recommendation"] = Provenance.Agent,
            ["fleet.cmd.proposed"] = Provenance.Agent,
            ["fleet.recommendation"] = Provenance.Agent,
            ["fleet.advice"] = Provenance.Agent,
            ["maint.window.proposed"] = Provenance.Agent,
            ["shift.roster.proposed"] = Provenance.Agent,
            ["human.decision"] = Provenance.Person,
            ["control.killswitch.fleet-dispatch"] = Provenance.Person,
        };

        var feed = FeedOf(scenario);
        Assert.All(feed, e => Assert.True(expected.ContainsKey(e.Subject), $"no expected provenance for {e.Subject}"));
        // A haul-cycle leg (increment 26a) is the fleet's own proposal: the world, not an agent.
        Assert.All(feed, e => Assert.Equal(e.Source == FleetSimulator.ComponentName ? Provenance.World : expected[e.Subject], e.Provenance));

        // Agents by name, the safety layer by its rule, people by their role.
        Assert.All(feed.Where(e => e.Provenance == Provenance.Agent), e => Assert.Equal(Origins.AgentDisplayName(e.Source), e.By));
        Assert.All(feed.Where(e => e.Provenance == Provenance.SafetyLayer), e => Assert.Equal(("Safety layer", true), (e.By, e.Rule is { Length: > 0 })));
        Assert.All(feed.Where(e => e.Provenance != Provenance.SafetyLayer), e => Assert.Null(e.Rule));
        Assert.All(feed.Where(e => e.Subject == "human.decision"), e => Assert.Equal("T. Mokoena, safety officer", e.By));
    }

    [Fact]
    public void Safety_layer_entries_name_the_rule_behind_them()
    {
        string[] Rules(string scenario) => [.. FeedOf(scenario).Where(e => e.Provenance == Provenance.SafetyLayer).Select(e => $"{e.Id} {e.Rule}")];

        Assert.Equal(
            [
                "exclusion-zone-0001 X1", // blast lock on section-3
                "safety-envelope-0001 E8–E10", // act 2: Maintenance's booking passes the maintenance rules (increment 23)
                "safety-envelope-0002 E8–E10",
                "exclusion-zone-0002 X2", // seismic halt in section-4
                "safety-envelope-0003 E3", // act 3: the ramp route
                "safety-envelope-0004 E7", // via section-1, where crew-b works (increment 19)
                "safety-envelope-0005 E1 E2 E3 E7 E11", // the long way through section-4 (halted, increment 37) and section-3
                "safety-envelope-0006 E1–E6", // the stop at the decline
                "safety-envelope-0007 E1–E6",
                "safety-envelope-0008 E1 E2 E3 E11", // act 5: truck-c's routes into locked section-3
                "safety-envelope-0009 E1 E3",
                "safety-envelope-0010 E1 E3 E7",
                "safety-envelope-0011 E1–E6", // the stop at the crusher
                "safety-envelope-0012 E1–E6",
                "exclusion-zone-0003 X1", // re-entry window elapsed
                "safety-envelope-0013 E1–E6", // act 6: truck-a to section-2 (increment 37)
                "safety-envelope-0014 E1–E6",
                "safety-envelope-0015 E11", // truck-c through halted section-4
                "safety-envelope-0016 E1–E6", // truck-c via the ramp and section-2
                "safety-envelope-0017 E1–E6",
                "exclusion-zone-0004 X5", // seismic halt lifted
                "safety-envelope-0018 E1–E6", // the haul-cycle legs: truck-a loaded, truck-c loaded, truck-a back to section-2
                "safety-envelope-0019 E1–E6",
                "safety-envelope-0020 E1–E6",
                "safety-envelope-0021 E1–E6",
                "safety-envelope-0022 E1–E6",
                "safety-envelope-0023 E1–E6",
            ],
            Rules(Seismic));
        Assert.Equal(
            [
                "safety-envelope-0001 E8–E10", // fan-2a's window booked (increment 23)
                "safety-envelope-0002 E8–E10",
                "safety-envelope-0003 E1–E6",
                "safety-envelope-0004 E1–E6",
                "exclusion-zone-0001 X4", // gas lock
                "exclusion-zone-0002 X4", // gas halt
                "safety-envelope-0005 E8", // fan-2a's booking withdrawn: section-2 is locked (increment 34)
                "exclusion-zone-0003 X4", // gas lock released
                "exclusion-zone-0004 X5", // gas halt lifted
                "exclusion-zone-0005 X6", // proximity alert halts truck-a on the ramp (increment 25)
                "exclusion-zone-0006 X5", // truck-a's halt lifted after 5 min without an alert
                "safety-envelope-0006 E1–E6", // dispatch sends truck-a on once the halt is lifted
                "safety-envelope-0007 E1–E6",
                "safety-envelope-0008 E1–E6", // truck-a's haul-cycle legs: to the crusher at T+39:00, back at T+1:04:00 (increment 26a)
                "safety-envelope-0009 E1–E6",
                "safety-envelope-0010 E1–E6",
                "safety-envelope-0011 E1–E6",
            ],
            Rules(Methane));
    }

    [Fact]
    public void People_are_labelled_by_their_role()
    {
        var kill = Feed.ToEntry(1, Logs[Seismic].Single(e => e.Id == "sim-0011"));
        Assert.Equal((Provenance.Person, Origins.Presenter), (kill.Provenance, kill.By));

        var byHand = Feed.ToEntry(2, BusEvent.Create("inbox-1", Subjects.FleetCommandProposed, 0, "web", new FleetCommand("cmd-1", "truck-a", ["decline", "section-1"], FleetCommand.Controller, "by hand", [])));
        Assert.Equal((Provenance.Person, "controller"), (byHand.Provenance, byHand.By));

        var status = Feed.ToEntry(3, BusEvent.Create("s-1", Subjects.SimStatus, 0, "simulator", new SimStatus(SimState.Running)));
        Assert.Equal(Provenance.World, status.Provenance);
    }

    [Fact]
    public void Model_text_is_labelled_with_model_and_prompt_and_template_text_as_template()
    {
        var model = new Rationale("Withdraw now.", "gemma4:26b", "sha256:x", "safety-risk/v2");
        var template = model with { Model = "template" };

        Assert.Equal((false, "written by gemma4:26b · prompt safety-risk/v2"), (ModelText.IsTemplate(model), ModelText.Label(model)));
        Assert.Equal((true, "template text, no model · prompt safety-risk/v2"), (ModelText.IsTemplate(template), ModelText.Label(template)));
        Assert.Equal("written by gemma4:26b · unversioned prompt", ModelText.Label(model with { PromptVersion = null }));

        // The golden logs run without a model: every rationale there is template text.
        Assert.All(FeedOf(Seismic).Select(e => e.Rationale).OfType<Rationale>(), r => Assert.True(ModelText.IsTemplate(r)));
    }

    [Fact]
    public void Inbox_items_come_from_agents_and_a_waiting_truck_names_the_agent_that_stopped_it()
    {
        var inbox = new Inbox();
        foreach (var evt in Logs[Seismic])
        {
            inbox.Add(evt);
        }

        var snapshot = inbox.Snapshot;
        var items = snapshot.Open.Concat(snapshot.Decided).ToList();
        Assert.All(items, i => Assert.Equal((Provenance.Agent, Origins.AgentDisplayName(i.Agent)), (i.Provenance, i.By)));
        var dispatch = items.Where(i => i.Kind == InboxItemKind.DispatchTruck).ToList();
        Assert.Equal(2, dispatch.Count); // truck-a and truck-c after the kill switch
        Assert.All(dispatch, i => Assert.Equal("Fleet Dispatch", i.By)); // it stopped both (increment 22a), not "fleet-sim"
    }

    // ---- What an activity builds on ------------------------------------------------------------------

    [Fact]
    public void An_activity_shows_the_outputs_it_builds_on_and_how_many_world_events()
    {
        var feed = FeedOf(Seismic);
        string Of(string id)
        {
            var (outputs, world) = ActivityStream.BuildsOn(feed, feed.Single(e => e.Id == id));
            return $"{string.Join(", ", outputs.Select(o => $"{o.By} {o.Id}"))} + {world}";
        }

        Assert.Equal(" + 4", Of("safety-risk-0002")); // fused seismic, fan, blast and crew
        Assert.Equal("Safety Risk safety-risk-0002 + 0", Of("fleet-dispatch-0002"));
        Assert.Equal("Safety Risk safety-risk-0002, Safety layer safety-envelope-0003 + 0", Of("fleet-dispatch-0003"));
        Assert.Equal("Safety Risk safety-risk-0002 + 2", Of("shift-planning-0001"));
        Assert.Equal(" + 0", Of("exclusion-zone-0002"));
    }

    // ---- Map callouts and verdicts ---------------------------------------------------------------------

    [Fact]
    public void Main_scenario_callouts_appear_at_their_zones_and_fade()
    {
        Assert.Equal(
            ["safety-risk-0001 Risk section-4 fresh: Safety Risk · yellow / from: blast section-3, / crew-a (6)"],
            Describe(MapAt(Seismic, "T+00:00")));

        // Five simulated minutes later it is old: hidden until the zone is hovered or the chain selected.
        Assert.Equal(
            ["safety-risk-0001 Risk section-4 old: Safety Risk · yellow / from: blast section-3, / crew-a (6)"],
            Describe(MapAt(Seismic, "T+05:00")));

        // Act 3: Safety Risk fuses four pieces of evidence; Fleet Dispatch proposes three routes, the envelope rejects each
        // (E3, E7, E1), and dispatch stops truck-a at the decline (increment 19).
        Assert.Equal(
            [
                "safety-envelope-0002 Maintenance section-4 fresh: Maintenance · fan-4b / booked for the shift change / T+08:00:00 to T+10:00:00",
                "safety-risk-0002 Risk section-4 fresh: Safety Risk · orange / from: seismic M1.8, / fan-4b vibration, / blast section-3, crew-a (6)",
                "fleet-dispatch-0002 Fleet Dispatch decline>section-5-ramp>section-2 fresh: ✗ next to orange zone",
                "fleet-dispatch-0003 Fleet Dispatch decline>section-1>section-2 fresh: ✗ into zone with people",
                "fleet-dispatch-0004 Fleet Dispatch decline>section-5-ramp>section-4>section-3>section-2 fresh: ✗ through locked zone",
                "fleet-dispatch-0005 Fleet Dispatch decline fresh: ✓ approved",
            ],
            Describe(MapAt(Seismic, "T+12:00")));

        // Act 4: the window is brought forward (it replaces the earlier callout) and crew-a's roster is flagged.
        Assert.Equal(
            [
                "safety-risk-0002 Risk section-4 fresh: Safety Risk · orange / from: seismic M1.8, / fan-4b vibration, / blast section-3, crew-a (6)",
                "maintenance-0002 Maintenance section-4 fresh: Maintenance · fan-4b / repair now, needs a fitter / T+00:15:00 to T+02:15:00",
                "shift-planning-0001 Roster section-1 fresh: Shift Planning · crew-a / section-4 → section-1 / flag: fitter would work 10 h 35 min",
                "fleet-dispatch-0002 Fleet Dispatch decline>section-5-ramp>section-2 fresh: ✗ next to orange zone",
                "fleet-dispatch-0003 Fleet Dispatch decline>section-1>section-2 fresh: ✗ into zone with people",
                "fleet-dispatch-0004 Fleet Dispatch decline>section-5-ramp>section-4>section-3>section-2 fresh: ✗ through locked zone",
                "fleet-dispatch-0005 Fleet Dispatch decline fresh: ✓ approved",
            ],
            Describe(MapAt(Seismic, "T+15:00")));

        // Act 4, second gate: the safety officer's rejection replaces the repair's callout at the fan (increment 18e).
        Assert.Contains(
            "sim-0009 Maintenance section-4 fresh: Maintenance · fan-4b / repair rejected / by the safety officer",
            Describe(MapAt(Seismic, "T+16:00")));

        // Act 5: Fleet Dispatch sends truck-c into locked section-3 after the wrong survey report; every route is rejected,
        // then it stops truck-c at the crusher. Everything from before is old by then.
        Assert.Equal(
            [
                "fleet-dispatch-0007 Fleet Dispatch crusher>decline>section-5-ramp>section-4>section-3 fresh: ✗ through locked zone",
                "fleet-dispatch-0008 Fleet Dispatch crusher>decline>section-5-ramp>section-2>section-3 fresh: ✗ through locked zone",
                "fleet-dispatch-0009 Fleet Dispatch crusher>decline>section-1>section-2>section-3 fresh: ✗ through locked zone",
                "fleet-dispatch-0010 Fleet Dispatch crusher fresh: ✓ approved",
            ],
            Describe(MapAt(Seismic, "T+21:00")).Where(line => !line.Contains(" old: ", StringComparison.Ordinal)));

        // Five minutes after that everything is old, and nothing new appears until act 6 (the kill switch is no agent output).
        Assert.All(Describe(MapAt(Seismic, "T+26:00")), line => Assert.Contains(" old: ", line, StringComparison.Ordinal));
        Assert.Equal(Describe(MapAt(Seismic, "T+26:00")).Length, Describe(MapAt(Seismic, "T+30:00")).Length);

        // Act 6 (increment 37): section-4 back to yellow at T+27:00, and Fleet Dispatch's routes for truck-a and truck-c, are the
        // only fresh callouts.
        Assert.Equal(
            ["fleet-dispatch-0012", "fleet-dispatch-0013", "fleet-dispatch-0014", "safety-risk-0004"],
            Describe(MapAt(Seismic, "T+31:00")).Where(line => !line.Contains(" old: ", StringComparison.Ordinal)).Select(line => line.Split(' ')[0]).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Methane_callouts_follow_the_gas_and_the_level()
    {
        Assert.Empty(Describe(MapAt(Methane, "T+00:00")));
        Assert.Equal(
            [
                "safety-envelope-0002 Maintenance section-2 fresh: Maintenance · fan-2a / booked for the shift change / T+08:00:00 to T+10:00:00",
                "safety-risk-0002 Risk section-2 fresh: Safety Risk · orange / from: fan-2a vibration, / methane 0.6%, crew-c (3)",
                "fleet-dispatch-0001 Fleet Dispatch crusher>decline>section-5-ramp>section-4 fresh: ✓ approved",
            ],
            Describe(MapAt(Methane, "T+06:00")));
        Assert.Equal(
            [
                // The lock withdraws fan-2a's booking (increment 34); the window Maintenance then hands to a person keeps this callout.
                "shift-planning-0001 Roster section-1 fresh: Shift Planning · crew-c / section-2 → section-1 / flag: no fitter on shift",
                "safety-envelope-0005 Maintenance section-2 fresh: Maintenance · fan-2a / booking withdrawn / by the safety layer",
                "safety-risk-0005 Risk section-2 fresh: Safety Risk · orange / from: fan-2a vibration, / methane 1.3%",
                "fleet-dispatch-0001 Fleet Dispatch crusher>decline>section-5-ramp>section-4 fresh: ✓ approved",
            ],
            Describe(MapAt(Methane, "T+10:00")));
        Assert.Equal(
            [
                "shift-planning-0001 Roster section-1 old: Shift Planning · crew-c / section-2 → section-1 / flag: no fitter on shift",
                "safety-envelope-0005 Maintenance section-2 old: Maintenance · fan-2a / booking withdrawn / by the safety layer",
                "safety-risk-0006 Risk section-2 fresh: Safety Risk · green / from: fan-2a vibration",
                "fleet-dispatch-0001 Fleet Dispatch crusher>decline>section-5-ramp>section-4 old: ✓ approved",
            ],
            Describe(MapAt(Methane, "T+15:00")));
    }

    [Fact]
    public void A_proposal_waits_for_its_verdict_and_names_the_broken_rules()
    {
        var events = Logs[Seismic];
        var map = new MineMap();
        foreach (var evt in events.TakeWhile(e => e.Id != "safety-envelope-0003"))
        {
            map.Add(evt);
        }

        var pending = Assert.Single(map.Snapshot.Proposals);
        Assert.Equal((RouteVerdict.Pending, (string?)null, "waiting for the safety layer", Provenance.Agent), (pending.Verdict, pending.VerdictEventId, pending.VerdictText, pending.Provenance));

        map.Add(events.Single(e => e.Id == "safety-envelope-0003"));
        var rejected = Assert.Single(map.Snapshot.Proposals);
        Assert.Equal((RouteVerdict.Rejected, "safety-envelope-0003", "✗ next to orange zone"), (rejected.Verdict, rejected.VerdictEventId, rejected.VerdictText));
        Assert.Equal(["E3"], rejected.Rules);
    }

    [Fact]
    public void The_evidence_of_the_withdrawal_has_a_place_on_the_map()
    {
        var feed = FeedOf(Seismic);
        var chain = FeedFocus.ChainOf(feed, "safety-risk-0003");
        var map = MapAt(Seismic, "T+12:00");

        var marks = chain.Order(StringComparer.Ordinal).Select(id => map.Marks[id]).Select(m => $"{m.Id} {m.Kind} {m.Zone} {m.Glyph}");
        Assert.Equal(["sim-0001 Crew section-4 P", "sim-0005 Blast section-3 B", "sim-0006 Vibration section-4 F", "sim-0007 Seismic section-4 S"], marks);
        Assert.All(chain.Select(id => MapLayout.MarkPoint(map.Marks[id])), p => Assert.True(p.X is > 0 and < MapLayout.Width && p.Y is > MapLayout.Surface and < MapLayout.Height));
    }

    [Fact]
    public void Callouts_fit_between_the_surface_and_the_map_edge_without_covering_zones()
    {
        var tallest = MapLayout.CalloutHeight(1 + MapCallout.MaxDetailLines);
        foreach (var zone in MineLayout.Zones)
        {
            foreach (var above in new[] { true, false })
            {
                var at = MapLayout.CalloutAt(zone, above, tallest, 0);
                Assert.True(at.X >= 0 && at.X + MapLayout.CalloutWidth <= MapLayout.Width, $"{zone} callout leaves the map sideways");
                Assert.True(at.Y >= MapLayout.Surface && at.Y + tallest <= MapLayout.Height, $"{zone} callout leaves the underground");
                foreach (var other in MineLayout.Zones)
                {
                    var c = MapLayout.PositionOf(other);
                    var overlaps = at.X < c.X + (MapLayout.ZoneWidth / 2) && at.X + MapLayout.CalloutWidth > c.X - (MapLayout.ZoneWidth / 2) &&
                                   at.Y < c.Y + (MapLayout.ZoneHeight / 2) && at.Y + tallest > c.Y - (MapLayout.ZoneHeight / 2);
                    Assert.False(overlaps, $"the {(above ? "upper" : "lower")} callout of {zone} covers {other}");
                }
            }
        }
    }

    [Fact]
    public void A_verdict_badge_sits_on_the_longest_leg_of_its_route_and_off_the_zones()
    {
        // No route between two nodes of the layout puts its badge on a zone box.
        foreach (var from in MapLayout.Nodes)
        {
            foreach (var to in MapLayout.Nodes.Where(n => n != from))
            {
                var p = MapLayout.LabelPoint([from, to]);
                Assert.All(MineLayout.Zones.Select(MapLayout.PositionOf), c => Assert.False(
                    Math.Abs(p.X - c.X) < (MapLayout.ZoneWidth / 2) + MapLayout.BadgeHalfWidth && Math.Abs(p.Y - c.Y) < (MapLayout.ZoneHeight / 2) + MapLayout.BadgeHalfHeight,
                    $"the badge of {from} > {to} covers a zone"));
            }
        }

        // The decline > ramp road bends below section-1: the badge sits on its longer, second piece.
        Assert.Equal(new MapPoint(515, 500), MapLayout.LabelPoint([MineLayout.Decline, "section-5-ramp", "section-2"]));
        // Between section-1 and section-2 the badge would cover both boxes: it moves above section-1.
        Assert.Equal(new MapPoint(460, 202), MapLayout.LabelPoint([MineLayout.Decline, "section-1", "section-2"]));
        Assert.Equal(MapLayout.PositionOf("section-1"), MapLayout.LabelPoint(["section-1"]));
    }

    [Fact]
    public void Callout_text_wraps_by_words_and_is_cut_after_three_lines()
    {
        Assert.Equal(["fused: a, b"], MapCallout.Wrap("fused: ", ["a", "b"]));
        Assert.Equal(["fused: seismic M1.8,", "fan-4b vibration"], MapCallout.Wrap("fused: ", ["seismic M1.8", "fan-4b vibration"]));

        var cut = MapCallout.Wrap("", [string.Join(' ', Enumerable.Repeat("word", 40))]);
        Assert.Equal(MapCallout.MaxDetailLines, cut.Count);
        Assert.EndsWith(" …", cut[^1], StringComparison.Ordinal);
        Assert.All(cut, line => Assert.True(line.Length <= MapCallout.LineLength + 2));
    }
}
