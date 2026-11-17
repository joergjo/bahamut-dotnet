namespace Bahamut.Contracts;

/// <summary>All bus subjects. Everything lives below "bahamut." so one JetStream stream captures the audit trail.</summary>
public static class Subjects
{
    public const string Prefix = "bahamut";
    public const string All = "bahamut.>";

    // Simulated world
    public const string BlastFired = "bahamut.blast.fired";
    public const string SensorSeismic = "bahamut.sensor.seismic";
    public const string SensorVentVibration = "bahamut.sensor.vent.vibration";
    public const string SensorGas = "bahamut.sensor.gas";
    public const string CrewPosition = "bahamut.crew.position";
    public const string FleetState = "bahamut.fleet.state";

    // Deterministic safety layer
    public const string ZoneLock = "bahamut.zone.lock";
    public const string FleetHalt = "bahamut.fleet.halt";
    public const string EnvelopeVerdict = "bahamut.envelope.verdict";
    public const string FleetCommandApproved = "bahamut.fleet.cmd.approved";

    // Agents
    public const string RiskZone = "bahamut.risk.zone";
    public const string RiskRecommendation = "bahamut.risk.recommendation";
    public const string FleetCommandProposed = "bahamut.fleet.cmd.proposed";
    public const string FleetRecommendation = "bahamut.fleet.recommendation";
    public const string MaintenanceWindowProposed = "bahamut.maint.window.proposed";
    public const string ShiftRosterProposed = "bahamut.shift.roster.proposed";

    // People and control
    public const string HumanDecision = "bahamut.human.decision";
    public const string Control = "bahamut.control";

    public static string KillSwitch(string agentName) => $"bahamut.control.killswitch.{agentName}";

    /// <summary>Maps a short scenario name such as "blast.fired" to its full subject.</summary>
    public static string FromShortName(string shortName) => $"{Prefix}.{shortName}";
}
