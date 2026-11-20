using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;

namespace Bahamut.Tests;

public class ContractsTests
{
    [Theory]
    [InlineData("bahamut.>", "bahamut.sensor.seismic", true)]
    [InlineData("bahamut.>", "bahamut", false)]
    [InlineData("bahamut.sensor.*", "bahamut.sensor.seismic", true)]
    [InlineData("bahamut.sensor.*", "bahamut.sensor.vent.vibration", false)]
    [InlineData("bahamut.sensor.>", "bahamut.sensor.vent.vibration", true)]
    [InlineData("bahamut.risk.zone", "bahamut.risk.zone", true)]
    [InlineData("bahamut.risk.zone", "bahamut.risk.recommendation", false)]
    public void Subject_patterns_follow_nats_wildcards(string pattern, string subject, bool expected) =>
        Assert.Equal(expected, SubjectMatcher.Matches(pattern, subject));

    [Theory]
    [InlineData("T+12:00", 720_000)]
    [InlineData("T+01:12:00", 4_320_000)]
    [InlineData("T-05:00", -300_000)]
    public void Sim_time_parses(string text, long expectedMs) =>
        Assert.Equal(expectedMs, SimClock.Parse(text));

    [Fact]
    public void Sim_time_round_trips() =>
        Assert.Equal("T+00:12:30", SimClock.Format(SimClock.Parse("T+12:30")));

    [Theory]
    [InlineData(10.58, "10 h 35 min")]
    [InlineData(10.0, "10 h")]
    [InlineData(0.5, "0 h 30 min")]
    [InlineData(9.995, "10 h")]
    [InlineData(8.0083, "8 h")]
    public void Hours_read_as_hours_and_whole_minutes(double hours, string expected) =>
        Assert.Equal(expected, SimClock.Hours(hours));

    [Fact]
    public void Bus_event_payload_round_trips()
    {
        var evt = BusEvent.Create("sim-0001", Subjects.SensorSeismic, 0, "test", new SeismicEvent("section-4", 1.8));
        Assert.Equal(new SeismicEvent("section-4", 1.8), evt.Read<SeismicEvent>());
    }

    [Fact]
    public async Task In_memory_bus_delivers_only_matching_subjects()
    {
        await using var bus = new InMemoryEventBus();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var stream = bus.SubscribeAsync("bahamut.sensor.>", cts.Token);

        await bus.PublishAsync(BusEvent.Create("a", Subjects.BlastFired, 0, "t", new BlastFired("section-3")), TestContext.Current.CancellationToken);
        await bus.PublishAsync(BusEvent.Create("b", Subjects.SensorSeismic, 0, "t", new SeismicEvent("section-4", 1.0)), TestContext.Current.CancellationToken);

        await using var e = stream.GetAsyncEnumerator(cts.Token);
        Assert.True(await e.MoveNextAsync());
        Assert.Equal("b", e.Current.Id);
        Assert.Equal(2, bus.Log.Count);
    }
}
