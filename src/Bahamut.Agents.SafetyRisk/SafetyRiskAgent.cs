using System.Collections.Immutable;
using System.Globalization;
using Bahamut.Agents.Core;
using Bahamut.Contracts;

namespace Bahamut.Agents.SafetyRisk;

/// <summary>Everything the agent knows about one zone, each fact with the event id it came from.</summary>
public sealed record ZoneFacts(
    Evidence<double>? Seismic = null,
    Evidence<string>? VentAnomaly = null,
    Evidence<string>? Blast = null,
    TarpLevel Level = TarpLevel.Green,
    TarpLevel RecommendedAt = TarpLevel.Green);

public sealed record Evidence<T>(T Value, string EventId, long SimTimeMs);

public sealed record CrewFact(string Zone, int Headcount, string EventId);

public sealed record SafetyRiskState(
    ImmutableSortedDictionary<string, ZoneFacts> Zones,
    ImmutableSortedDictionary<string, CrewFact> Crews);

/// <summary>
/// Safety Risk Agent (autonomy L2: recommends, a person decides).
/// Fuses seismic, ventilation, blast and crew data per zone into a score and a TARP level.
/// All scoring is fixed rules on simulated time. The LLM only explains the result.
/// </summary>
/// <remarks>Weights and thresholds are demo values, not taken from any real TARP.</remarks>
public sealed class SafetyRiskAgent : IAgent<SafetyRiskState>
{
    public const string AgentName = "safety-risk";

    /// <summary>Versioned rationale prompt (Prompts/safety-risk.prompt.txt), loaded once so <see cref="Decide"/> stays free of I/O.</summary>
    public static PromptTemplate RationalePrompt { get; } =
        PromptTemplate.FromEmbeddedResource(typeof(SafetyRiskAgent).Assembly, "safety-risk.prompt.txt");

    /// <summary>How each signal of this agent can be named in a rationale; used by <see cref="RationaleRubric"/>.</summary>
    public static IReadOnlyList<SignalTerms> RationaleSignals { get; } =
    [
        new("seismic", ["seismic", "tremor", "quake", "magnitude"]),
        new("blast", ["blast", "detonation", "explosive"]),
        new("ventilation", ["ventilation", "vibration", "fan"]),
        new("people", ["people", "crew", "workers", "miners", "personnel", "persons"]),
    ];

    private static readonly long SeismicWindow = SimClock.Minutes(30);
    private static readonly long VentWindow = SimClock.Minutes(15);
    private static readonly long BlastWindow = SimClock.Minutes(60);

    public string Name => AgentName;

    public string Version => "0.1.0";

    public IReadOnlyList<string> Subscriptions { get; } =
    [
        Subjects.SensorSeismic,
        Subjects.SensorVentVibration,
        Subjects.BlastFired,
        Subjects.CrewPosition,
    ];

    public SafetyRiskState InitialState { get; } = new(
        MineLayout.Zones.ToImmutableSortedDictionary(z => z, _ => new ZoneFacts(), StringComparer.Ordinal),
        ImmutableSortedDictionary.Create<string, CrewFact>(StringComparer.Ordinal));

    public AgentStep<SafetyRiskState> Decide(SafetyRiskState state, BusEvent evt)
    {
        var (updated, touched) = Absorb(state, evt);
        var outputs = new List<AgentOutput>();
        var zones = updated.Zones;

        foreach (var zone in touched.Order(StringComparer.Ordinal))
        {
            var facts = zones[zone];
            var assessment = Assess(updated, zone, evt.SimTimeMs);

            if (assessment.Level != facts.Level)
            {
                outputs.Add(new AgentOutput(
                    Subjects.RiskZone,
                    new RiskZone(zone, assessment.Score, assessment.Level, assessment.Evidence)));
                facts = facts with { Level = assessment.Level };
            }

            var headcount = Headcount(updated, zone);
            if (assessment.Level >= TarpLevel.Orange && assessment.Level > facts.RecommendedAt && headcount > 0)
            {
                outputs.Add(Recommend(zone, assessment, headcount, updated, evt));
                facts = facts with { RecommendedAt = assessment.Level };
            }
            else if (assessment.Level < TarpLevel.Orange)
            {
                facts = facts with { RecommendedAt = TarpLevel.Green };
            }

            zones = zones.SetItem(zone, facts);
        }

        return new AgentStep<SafetyRiskState>(updated with { Zones = zones }, outputs);
    }

    // ---- Fusion ------------------------------------------------------------------------------

    private static (SafetyRiskState State, IReadOnlySet<string> Touched) Absorb(SafetyRiskState state, BusEvent evt)
    {
        var zones = state.Zones;
        var crews = state.Crews;
        var touched = new HashSet<string>(StringComparer.Ordinal);

        void Update(string zone, Func<ZoneFacts, ZoneFacts> change)
        {
            if (zones.TryGetValue(zone, out var facts))
            {
                zones = zones.SetItem(zone, change(facts));
                touched.Add(zone);
            }
        }

        switch (evt.Subject)
        {
            case Subjects.SensorSeismic:
                var seismic = evt.Read<SeismicEvent>();
                Update(seismic.NearZone, f => f with { Seismic = new(seismic.Magnitude, evt.Id, evt.SimTimeMs) });
                break;

            case Subjects.SensorVentVibration:
                var vent = evt.Read<VentVibration>();
                Update(vent.Zone, f => f with { VentAnomaly = vent.Trend == "rising" ? new(vent.Fan, evt.Id, evt.SimTimeMs) : null });
                break;

            case Subjects.BlastFired:
                var blast = evt.Read<BlastFired>();
                Update(blast.Zone, f => f with { Blast = new(blast.Zone, evt.Id, evt.SimTimeMs) });
                foreach (var neighbour in MineLayout.Neighbours(blast.Zone))
                {
                    touched.Add(neighbour);
                }

                break;

            case Subjects.CrewPosition:
                var crew = evt.Read<CrewPosition>();
                if (crews.TryGetValue(crew.CrewId, out var previous))
                {
                    touched.Add(previous.Zone);
                }

                crews = crews.SetItem(crew.CrewId, new CrewFact(crew.Zone, crew.Headcount, evt.Id));
                touched.Add(crew.Zone);
                break;
        }

        touched.RemoveWhere(z => !zones.ContainsKey(z));
        return (state with { Zones = zones, Crews = crews }, touched);
    }

    public sealed record Assessment(double Score, TarpLevel Level, IReadOnlyList<string> Evidence, IReadOnlyList<string> Reasons);

    /// <summary>Fixed, explainable scoring rules evaluated at simulated time <paramref name="now"/>.</summary>
    public static Assessment Assess(SafetyRiskState state, string zone, long now)
    {
        var facts = state.Zones[zone];
        var score = 0.0;
        var evidence = new List<string>();
        var reasons = new List<string>();

        if (facts.Seismic is { } s && now - s.SimTimeMs <= SeismicWindow)
        {
            score += s.Value switch { >= 2.5 => 0.60, >= 1.5 => 0.35, >= 1.0 => 0.25, _ => 0.10 };
            evidence.Add(s.EventId);
            reasons.Add(Inv($"seismic event of magnitude {s.Value:0.0} at {SimClock.Format(s.SimTimeMs)}"));
        }

        if (facts.VentAnomaly is { } v && now - v.SimTimeMs <= VentWindow)
        {
            score += 0.20;
            evidence.Add(v.EventId);
            reasons.Add($"rising vibration on ventilation fan {v.Value}");
        }

        var blast = new[] { zone }.Concat(MineLayout.Neighbours(zone))
            .Select(z => state.Zones[z].Blast)
            .Where(b => b is not null && now - b.SimTimeMs <= BlastWindow)
            .OrderBy(b => b!.SimTimeMs)
            .LastOrDefault();
        if (blast is not null)
        {
            score += 0.15;
            evidence.Add(blast.EventId);
            reasons.Add($"blast in {blast.Value} at {SimClock.Format(blast.SimTimeMs)}");
        }

        var crewHere = state.Crews.Where(c => c.Value.Zone == zone && c.Value.Headcount > 0).ToList();
        if (crewHere.Count > 0)
        {
            score += 0.20;
            evidence.AddRange(crewHere.Select(c => c.Value.EventId));
            reasons.Add($"{crewHere.Sum(c => c.Value.Headcount)} people present ({string.Join(", ", crewHere.Select(c => c.Key))})");
        }

        score = Math.Round(Math.Min(score, 1.0), 2);
        var level = score switch { >= 0.95 => TarpLevel.Red, >= 0.60 => TarpLevel.Orange, >= 0.30 => TarpLevel.Yellow, _ => TarpLevel.Green };
        return new Assessment(score, level, evidence, reasons);
    }

    private static int Headcount(SafetyRiskState state, string zone) =>
        state.Crews.Values.Where(c => c.Zone == zone).Sum(c => c.Headcount);

    // ---- Recommendation ----------------------------------------------------------------------

    private AgentOutput Recommend(string zone, Assessment assessment, int headcount, SafetyRiskState state, BusEvent trigger)
    {
        var tarpId = state.Zones[zone].Seismic is not null ? "TARP-SEIS-002" : "TARP-GEN-001";
        var action = assessment.Level == TarpLevel.Red
            ? $"Evacuate {zone} and adjacent zones now; stop all work until written clearance."
            : $"Withdraw all {headcount} people from {zone}; keep re-entry closed until the area is inspected.";

        var draft = new RiskRecommendation(
            Id: $"rec-{zone}-{assessment.Level.ToString().ToLowerInvariant()}-{trigger.Id}",
            Agent: Name,
            AgentVersion: Version,
            Zone: zone,
            Tarp: new TarpRef(tarpId, assessment.Level),
            Recommendation: action,
            DecisionType: DecisionType.HumanDecision,
            Evidence: assessment.Evidence,
            InputHash: "");
        var inputHash = Hashing.Sha256Of(draft);
        draft = draft with { InputHash = inputHash };

        var level = assessment.Level.ToString().ToLowerInvariant();
        var facts = string.Join("; ", assessment.Reasons);
        var fallback = Inv(
            $"{Capitalise(zone)} is at TARP {level} (score {assessment.Score:0.00}) because of: {facts}. No single system would have alarmed on its own; together they indicate elevated risk while people are in the area.");
        var prompt = RationalePrompt.Render(
        [
            new("zone", zone),
            new("tarpId", tarpId),
            new("level", level),
            new("score", Inv($"{assessment.Score:0.00}")),
            new("signals", string.Join('\n', assessment.Reasons.Select(r => "- " + r))),
            new("recommendation", action),
        ]);

        var final = draft;
        return new AgentOutput(
            Subjects.RiskRecommendation,
            final,
            new RationaleRequest(inputHash, prompt, fallback),
            rationale => final with { Rationale = rationale });
    }

    private static string Inv(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private static string Capitalise(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
