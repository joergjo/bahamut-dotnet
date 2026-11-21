namespace Bahamut.Contracts;

/// <summary>
/// The haul cycle (increment 26a): a truck loads at its loading point, hauls the load to the crusher, dumps it and drives back.
/// The fleet runs it by itself; an autonomous truck's next leg is a proposal the safety envelope judges like any other route.
/// All values are demo values.
/// </summary>
public static class HaulCycle
{
    /// <summary>Time to load a truck at a loading point; one truck loads at a time.</summary>
    public static readonly long LoadTime = SimClock.Minutes(4);

    /// <summary>Time to dump a load at the crusher; one truck dumps at a time.</summary>
    public static readonly long DumpTime = SimClock.Minutes(2);

    /// <summary>How long a manned truck's driver takes to follow Fleet Dispatch's advice (increment 26b; a radio call).</summary>
    public static readonly long DriverDelay = SimClock.Minutes(2);

    /// <summary><c>ProposedBy</c> of a leg the fleet proposes for an autonomous truck itself; no agent, no rationale.</summary>
    public const string Proposer = "haul-cycle";

    /// <summary>The route of a cycle leg: the shortest fixed route (Fleet Dispatch tries the others when it is rejected).</summary>
    public static IReadOnlyList<string> Leg(string from, string to) => MineLayout.Routes(from, to)[0];

    /// <summary>Where a truck's next leg goes: the crusher with a load, its loading point without.</summary>
    public static string NextStop(FleetState truck)
    {
        ArgumentNullException.ThrowIfNull(truck);
        return truck.Loaded ? MineLayout.Crusher : truck.LoadingPoint;
    }
}
