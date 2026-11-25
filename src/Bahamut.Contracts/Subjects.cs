namespace Bahamut.Contracts;

/// <summary>
/// All bus subjects. Everything lives below "bahamut."; two JetStream streams keep it, split by the subject's first token
/// (increment 31, <c>Messaging.AuditStreams</c>): a new first token must go into one of them.
/// </summary>
public static class Subjects
{
    public const string Prefix = "bahamut";
    public const string All = "bahamut.>";

    // Simulated world
    public const string BlastFired = "bahamut.blast.fired";
    public const string SensorSeismic = "bahamut.sensor.seismic";
    public const string SensorVentVibration = "bahamut.sensor.vent.vibration";
    public const string SensorGas = "bahamut.sensor.gas";

    /// <summary>The collision avoidance system's alert: a person close to a truck, manned or autonomous (increment 25).</summary>
    public const string SensorProximity = "bahamut.sensor.proximity";
    public const string CrewPosition = "bahamut.crew.position";
    public const string FleetState = "bahamut.fleet.state";

    /// <summary>
    /// A surveyor's report on a zone (increment 18g), e.g. "cleared for re-entry". Only Fleet Dispatch reads it; the safety
    /// layer ignores it, because only its own rules or a person lift a lock.
    /// </summary>
    public const string SurveyReport = "bahamut.survey.report";

    // Deterministic safety layer
    public const string ZoneLock = "bahamut.zone.lock";
    public const string FleetHalt = "bahamut.fleet.halt";

    /// <summary>A halt's cause has cleared; halted autonomous vehicles in the zone may be dispatched again (rule X5).</summary>
    public const string FleetHaltLifted = "bahamut.fleet.halt.lifted";
    public const string EnvelopeVerdict = "bahamut.envelope.verdict";
    public const string FleetCommandApproved = "bahamut.fleet.cmd.approved";

    /// <summary>The envelope's decision on a window an agent wants to book on its own (increment 23).</summary>
    public const string MaintenanceVerdict = "bahamut.envelope.maint.verdict";

    /// <summary>A maintenance window the envelope let an agent book (increment 23): the proposal, unchanged, like an approved command.</summary>
    public const string MaintenanceWindowBooked = "bahamut.maint.window.booked";

    /// <summary>A booking the envelope takes back (increment 34): its zone was locked, or the window broke E8-E10 when it started.</summary>
    public const string MaintenanceWindowWithdrawn = "bahamut.maint.window.withdrawn";

    // Agents
    public const string RiskZone = "bahamut.risk.zone";
    public const string RiskRecommendation = "bahamut.risk.recommendation";
    public const string FleetCommandProposed = "bahamut.fleet.cmd.proposed";
    public const string FleetRecommendation = "bahamut.fleet.recommendation";

    /// <summary>
    /// Fleet Dispatch's advice to a manned truck's driver (increment 26b): load at another loading point. A driver decides; the
    /// simulated driver follows it after a radio delay. Never a driving command, never judged by the envelope.
    /// </summary>
    public const string FleetAdvice = "bahamut.fleet.advice";
    public const string MaintenanceWindowProposed = "bahamut.maint.window.proposed";
    public const string ShiftRosterProposed = "bahamut.shift.roster.proposed";

    // People and control
    public const string HumanDecision = "bahamut.human.decision";

    /// <summary>
    /// A command a person starts (increment 21): stop-work or resume-work in a zone, evacuate a zone, autonomy off or on, all
    /// agents off or on. The safety layer and the simulated world execute it; agents only observe it.
    /// </summary>
    public const string HumanCommand = "bahamut.human.command";
    public const string Control = "bahamut.control";

    /// <summary>
    /// The live simulator's state (running, paused, waiting at a gate, finished) with its simulated time.
    /// Never in the kernel; people's events take their time from it (decision 0008).
    /// </summary>
    public const string SimStatus = "bahamut.sim.status";

    /// <summary>
    /// The simulated clock: one tick per simulated minute while the simulator runs (not at pauses and gates),
    /// so time-based effects (trucks arriving, locks and halts released) happen on time without a scripted event.
    /// A world event; the kernel feeds the same ticks but does not log them (decision 0013).
    /// </summary>
    public const string SimTick = "bahamut.sim.tick";

    /// <summary>
    /// The act caption at the bottom of the map (increment 18d). Only the live simulator publishes it, and no component
    /// sees it (<c>ComponentHost</c> skips it, the kernel never plays it), so it cannot change a decision or the golden logs.
    /// </summary>
    public const string SimCaption = "bahamut.sim.caption";

    /// <summary>Presenter commands for the simulator in panel mode: start, continue, speed, reset (decision 0009).</summary>
    public const string SimControl = "bahamut.sim.control";

    /// <summary>Prefix of every heartbeat subject (increment 20); the component's name follows.</summary>
    public const string HeartbeatPrefix = "bahamut.heartbeat.";

    /// <summary>The heartbeat subject of <paramref name="component"/>, e.g. <c>bahamut.heartbeat.safety-layer</c>.</summary>
    public static string Heartbeat(string component) => HeartbeatPrefix + component;

    /// <summary>True for any heartbeat: a sign of life, never a row in the feed or a step on stage.</summary>
    public static bool IsHeartbeat(string subject)
    {
        ArgumentNullException.ThrowIfNull(subject);
        return subject.StartsWith(HeartbeatPrefix, StringComparison.Ordinal);
    }

    /// <summary>Prefix of every kill-switch subject; the agent's name follows.</summary>
    public const string KillSwitchPrefix = "bahamut.control.killswitch.";

    public static string KillSwitch(string agentName) => KillSwitchPrefix + agentName;

    /// <summary>True for a kill-switch subject; <paramref name="agentName"/> is the agent it switches.</summary>
    public static bool IsKillSwitch(string subject, out string agentName)
    {
        ArgumentNullException.ThrowIfNull(subject);
        var match = subject.StartsWith(KillSwitchPrefix, StringComparison.Ordinal) && subject.Length > KillSwitchPrefix.Length;
        agentName = match ? subject[KillSwitchPrefix.Length..] : "";
        return match;
    }

    /// <summary>Maps a short scenario name such as "blast.fired" to its full subject.</summary>
    public static string FromShortName(string shortName) => $"{Prefix}.{shortName}";
}
