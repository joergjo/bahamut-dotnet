namespace Bahamut.Contracts;

/// <summary>
/// How a scenario run starts on the bus. Every compiled scenario's first event is <see cref="FirstEventId"/>
/// from <see cref="Source"/>; live hosts and UI models start over when they see it (decision 0009).
/// </summary>
public static class ScenarioRun
{
    /// <summary>Source of every scripted event (the simulator).</summary>
    public const string Source = "simulator";

    /// <summary>Id of the first event of every compiled scenario.</summary>
    public const string FirstEventId = "sim-0001";

    /// <summary>True when <paramref name="evt"/> starts a new scenario run.</summary>
    public static bool Starts(BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        return evt.Source == Source && evt.Id == FirstEventId;
    }
}
