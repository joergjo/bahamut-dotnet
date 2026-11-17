using System.Text.Json;
using Bahamut.Agents.Core;
using Bahamut.Agents.SafetyRisk;
using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Scenario;

namespace Bahamut.Tests;

public class SafetyRiskAgentTests
{
    private static IReadOnlyList<BusEvent> ScenarioEvents() =>
        ScenarioCompiler.Compile(BuiltInScenarios.SeismicAfterBlast())
            .Where(i => !i.IsPause)
            .Select(i => i.Event!)
            .ToList();

    [Fact]
    public void Section_4_rises_from_yellow_to_orange_as_signals_add_up()
    {
        var outputs = AgentReplay.Run(new SafetyRiskAgent(), ScenarioEvents());

        var levels = outputs
            .Where(o => o.Subject == Subjects.RiskZone)
            .Select(o => (RiskZone)o.Payload)
            .Where(z => z.Zone == "section-4")
            .Select(z => (z.Level, z.Score))
            .ToList();

        Assert.Equal(new[] { (TarpLevel.Yellow, 0.35), (TarpLevel.Orange, 0.90) }, levels);
    }

    [Fact]
    public void Recommends_withdrawal_once_with_evidence_from_every_silo()
    {
        var events = ScenarioEvents();
        var outputs = AgentReplay.Run(new SafetyRiskAgent(), events);

        var rec = Assert.Single(outputs.Where(o => o.Subject == Subjects.RiskRecommendation).Select(o => (RiskRecommendation)o.Payload));
        Assert.Equal("section-4", rec.Zone);
        Assert.Equal(new TarpRef("TARP-SEIS-002", TarpLevel.Orange), rec.Tarp);
        Assert.Equal(DecisionType.HumanDecision, rec.DecisionType);

        var bySubject = events.ToDictionary(e => e.Id, e => e.Subject);
        var silos = rec.Evidence.Select(id => bySubject[id]).ToHashSet();
        var expected = new HashSet<string> { Subjects.SensorSeismic, Subjects.SensorVentVibration, Subjects.BlastFired, Subjects.CrewPosition };
        Assert.True(expected.SetEquals(silos), "evidence must come from seismic, ventilation, blast and crew data");
    }

    [Fact]
    public void Replay_yields_byte_identical_recommendations()
    {
        static string Run() => JsonSerializer.Serialize(
            AgentReplay.Run(new SafetyRiskAgent(), ScenarioEvents()).Select(o => o.Payload).ToList(),
            BahamutJson.Options);

        Assert.Equal(Run(), Run());
    }

    [Fact]
    public void No_recommendation_once_the_crew_has_left()
    {
        var events = ScenarioEvents();
        var seismicIndex = events.ToList().FindIndex(e => e.Subject == Subjects.SensorSeismic);
        var crewLeaves = events.Single(e => e.Subject == Subjects.CrewPosition && e.Read<CrewPosition>() is { CrewId: "crew-a", Zone: "section-1" });

        // Same signals, but crew-a withdraws before the seismic event.
        var reordered = events.Take(seismicIndex).Append(crewLeaves).Concat(events.Skip(seismicIndex).Where(e => e != crewLeaves));
        var outputs = AgentReplay.Run(new SafetyRiskAgent(), reordered);

        Assert.DoesNotContain(outputs, o => o.Subject == Subjects.RiskRecommendation);
    }

    [Fact]
    public async Task Host_publishes_recommendation_with_rationale_and_honours_kill_switch()
    {
        await using var bus = new InMemoryEventBus();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var host = new AgentHost<SafetyRiskState>(new SafetyRiskAgent(), bus, new TemplateRationaleProvider(), TextWriter.Null);
        var run = host.RunAsync(cts.Token);
        await WaitUntil(() => bus.SubscriberCount > 0, cts.Token);

        var observed = bus.SubscribeAsync(Subjects.RiskRecommendation, cts.Token).GetAsyncEnumerator(cts.Token);
        foreach (var evt in ScenarioEvents())
        {
            await bus.PublishAsync(evt, cts.Token);
        }

        Assert.True(await observed.MoveNextAsync());
        var rec = observed.Current.Read<RiskRecommendation>();
        Assert.Equal("safety-risk", observed.Current.Source);
        Assert.NotNull(rec.Rationale);
        Assert.Equal("template", rec.Rationale.Model);
        Assert.Contains("section-4", rec.Rationale.Text, StringComparison.OrdinalIgnoreCase);

        // Kill-switch: the same situation again produces nothing.
        await bus.PublishAsync(BusEvent.Create("ctl-1", Subjects.KillSwitch("safety-risk"), 0, "presenter", new ControlCommand("kill")), cts.Token);
        var before = bus.Log.Count(e => e.Source == "safety-risk");
        foreach (var evt in ScenarioEvents())
        {
            await bus.PublishAsync(evt with { Id = evt.Id + "-again" }, cts.Token);
        }

        await Task.Delay(200, cts.Token);
        Assert.Equal(before, bus.Log.Count(e => e.Source == "safety-risk"));

        await cts.CancelAsync();
        try
        {
            await run;
        }
        catch (OperationCanceledException)
        {
            // Expected: the host stops when its token is cancelled.
        }

        await observed.DisposeAsync();
    }

    [Fact]
    public async Task Cached_rationale_is_reused_and_survives_a_failing_model()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bahamut-cache-" + Guid.NewGuid().ToString("N"));
        try
        {
            var request = new RationaleRequest("sha256:abc", "prompt", "fallback text", "test/v1");
            var first = new CachedRationaleProvider(dir, "model-x", new FixedRationaleProvider("from model"), new TemplateRationaleProvider());
            var second = new CachedRationaleProvider(dir, "model-x", new FailingRationaleProvider(), new TemplateRationaleProvider());

            Assert.Equal("from model", (await first.GetAsync(request, CancellationToken.None)).Text);
            Assert.Equal("from model", (await second.GetAsync(request, CancellationToken.None)).Text);

            var uncached = request with { InputHash = "sha256:def" };
            Assert.Equal("fallback text", (await second.GetAsync(uncached, CancellationToken.None)).Text);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    private static async Task WaitUntil(Func<bool> condition, CancellationToken ct)
    {
        while (!condition())
        {
            await Task.Delay(10, ct);
        }
    }

    private sealed class FixedRationaleProvider(string text) : IRationaleProvider
    {
        public Task<Rationale> GetAsync(RationaleRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new Rationale(text, "model-x", Hashing.Sha256(request.Prompt)));
    }

    private sealed class FailingRationaleProvider : IRationaleProvider
    {
        public Task<Rationale> GetAsync(RationaleRequest request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("model offline");
    }
}
