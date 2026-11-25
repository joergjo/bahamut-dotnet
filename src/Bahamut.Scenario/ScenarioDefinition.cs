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

    /// <summary>Trucks; each starts at the scenario start on the shortest fixed route to its loading point.</summary>
    public List<TruckDefinition> Trucks { get; set; } = [];

    public List<ScenarioStep> Steps { get; set; } = [];
}

public sealed class TruckDefinition
{
    public string Id { get; set; } = "";

    /// <summary>"autonomous" or "manned".</summary>
    public string Type { get; set; } = "";

    /// <summary>Road node where the truck starts, e.g. "crusher".</summary>
    public string Start { get; set; } = "";

    /// <summary>Zone where the truck loads; its first destination.</summary>
    public string LoadingPoint { get; set; } = "";

    /// <summary>
    /// The truck waits idle at its start until its loading point opens (increment 18g), instead of driving there at once.
    /// Its initial state is published after the other start events with an id of its own sequence, so adding a parked
    /// truck shifts no <c>sim-</c> id.
    /// </summary>
    public bool Parked { get; set; }

    /// <summary>
    /// A truck added after the scenario's ids were fixed (increment 26b): it starts like any other, but its initial state is
    /// published after the other start events with an id of its own sequence (<c>extra-0001</c>), so it shifts no <c>sim-</c> id.
    /// </summary>
    public bool Extra { get; set; }
}

public sealed class CrewDefinition
{
    public string Id { get; set; } = "";
    public string Zone { get; set; } = "";
    public int Headcount { get; set; }

    /// <summary>Optional: the people in the crew; if given, their number must equal <see cref="Headcount"/>.</summary>
    public List<MemberDefinition> Members { get; set; } = [];
}

public sealed class MemberDefinition
{
    public string Id { get; set; } = "";
    public string Qualification { get; set; } = "";

    /// <summary>Hours worked in the current shift at the scenario start.</summary>
    public double HoursWorked { get; set; }
}

/// <summary>
/// One line of the script. Exactly one of <see cref="Event"/>, <see cref="Action"/>, <see cref="Decision"/>, <see cref="Pause"/>,
/// <see cref="Caption"/> or <see cref="EndCard"/> is set. The other fields are the event's parameters.
/// </summary>
public sealed class ScenarioStep
{
    public string At { get; set; } = "";
    public string? Event { get; set; }
    public string? Action { get; set; }
    public bool Pause { get; set; }

    /// <summary>For a <c>pause:</c> step: what the act is about; shown in the header and as the map's caption.</summary>
    public string? Note { get; set; }

    /// <summary>
    /// A caption step (increment 18d): one line at the bottom of the map from here on, for a moment without a pause.
    /// Only the live simulator publishes it; the kernel and the golden logs never see it.
    /// </summary>
    public string? Caption { get; set; }

    /// <summary>
    /// An end card step (increment 18e): the show's key sentences, one per line, over the map from here on while the clock
    /// runs on behind them. Published like a caption, by the live simulator only.
    /// </summary>
    public List<string>? EndCard { get; set; }

    public string? Zone { get; set; }
    public string? Near { get; set; }
    public double? Magnitude { get; set; }
    public string? Fan { get; set; }
    public string? Trend { get; set; }

    /// <summary>For a <c>sensor.gas</c> step: the detector's id.</summary>
    public string? Sensor { get; set; }

    /// <summary>For a <c>sensor.gas</c> step: the gas measured (default "methane").</summary>
    public string? Gas { get; set; }

    /// <summary>For a <c>sensor.gas</c> step: the reading in percent by volume.</summary>
    public double? Percent { get; set; }

    /// <summary>For a <c>sensor.proximity</c> step: the truck the person is close to (increment 25).</summary>
    public string? Truck { get; set; }

    /// <summary>For a <c>sensor.proximity</c> step: how close the person is, in metres.</summary>
    public double? Metres { get; set; }
    public string? Crew { get; set; }

    /// <summary>For a <c>survey.report</c> step: what the survey says about the zone (default "cleared").</summary>
    public string? Status { get; set; }

    /// <summary>
    /// For a <c>caption:</c> step right after a pause at the same time (increment 18g): the sources whose outputs at that
    /// time the control room holds back with the caption until the presenter's next Continue (a chapter).
    /// </summary>
    public List<string>? Holds { get; set; }
    public int? Headcount { get; set; }
    public string? Target { get; set; }

    /// <summary>For a <c>decision:</c> step: "approved" or "rejected".</summary>
    public string? Decision { get; set; }

    /// <summary>For a <c>decision:</c> step: id of the recommendation decided on.</summary>
    public string? Recommendation { get; set; }

    /// <summary>For a <c>decision:</c> step: who decides (default "safety-officer").</summary>
    public string? Role { get; set; }

    /// <summary>For a <c>decision:</c> step: the person, by name (increment 29; default the control room's person in the role, <see cref="Staff"/>).</summary>
    public string? Person { get; set; }

    public string? Comment { get; set; }
}
