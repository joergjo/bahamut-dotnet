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
    Evidence<double>? Methane = null,
    Evidence<ProximityAlert>? NearMiss = null,
    TarpLevel Level = TarpLevel.Green,
    TarpLevel RecommendedAt = TarpLevel.Green,
    TarpLevel RejectedAt = TarpLevel.Green);

public sealed record Evidence<T>(T Value, string EventId, long SimTimeMs);

public sealed record CrewFact(string Zone, int Headcount, string EventId);

/// <summary>A recommendation the agent has issued, so a person's decision can be matched to zone and level.</summary>
public sealed record IssuedRecommendation(string Zone, TarpLevel Level);

public sealed record SafetyRiskState(
    ImmutableSortedDictionary<string, ZoneFacts> Zones,
    ImmutableSortedDictionary<string, CrewFact> Crews,
    ImmutableSortedDictionary<string, IssuedRecommendation> Issued);

/// <summary>
/// Safety Risk Agent (autonomy L2: recommends, a person decides).
/// Fuses seismic, ventilation, blast, methane, near-miss and crew data per zone into a score and a TARP level.
/// All scoring is fixed rules on simulated time. The LLM only explains the result.
/// A recommendation is issued once per zone and level; after a person rejects it, the agent does not
/// recommend again for that zone at that level or below (even if the level drops and rises again),
/// only on escalation.
/// Evidence ages out (increment 37): on every clock tick the agent re-scores each zone above green, so a level drops once its
/// evidence is older than its window (seismic 30 min, fan 15 min, blast 60 min, near miss 15 min), and a new <c>risk.zone</c>
/// says so. Ageing only ever lowers a level; nothing is recommended on a tick.
/// </summary>
/// <remarks>
/// Weights and thresholds are demo values, not taken from any real TARP. A methane reading counts
/// with the weight of its own level in <see cref="MethaneTarp"/>, so methane alone reaches at least that
/// level, and other signals can raise it further. A near miss (a proximity alert, increment 25, manned or autonomous truck)
/// alone reaches yellow, never a recommendation on its own; with people present or another signal it can reach orange.
/// </remarks>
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
        new("methane", ["methane", "gas", "firedamp"]),
        new("near miss", ["near miss", "near-miss", "proximity", "collision"]),
    ];

    private static readonly long SeismicWindow = SimClock.Minutes(30);
    private static readonly long VentWindow = SimClock.Minutes(15);
    private static readonly long BlastWindow = SimClock.Minutes(60);
    private static readonly long NearMissWindow = SimClock.Minutes(15);

    public string Name => AgentName;

    public string Version => "0.4.0";

    public IReadOnlyList<string> Subscriptions { get; } =
    [
        Subjects.SensorSeismic,
        Subjects.SensorVentVibration,
        Subjects.BlastFired,
        Subjects.SensorGas,
        Subjects.SensorProximity,
        Subjects.CrewPosition,
        Subjects.HumanDecision,
        Subjects.SimTick,
    ];

    public SafetyRiskState InitialState { get; } = new(
        MineLayout.Zones.ToImmutableSortedDictionary(z => z, _ => new ZoneFacts(), StringComparer.Ordinal),
        ImmutableSortedDictionary.Create<string, CrewFact>(StringComparer.Ordinal),
        ImmutableSortedDictionary.Create<string, IssuedRecommendation>(StringComparer.Ordinal));

    public AgentStep<SafetyRiskState> Decide(SafetyRiskState state, BusEvent evt)
    {
        if (evt.Subject == Subjects.HumanDecision)
        {
            return AgentStep<SafetyRiskState>.Unchanged(TakeNote(state, evt.Read<HumanDecision>()));
        }

        var (updated, touched) = Absorb(state, evt);
        var issued = updated.Issued;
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
            if (evt.Subject != Subjects.SimTick && assessment.Level >= TarpLevel.Orange && assessment.Level > facts.RecommendedAt && assessment.Level > facts.RejectedAt && headcount > 0)
            {
                var (output, id) = Recommend(zone, assessment, headcount, updated, evt);
                outputs.Add(output);
                issued = issued.SetItem(id, new IssuedRecommendation(zone, assessment.Level));
                facts = facts with { RecommendedAt = assessment.Level };
            }
            else if (assessment.Level < TarpLevel.Orange)
            {
                facts = facts with { RecommendedAt = TarpLevel.Green };
            }

            zones = zones.SetItem(zone, facts);
        }

        return new AgentStep<SafetyRiskState>(updated with { Zones = zones, Issued = issued }, outputs);
    }

    /// <summary>A rejection of one of this agent's recommendations suppresses that zone up to that level.</summary>
    private static SafetyRiskState TakeNote(SafetyRiskState state, HumanDecision decision)
    {
        if (decision.Outcome != DecisionOutcome.Rejected || !state.Issued.TryGetValue(decision.RecommendationId, out var issued))
        {
            return state;
        }

        var facts = state.Zones[issued.Zone];
        var rejectedAt = facts.RejectedAt > issued.Level ? facts.RejectedAt : issued.Level;
        return state with { Zones = state.Zones.SetItem(issued.Zone, facts with { RejectedAt = rejectedAt }) };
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

            case Subjects.SensorGas:
                // The latest methane reading of a zone stands until the next one; other gases are not scored.
                var gas = evt.Read<GasReading>();
                if (gas.Gas == GasReading.Methane)
                {
                    Update(gas.Zone, f => f with { Methane = new(gas.Percent, evt.Id, evt.SimTimeMs) });
                }

                break;

            case Subjects.SensorProximity:
                var alert = evt.Read<ProximityAlert>();
                Update(alert.Zone, f => f with { NearMiss = new(alert, evt.Id, evt.SimTimeMs) });
                break;

            case Subjects.SimTick:
                // Re-score every zone above green: evidence may have aged out of its window (increment 37).
                touched.UnionWith(zones.Where(z => z.Value.Level > TarpLevel.Green).Select(z => z.Key));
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

        if (facts.Methane is { } m && MethaneTarp.Level(m.Value) is var gasLevel and > TarpLevel.Green)
        {
            score += gasLevel switch { TarpLevel.Red => 0.95, TarpLevel.Orange => 0.60, _ => 0.30 };
            evidence.Add(m.EventId);
            reasons.Add(Inv($"methane at {m.Value:0.0#}% at {SimClock.Format(m.SimTimeMs)} (methane TARP {Lower(gasLevel)} from {MethaneTarp.Threshold(gasLevel):0.0}%)"));
        }

        if (facts.NearMiss is { } n && now - n.SimTimeMs <= NearMissWindow)
        {
            score += 0.30;
            evidence.Add(n.EventId);
            reasons.Add(Inv($"near miss: a person within {n.Value.Metres:0.#} m of {n.Value.TruckId} at {SimClock.Format(n.SimTimeMs)}"));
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

    private (AgentOutput Output, string Id) Recommend(string zone, Assessment assessment, int headcount, SafetyRiskState state, BusEvent trigger)
    {
        var methane = MethaneLevel(state.Zones[zone]);
        var tarpId = methane > TarpLevel.Green ? MethaneTarp.Id : state.Zones[zone].Seismic is not null ? "TARP-SEIS-002" : "TARP-GEN-001";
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

        var level = Lower(assessment.Level);
        var facts = string.Join("; ", assessment.Reasons);
        var closing = methane >= assessment.Level
            ? $"Methane alone reaches TARP {level}, and with people in the area there is no margin left."
            : "No single system would have alarmed on its own; together they indicate elevated risk while people are in the area.";
        var fallback = Inv(
            $"{Capitalise(zone)} is at TARP {level} (score {assessment.Score:0.00}) because of: {facts}. {closing}");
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
        var output = new AgentOutput(
            Subjects.RiskRecommendation,
            final,
            new RationaleRequest(inputHash, prompt, fallback),
            rationale => final with { Rationale = rationale });
        return (output, final.Id);
    }

    /// <summary>The methane TARP level of the zone's latest reading (green without one).</summary>
    private static TarpLevel MethaneLevel(ZoneFacts facts) => facts.Methane is { } m ? MethaneTarp.Level(m.Value) : TarpLevel.Green;

    private static string Lower(TarpLevel level) => level.ToString().ToLowerInvariant();

    private static string Inv(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private static string Capitalise(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
