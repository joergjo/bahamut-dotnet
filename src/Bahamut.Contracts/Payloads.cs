namespace Bahamut.Contracts;

public enum TarpLevel
{
    Green,
    Yellow,
    Orange,
    Red,
}

public enum DecisionType
{
    /// <summary>Information only.</summary>
    Advisory,

    /// <summary>The system recommends; only a person may trigger it (evacuation, stop-work).</summary>
    HumanDecision,

    /// <summary>Executed by the deterministic safety layer, never by an agent.</summary>
    Automatic,
}

// Simulated world --------------------------------------------------------------------------

public sealed record BlastFired(string Zone);

public sealed record SeismicEvent(string NearZone, double Magnitude);

public sealed record VentVibration(string Fan, string Zone, string Trend);

public sealed record CrewPosition(string CrewId, string Zone, int Headcount);

// Safety layer and agents -------------------------------------------------------------------

public sealed record ZoneLock(string Zone, bool Locked, string Reason);

public sealed record RiskZone(string Zone, double Score, TarpLevel Level, IReadOnlyList<string> Evidence);

public sealed record TarpRef(string Id, TarpLevel Level);

/// <summary>Explanation text. Produced by the LLM (or a template); never influences a decision.</summary>
public sealed record Rationale(string Text, string Model, string PromptHash, string? PromptVersion = null);

public sealed record RiskRecommendation(
    string Id,
    string Agent,
    string AgentVersion,
    string Zone,
    TarpRef Tarp,
    string Recommendation,
    DecisionType DecisionType,
    IReadOnlyList<string> Evidence,
    string InputHash,
    Rationale? Rationale = null);

/// <summary>Presenter and kill-switch commands, e.g. "cloud.disconnect", "kill", "resume".</summary>
public sealed record ControlCommand(string Action, string? Target = null);
