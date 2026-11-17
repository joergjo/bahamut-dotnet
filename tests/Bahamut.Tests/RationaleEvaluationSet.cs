using Bahamut.Agents.Core;
using Bahamut.Agents.SafetyRisk;
using Bahamut.Contracts;
using Bahamut.Scenario;

namespace Bahamut.Tests;

/// <summary>One recommendation whose rationale is evaluated.</summary>
internal sealed record RationaleCase(string Name, RiskRecommendation Recommendation, RationaleRequest Request);

/// <summary>
/// Evaluation set for Safety Risk rationales: the main scenario's recommendation plus two variants.
/// Each case comes from running the real agent, so prompts and facts are exactly what production sends.
/// </summary>
internal static class RationaleEvaluationSet
{
    public const string MainScenario = "main: blast, fan vibration, M1.8, crew (orange)";
    public const string SeismicOnly = "variant: strong seismic event with crew, no blast (orange)";
    public const string AllSignalsRed = "variant: blast, fan vibration, M2.6, crew (red)";

    public static IReadOnlyList<RationaleCase> Cases() =>
    [
        Single(MainScenario, BuiltInScenarios.SeismicAfterBlast()),
        Single(SeismicOnly, new ScenarioDefinition
        {
            Scenario = "eval-seismic-only",
            Seed = 1,
            TimeScale = 30,
            Start = "T-05:00",
            Crews = [new() { Id = "crew-c", Zone = "section-2", Headcount = 3 }],
            Steps = [new() { At = "T+00:00", Event = "sensor.seismic", Near = "section-2", Magnitude = 2.6 }],
        }),
        Single(AllSignalsRed, new ScenarioDefinition
        {
            Scenario = "eval-all-signals-red",
            Seed = 2,
            TimeScale = 30,
            Start = "T-05:00",
            Crews = [new() { Id = "crew-a", Zone = "section-4", Headcount = 6 }],
            Steps =
            [
                new() { At = "T+00:00", Event = "blast.fired", Zone = "section-3" },
                new() { At = "T+05:00", Event = "sensor.vent.vibration", Fan = "fan-4b", Zone = "section-4", Trend = "rising" },
                new() { At = "T+06:00", Event = "sensor.seismic", Near = "section-4", Magnitude = 2.6 },
            ],
        }),
    ];

    private static RationaleCase Single(string name, ScenarioDefinition scenario)
    {
        var events = ScenarioCompiler.Compile(scenario).Where(i => !i.IsPause).Select(i => i.Event!).ToList();
        var output = AgentReplay.Run(new SafetyRiskAgent(), events).Single(o => o.Subject == Subjects.RiskRecommendation);
        return new RationaleCase(name, (RiskRecommendation)output.Payload, output.Rationale!);
    }
}
