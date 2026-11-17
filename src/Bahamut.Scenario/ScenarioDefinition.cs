namespace Bahamut.Scenario;

/// <summary>Scenario file as written in YAML (see scenarios/*.yaml).</summary>
public sealed class ScenarioDefinition
{
    public string Scenario { get; set; } = "";

    /// <summary>Seed for any randomness (sensor noise etc.). Same seed, same run.</summary>
    public int Seed { get; set; }

    /// <summary>Simulated seconds per real second when the simulator paces the run.</summary>
    public double TimeScale { get; set; } = 1;

    /// <summary>Start of the simulation, e.g. "T-05:00". Initial crew positions are published here.</summary>
    public string Start { get; set; } = "T-05:00";

    public List<CrewDefinition> Crews { get; set; } = [];

    public List<ScenarioStep> Steps { get; set; } = [];
}

public sealed class CrewDefinition
{
    public string Id { get; set; } = "";
    public string Zone { get; set; } = "";
    public int Headcount { get; set; }
}

/// <summary>
/// One line of the script. Exactly one of <see cref="Event"/>, <see cref="Action"/> or <see cref="Pause"/> is set.
/// The other fields are the event's parameters.
/// </summary>
public sealed class ScenarioStep
{
    public string At { get; set; } = "";
    public string? Event { get; set; }
    public string? Action { get; set; }
    public bool Pause { get; set; }
    public string? Note { get; set; }

    public string? Zone { get; set; }
    public string? Near { get; set; }
    public double? Magnitude { get; set; }
    public string? Fan { get; set; }
    public string? Trend { get; set; }
    public string? Crew { get; set; }
    public int? Headcount { get; set; }
    public string? Target { get; set; }
}
