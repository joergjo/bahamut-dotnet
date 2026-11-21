using System.Collections.Concurrent;
using System.Text.Json;
using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Demo.Kernel;
using Bahamut.Presentation;
using Bahamut.Scenario;
using Bahamut.Simulator;

namespace Bahamut.Tests;

/// <summary>The living map (increment 18d): trucks between nodes, one-shot effects and act captions, pinned against both golden logs.</summary>
public class LivingMapTests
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

    // The map after every logged event up to and including `time`, then a tick at `time` (the golden logs hold no ticks).
    private static MapSnapshot MapAt(string scenario, string time, string? until = null)
    {
        var map = new MineMap();
        var events = until is null
            ? Logs[scenario].Where(e => e.SimTimeMs <= SimClock.Parse(time))
            : Logs[scenario].TakeWhile(e => e.Id != until).Append(Logs[scenario].Single(e => e.Id == until));
        foreach (var evt in events)
        {
            map.Add(evt);
        }

        map.Add(ClockTicks.Tick(SimClock.Parse(time)).Event! with { Id = "tick-probe" });
        return map.Snapshot;
    }

    // "truck-a crusher>decline 0.67", or "truck-a at section-1".
    private static string Where(MapSnapshot map, string truckId)
    {
        var p = TruckMotion.At(map.Truck(truckId), map.LatestSimTimeMs!.Value);
        return p.To is null ? $"{truckId} at {p.From}" : FormattableString.Invariant($"{truckId} {p.From}>{p.To} {p.Fraction:0.00}");
    }

    // ---- Trucks between nodes ------------------------------------------------------------------------

    [Theory]
    [InlineData(Seismic, "T-05:00", null, "truck-a crusher>decline 0.00", "truck-b crusher>decline 0.00")]
    [InlineData(Seismic, "T+05:00", null, "truck-a crusher>decline 0.67", "truck-b crusher>decline 0.67")]
    [InlineData(Seismic, "T+10:00", null, "truck-a decline>section-5-ramp 0.00", "truck-b decline>section-1 0.00")]
    [InlineData(Seismic, "T+11:00", null, "truck-a decline>section-5-ramp 0.22", "truck-b decline>section-1 0.20")]
    // Act 3: every route is rejected, so dispatch stops truck-a at the decline, its last node passed (increment 19).
    [InlineData(Seismic, "T+12:00", null, "truck-a at decline", "truck-b decline>section-1 0.40")]
    [InlineData(Seismic, "T+15:00", null, "truck-a at decline", "truck-b at section-1")]
    // Act 5: manual dispatch keeps it there. truck-b has loaded in section-1 (T+15:00 to T+19:00) and hauls to the crusher (increment 26a).
    [InlineData(Seismic, "T+20:30", null, "truck-a at decline", "truck-b section-1>decline 0.30")]
    // The methane scenario re-routes truck-a at T+06:00 back at the crusher (decision 0003) and drives it to section-4.
    [InlineData(Methane, "T+21:00", null, "truck-a decline>section-5-ramp 0.00", "truck-b section-1>decline 0.40")]
    [InlineData(Methane, "T+05:00", null, "truck-a crusher>decline 0.67", "truck-b crusher>decline 0.67")]
    [InlineData(Methane, "T+06:00", null, "truck-a crusher>decline 0.00", "truck-b crusher>decline 0.73")]
    // A proximity alert halts truck-a on the ramp at T+27:00; the halt is lifted at T+32:00 and dispatch sends it on (increment 25).
    [InlineData(Methane, "T+28:00", null, "truck-a at section-5-ramp", "truck-b decline>crusher 0.27")]
    [InlineData(Methane, "T+32:00", null, "truck-a section-5-ramp>section-4 0.00", "truck-b decline>crusher 0.53")]
    [InlineData(Methane, "T+33:00", null, "truck-a section-5-ramp>section-4 0.33", "truck-b decline>crusher 0.60")]
    [InlineData(Methane, "T+35:00", null, "truck-a at section-4", "truck-b decline>crusher 0.73")]
    public void Trucks_drive_along_their_routes_at_the_simulators_speed(string scenario, string time, string? until, string truckA, string truckB)
    {
        var map = MapAt(scenario, time, until);

        Assert.Equal([truckA, truckB], [Where(map, "truck-a"), Where(map, "truck-b")]);
    }

    [Fact]
    public void A_truck_that_is_not_driving_stays_at_its_node_and_a_driving_one_never_runs_ahead_or_behind()
    {
        string[] route = [MineLayout.Crusher, MineLayout.Decline, "section-5-ramp"];
        var driving = new TruckView("truck-a", TruckType.Autonomous, MineLayout.Crusher, TruckStatus.EnRoute, "section-4", route, "cmd-1", 0);

        Assert.Equal(new TruckPosition(MineLayout.Crusher, MineLayout.Decline, 0.5), TruckMotion.At(driving, SimClock.Minutes(15) / 2));
        Assert.Equal(new TruckPosition("section-5-ramp", null, 0), TruckMotion.At(driving, SimClock.Minutes(60))); // arrived, not yet reported
        Assert.Equal(new TruckPosition(MineLayout.Decline, "section-5-ramp", 0), TruckMotion.At(driving with { Node = MineLayout.Decline }, 0)); // reported ahead
        Assert.Equal(new TruckPosition(MineLayout.Crusher, MineLayout.Decline, 0), TruckMotion.At(driving, -SimClock.Minutes(1)));

        foreach (var status in (TruckStatus[])[TruckStatus.Halted, TruckStatus.ManualDispatch, TruckStatus.Idle])
        {
            Assert.Equal(new TruckPosition(MineLayout.Crusher, null, 0), TruckMotion.At(driving with { Status = status }, SimClock.Minutes(5)));
        }

        Assert.Equal(new TruckPosition(MineLayout.Crusher, null, 0), TruckMotion.At(driving with { DepartedSimTimeMs = null }, SimClock.Minutes(5)));
    }

    [Fact]
    public void A_route_starts_with_its_first_report_and_keeps_its_start_while_the_truck_passes_nodes()
    {
        Assert.Equal(SimClock.Parse("T-05:00"), MapAt(Seismic, "T+11:00").Truck("truck-a").DepartedSimTimeMs); // reported at the decline at T+10:00
        Assert.Equal(SimClock.Parse("T+06:00"), MapAt(Methane, "T+22:00").Truck("truck-a").DepartedSimTimeMs); // re-routed at T+06:00, at the decline at T+21:00
        Assert.Null(MapAt(Seismic, "T+13:00").Truck("truck-a").DepartedSimTimeMs); // stopped at the decline (increment 19)
        Assert.Null(MapAt(Seismic, "T+15:00").Truck("truck-b").DepartedSimTimeMs); // idle
    }

    [Fact]
    public void Two_trucks_on_one_road_drive_side_by_side_and_resting_trucks_take_their_slots()
    {
        var driving = MapLayout.TruckPoints(MapAt(Seismic, "T+05:00"));
        var a = driving["truck-a"];
        var b = driving["truck-b"];
        Assert.Equal(MapLayout.LaneSpacing, Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2)), 6);

        var end = MapLayout.TruckPoints(MapAt(Seismic, "T+16:00")); // truck-a stopped at the decline, truck-b loading in section-1
        Assert.Equal([MapLayout.TruckSlot(MineLayout.Decline, 0, 1), MapLayout.TruckSlot("section-1", 0, 1)], [end["truck-a"], end["truck-b"]]);
    }

    [Fact]
    public void Crews_are_drawn_in_their_zone_and_move_with_the_withdrawal()
    {
        Assert.Equal(MapLayout.CrewSlot("section-4", 0), MapLayout.CrewPoints(MapAt(Seismic, "T+14:00"))["crew-a"]);
        var after = MapLayout.CrewPoints(MapAt(Seismic, "T+15:00"));
        Assert.Equal(
            [MapLayout.CrewSlot("section-1", 0), MapLayout.CrewSlot("section-1", 1)],
            [after["crew-a"], after["crew-b"]]);
    }

    // ---- One-shot effects ----------------------------------------------------------------------------

    [Theory]
    [InlineData(Seismic, "T+00:00", "sim-0005 Blast section-3")]
    [InlineData(Seismic, "T+01:00")]
    [InlineData(Seismic, "T+11:30", "sim-0006 Vibration section-4")]
    [InlineData(Seismic, "T+12:00", "sim-0006 Vibration section-4", "sim-0007 Seismic section-4")]
    [InlineData(Seismic, "T+13:00")]
    [InlineData(Methane, "T+04:00", "sim-0005 Vibration section-2")]
    [InlineData(Methane, "T+05:00", "sim-0006 Gas section-2 0.30")]
    [InlineData(Methane, "T+10:00", "sim-0009 Gas section-2 1.30")]
    public void World_events_animate_once_for_a_simulated_minute(string scenario, string time, params string[] expected)
    {
        var map = MapAt(scenario, time);

        Assert.Equal(expected, map.RecentEffects.Select(e => FormattableString.Invariant($"{e.Id} {e.Kind} {e.Zone}{(e.Level is { } l ? $" {l:0.00}" : "")}")));
    }

    [Fact]
    public void Effects_sit_inside_their_zone()
    {
        var effects = Logs.Values.SelectMany(log => log.Aggregate(new MineMap(), (m, e) => { m.Add(e); return m; }).Snapshot.Effects).ToList();
        Assert.Equal(8, effects.Count); // seismic: blast, fan, seismic; methane: fan and four gas readings
        foreach (var effect in effects)
        {
            var p = MapLayout.EffectPoint(effect);
            var centre = MapLayout.PositionOf(effect.Zone);
            Assert.InRange(p.X, centre.X - (MapLayout.ZoneWidth / 2), centre.X + (MapLayout.ZoneWidth / 2));
            Assert.InRange(p.Y, centre.Y - (MapLayout.ZoneHeight / 2), centre.Y + (MapLayout.ZoneHeight / 2));
        }
    }

    // ---- Act captions --------------------------------------------------------------------------------

    // The script without ticks: event ids, pauses and captions in the order the live simulator plays them.
    private static string[] Script(IReadOnlyList<ScheduledItem> items) =>
    [
        .. items.Where(i => !ClockTicks.IsTick(i)).Select(i => i.IsPause ? "pause" : i.IsCaption ? $"{i.Event!.Id} {i.Event.Read<SimCaption>().Text}" : i.Event!.Id),
    ];

    [Fact]
    public void The_main_script_captions_every_act_where_it_happens()
    {
        string[] expected =
        [
            "sim-0001", "sim-0002", "sim-0003", "sim-0004", "parked-0001", "extra-0001", // truck-d (increment 26b)
            "caption-0001 Shift start: crew-a works in section-4, crew-b in section-1",
            "caption-0002 Act 1: safety reflexes need no AI",
            "sim-0005",
            "caption-0003 Act 2: no single sensor raises an alarm; the agent sees the pattern",
            "sim-0006", "sim-0007",
            "caption-0004 Act 2: no single sensor raises an alarm; the agent sees the pattern",
            "caption-0005 Act 3: agents may move trucks within guard rails; people move people", // a chapter, with the pause (increment 18g)
            "pause",
            "caption-0006 Act 4: agents bring information, a person makes the better decision",
            "sim-0008", "sim-0009",
            "caption-0007 Act 5: an agent goes wrong; guard rails hold, a person switches it off",
            "sim-0010",                                                                             // the survey report at T+20:00
            "caption-0008 Act 5: an agent goes wrong; guard rails hold, a person switches it off",
            "pause",
            "sim-0011",
            "caption-0009 Act 6: once the danger has passed, agents bring production back",          // section-3 opens at T+30:00 (increment 37)
            "caption-0010 Act 6: once the danger has passed, agents bring production back",
            "pause",
            "sim-0012",                                                                             // Fleet Dispatch switched back on
            "caption-0011 End of the show",                                                        // the end card at T+33:00
        ];

        Assert.Equal(expected, Script(ScenarioCompiler.Schedule(Yaml(Seismic), afterEnd: 0, captions: true)));
    }

    [Fact]
    public void The_methane_script_captions_its_steps()
    {
        string[] expected =
        [
            "sim-0001", "sim-0002", "sim-0003", "sim-0004", "extra-0001", // truck-d (increment 26b)
            "caption-0001 Reserve scenario: methane builds up in section-2 behind a failing fan",
            "caption-0002 Fan-2a in section-2 starts to fail; methane is still low",
            "sim-0005", "sim-0006", "sim-0007",
            "caption-0003 Safety Risk recommends withdrawing crew-c before the methane limit",
            "pause",
            "caption-0004 The safety officer decides on withdrawing crew-c",
            "sim-0008", "sim-0009",
            "caption-0005 Methane over the limit: the safety layer locks section-2 on its own",
            "pause",
            "caption-0006 Ventilation restored: methane drops and the lock is lifted",
            "sim-0010",
            "caption-0007 Near miss: a person close to the manned truck-b in section-1",
            "sim-0011",
            "caption-0008 A person on the ramp near truck-a: the safety layer stops it",
            "sim-0012",
        ];

        Assert.Equal(expected, Script(ScenarioCompiler.Schedule(Yaml(Methane), afterEnd: 0, captions: true)));
    }

    [Theory]
    [InlineData(Seismic)]
    [InlineData(Methane)]
    public void Captions_fit_on_the_map_and_change_neither_the_script_nor_the_kernels_run(string scenario)
    {
        var scenarioFile = Yaml(scenario);
        var with = ScenarioCompiler.Schedule(scenarioFile, captions: true);
        var without = ScenarioCompiler.Schedule(scenarioFile);

        Assert.All(with.Where(i => i.IsCaption), i => Assert.InRange(i.Event!.Read<SimCaption>().Text.Length, 1, MapLayout.CaptionMaxLength));
        Assert.Equal(
            without.Select(i => $"{i.SimTimeMs} {i.Event?.Id ?? "pause"}"),
            with.Where(i => !i.IsCaption).Select(i => $"{i.SimTimeMs} {i.Event?.Id ?? "pause"}")); // same events, same ticks
        Assert.DoesNotContain(without, i => i.IsCaption);
    }

    [Theory]
    [InlineData(Seismic)]
    [InlineData(Methane)]
    public async Task The_kernel_never_plays_a_caption(string scenario)
    {
        var ct = TestContext.Current.CancellationToken;
        var events = await new DemoKernel(DemoComponents.Create()).RunAsync(ScenarioCompiler.Schedule(Yaml(scenario), captions: true), ct);

        var golden = await File.ReadAllTextAsync(Path.Combine(TestPaths.RepositoryRoot(), "tests", "golden", $"{scenario}.jsonl"), ct);
        Assert.Equal(golden, EventLog.ToJsonLines(events));
    }

    [Fact]
    public async Task Hosted_components_never_see_a_caption()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var bus = new InMemoryEventBus();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var recorder = new Recorder();
        var hosting = new ComponentHost(recorder, bus, TextWriter.Null).RunAsync(cts.Token);
        while (bus.SubscriberCount == 0)
        {
            await Task.Delay(10, ct);
        }

        await bus.PublishAsync(BusEvent.Create("caption-0001", Subjects.SimCaption, 0, ScenarioRun.Source, new SimCaption("Act 1")), ct);
        await bus.PublishAsync(BusEvent.Create("sim-0005", Subjects.BlastFired, 0, ScenarioRun.Source, new BlastFired("section-3")), ct);
        while (recorder.Seen.IsEmpty)
        {
            await Task.Delay(10, ct);
        }

        Assert.Equal(["sim-0005"], recorder.Seen);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => hosting);
    }

    [Fact]
    public void A_caption_step_has_nothing_but_its_caption()
    {
        var scenario = BuiltInScenarios.SeismicAfterBlast();
        scenario.Steps.Add(new ScenarioStep { At = "T+01:00", Caption = "Act 1", Event = "blast.fired", Zone = "section-3" });

        Assert.Throws<InvalidOperationException>(() => ScenarioCompiler.Compile(scenario));
    }

    [Fact]
    public void The_map_shows_the_latest_caption_of_the_run()
    {
        var map = new MineMap();
        BusEvent Caption(string id, string time, string text) => BusEvent.Create(id, Subjects.SimCaption, SimClock.Parse(time), ScenarioRun.Source, new SimCaption(text));

        Assert.True(map.Add(Caption("caption-0001", "T+00:00", "Act 1")));
        Assert.True(map.Add(Caption("caption-0002", "T+11:30", "Act 2")));
        Assert.Equal(new MapCaption("Act 2", SimClock.Parse("T+11:30")), map.Snapshot.Caption);

        map.Add(Logs[Seismic][0]); // a new run starts
        Assert.Null(map.Snapshot.Caption);
    }

    private sealed class Recorder : IEventComponent
    {
        public ConcurrentQueue<string> Seen { get; } = new();

        public string Name => "recorder";

        public Task<IReadOnlyList<BusEvent>> HandleAsync(BusEvent evt, CancellationToken cancellationToken)
        {
            Seen.Enqueue(evt.Id);
            return Task.FromResult<IReadOnlyList<BusEvent>>([]);
        }
    }
}
