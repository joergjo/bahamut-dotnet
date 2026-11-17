using Bahamut.Scenario;

namespace Bahamut.Tests;

/// <summary>
/// The main demo scenario as code, mirroring scenarios/seismic-after-blast.yaml,
/// so agent tests do not depend on the YAML loader.
/// </summary>
internal static class TestScenario
{
    public static ScenarioDefinition SeismicAfterBlast() => new()
    {
        Scenario = "seismic-after-blast",
        Seed = 4711,
        TimeScale = 30,
        Start = "T-05:00",
        Crews =
        [
            new() { Id = "crew-a", Zone = "section-4", Headcount = 6 },
            new() { Id = "crew-b", Zone = "section-1", Headcount = 4 },
        ],
        Steps =
        [
            new() { At = "T+00:00", Event = "blast.fired", Zone = "section-3" },
            new() { At = "T+11:30", Event = "sensor.vent.vibration", Fan = "fan-4b", Zone = "section-4", Trend = "rising" },
            new() { At = "T+12:00", Event = "sensor.seismic", Near = "section-4", Magnitude = 1.8 },
            new() { At = "T+12:00", Pause = true, Note = "Act 2" },
            new() { At = "T+15:00", Event = "crew.position", Crew = "crew-a", Zone = "section-1", Headcount = 6 },
            new() { At = "T+20:00", Action = "cloud.disconnect" },
            new() { At = "T+20:30", Pause = true, Note = "Act 5" },
        ],
    };
}
