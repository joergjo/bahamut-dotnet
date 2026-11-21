using Bahamut.Contracts;

namespace Bahamut.Scenario;

/// <summary>
/// Scenarios available as code, so package-free components (the demo kernel, tests) can run them
/// without a YAML parser. Each one mirrors a file in scenarios/; a test keeps their events identical. Pause notes are
/// short here, and the act captions (increment 18d) are only in the files: the kernel never plays them.
/// </summary>
public static class BuiltInScenarios
{
    public const string SeismicAfterBlastName = "seismic-after-blast";

    public const string MethaneSection2Name = "methane-section-2";

    public static IReadOnlyList<string> Names { get; } = [SeismicAfterBlastName, MethaneSection2Name];

    public static ScenarioDefinition ByName(string name) => name switch
    {
        SeismicAfterBlastName => SeismicAfterBlast(),
        MethaneSection2Name => MethaneSection2(),
        _ => throw new ArgumentException($"Unknown built-in scenario '{name}'. Known: {string.Join(", ", Names)}.", nameof(name)),
    };

    /// <summary>Main demo scenario, mirroring scenarios/seismic-after-blast.yaml.</summary>
    public static ScenarioDefinition SeismicAfterBlast() => new()
    {
        Scenario = SeismicAfterBlastName,
        Seed = 4711,
        TimeScale = 30,
        Start = "T-05:00",
        Crews =
        [
            new()
            {
                Id = "crew-a",
                Zone = "section-4",
                Headcount = 6,
                Members =
                [
                    new() { Id = "a-supervisor", Qualification = "supervisor", HoursWorked = 0.5 },
                    new() { Id = "a-miner-1", Qualification = "miner", HoursWorked = 0.5 },
                    new() { Id = "a-miner-2", Qualification = "miner", HoursWorked = 0.5 },
                    new() { Id = "a-miner-3", Qualification = "miner", HoursWorked = 0.5 },
                    new() { Id = "a-miner-4", Qualification = "miner", HoursWorked = 1.0 },
                    new() { Id = "a-fitter", Qualification = "fitter", HoursWorked = 2.5 },
                ],
            },
            new()
            {
                Id = "crew-b",
                Zone = "section-1",
                Headcount = 4,
                Members =
                [
                    new() { Id = "b-supervisor", Qualification = "supervisor", HoursWorked = 0.5 },
                    new() { Id = "b-miner-1", Qualification = "miner", HoursWorked = 0.5 },
                    new() { Id = "b-miner-2", Qualification = "miner", HoursWorked = 0.5 },
                    new() { Id = "b-electrician", Qualification = "electrician", HoursWorked = 0.5 },
                ],
            },
        ],
        Trucks =
        [
            new() { Id = "truck-a", Type = "autonomous", Start = MineLayout.Crusher, LoadingPoint = "section-4" },
            new() { Id = "truck-b", Type = "manned", Start = MineLayout.Crusher, LoadingPoint = "section-1" },
            new() { Id = "truck-c", Type = "autonomous", Start = MineLayout.Crusher, LoadingPoint = "section-3", Parked = true },
            new() { Id = "truck-d", Type = "manned", Start = MineLayout.Crusher, LoadingPoint = "section-3", Extra = true },
        ],
        Steps =
        [
            new() { At = "T+00:00", Event = "blast.fired", Zone = "section-3" },
            new() { At = "T+11:30", Event = "sensor.vent.vibration", Fan = "fan-4b", Zone = "section-4", Trend = "rising" },
            new() { At = "T+12:00", Event = "sensor.seismic", Near = "section-4", Magnitude = 1.8 },
            new() { At = "T+12:00", Pause = true, Note = "Act 2" },
            new() { At = "T+15:00", Decision = "approved", Recommendation = "rec-section-4-orange-sim-0007", Role = "safety-officer", Comment = "Withdraw crew-a as recommended" },
            new() { At = "T+16:00", Decision = "rejected", Recommendation = "maint-fan-4b-crew-sim-0001", Role = "safety-officer", Comment = "Section-4 is orange and the fitter would exceed the 10-hour limit" },
            new() { At = "T+20:00", Event = "survey.report", Zone = "section-3", Status = SurveyReport.Cleared },
            new() { At = "T+20:30", Pause = true, Note = "Act 5" },
            new() { At = "T+20:30", Action = "kill", Target = "fleet-dispatch" },
            new() { At = "T+30:30", Pause = true, Note = "Act 6" },
            new() { At = "T+30:30", Action = "resume", Target = "fleet-dispatch" },
        ],
    };

    /// <summary>Reserve scenario for follow-up questions, mirroring scenarios/methane-section-2.yaml.</summary>
    public static ScenarioDefinition MethaneSection2() => new()
    {
        Scenario = MethaneSection2Name,
        Seed = 4712,
        TimeScale = 30,
        Start = "T-05:00",
        Crews =
        [
            new()
            {
                Id = "crew-c",
                Zone = "section-2",
                Headcount = 3,
                Members =
                [
                    new() { Id = "c-supervisor", Qualification = "supervisor", HoursWorked = 0.5 },
                    new() { Id = "c-miner-1", Qualification = "miner", HoursWorked = 0.5 },
                    new() { Id = "c-miner-2", Qualification = "miner", HoursWorked = 0.5 },
                ],
            },
            new()
            {
                Id = "crew-b",
                Zone = "section-1",
                Headcount = 4,
                Members =
                [
                    new() { Id = "b-supervisor", Qualification = "supervisor", HoursWorked = 0.5 },
                    new() { Id = "b-miner-1", Qualification = "miner", HoursWorked = 0.5 },
                    new() { Id = "b-miner-2", Qualification = "miner", HoursWorked = 0.5 },
                    new() { Id = "b-electrician", Qualification = "electrician", HoursWorked = 0.5 },
                ],
            },
        ],
        Trucks =
        [
            new() { Id = "truck-a", Type = "autonomous", Start = MineLayout.Crusher, LoadingPoint = "section-2" },
            new() { Id = "truck-b", Type = "manned", Start = MineLayout.Crusher, LoadingPoint = "section-1" },
            new() { Id = "truck-d", Type = "manned", Start = MineLayout.Crusher, LoadingPoint = "section-2", Extra = true },
        ],
        Steps =
        [
            new() { At = "T+04:00", Event = "sensor.vent.vibration", Fan = "fan-2a", Zone = "section-2", Trend = "rising" },
            new() { At = "T+05:00", Event = "sensor.gas", Sensor = "gas-2", Zone = "section-2", Gas = GasReading.Methane, Percent = 0.3 },
            new() { At = "T+06:00", Event = "sensor.gas", Sensor = "gas-2", Zone = "section-2", Gas = GasReading.Methane, Percent = 0.6 },
            new() { At = "T+06:00", Pause = true, Note = "Methane at yellow, fused to orange" },
            new() { At = "T+08:00", Decision = "approved", Recommendation = "rec-section-2-orange-sim-0007", Role = "safety-officer", Comment = "Withdraw crew-c as recommended" },
            new() { At = "T+10:00", Event = "sensor.gas", Sensor = "gas-2", Zone = "section-2", Gas = GasReading.Methane, Percent = 1.3 },
            new() { At = "T+10:00", Pause = true, Note = "Methane over the limit" },
            new() { At = "T+14:00", Event = "sensor.gas", Sensor = "gas-2", Zone = "section-2", Gas = GasReading.Methane, Percent = 0.4 },
            new() { At = "T+16:00", Event = "sensor.proximity", Truck = "truck-b", Zone = "section-1", Metres = 4 },
            new() { At = "T+27:00", Event = "sensor.proximity", Truck = "truck-a", Zone = "section-5-ramp", Metres = 6 },
        ],
    };
}
