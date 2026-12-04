using System.Text.Json.Serialization;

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

    /// <summary>
    /// An agent acts on its own (autonomy L3) once the safety envelope has checked it; a person can cancel it (increment 23:
    /// Maintenance books a routine window).
    /// </summary>
    Autonomous,
}

// Simulated world --------------------------------------------------------------------------

public sealed record BlastFired(string Zone);

public sealed record SeismicEvent(string NearZone, double Magnitude);

public sealed record VentVibration(string Fan, string Zone, string Trend);

/// <summary>
/// A gas detector's reading in <paramref name="Zone"/>, in percent by volume. Only <see cref="Methane"/>
/// is evaluated so far (<see cref="MethaneTarp"/>); readings of other gases are logged only.
/// </summary>
public sealed record GasReading(string Sensor, string Zone, string Gas, double Percent)
{
    public const string Methane = "methane";
}

/// <summary>
/// A survey report on <paramref name="Zone"/> (increment 18g). <see cref="Cleared"/> says the zone may be entered again.
/// It is information, not a release: only the safety layer's own rules or a person lift a lock.
/// </summary>
public sealed record SurveyReport(string Zone, string Status)
{
    public const string Cleared = "cleared";
}

/// <summary>
/// The collision avoidance system's alert (increment 25): a person within <paramref name="Metres"/> of truck
/// <paramref name="TruckId"/> in <paramref name="Zone"/>, manned or autonomous. It sees people the crews' positions do not
/// show (a surveyor on foot, a crew member off its section). Safety Risk scores it as a near miss; for an autonomous truck the
/// exclusion zone controller halts that truck at once (rule X6).
/// </summary>
public sealed record ProximityAlert(string TruckId, string Zone, double Metres);

/// <summary>One person in a crew. <paramref name="HoursWorked"/>: hours worked in the current shift at the scenario start.</summary>
public sealed record CrewMember(string Id, string Qualification, double HoursWorked);

/// <summary>Where a crew is. <paramref name="Members"/> is set when the scenario lists the people (null otherwise).</summary>
public sealed record CrewPosition(string CrewId, string Zone, int Headcount, IReadOnlyList<CrewMember>? Members = null);

public enum TruckType
{
    Autonomous,
    Manned,
}

public enum TruckStatus
{
    /// <summary>At <see cref="FleetState.Node"/>, no route to drive.</summary>
    Idle,

    /// <summary>Driving <see cref="FleetState.Route"/>; <see cref="FleetState.Node"/> is the last node passed.</summary>
    EnRoute,

    /// <summary>Stopped by <c>fleet.halt</c>; ignores commands.</summary>
    Halted,

    /// <summary>
    /// Autonomous truck stopped because the dispatch agent was switched off; waits for a person to
    /// dispatch it and ignores further commands from the dispatch agent.
    /// </summary>
    ManualDispatch,

    /// <summary>
    /// Autonomous truck stopped by the fleet simulator itself because the safety layer's heartbeat is missing
    /// (<see cref="Heartbeat.MissedLimit"/> ticks in a row, increment 20); ignores commands. When heartbeats return it is
    /// idle again (or back in manual dispatch) and waits for dispatch or a person to send it.
    /// </summary>
    FailSafe,

    /// <summary>
    /// At its loading point, loading (increment 26a, <see cref="HaulCycle.LoadTime"/>), or waiting its turn there: one truck
    /// loads at a time. Then it hauls the load to the crusher.
    /// </summary>
    Loading,

    /// <summary>At the crusher, dumping its load (<see cref="HaulCycle.DumpTime"/>), or waiting its turn; then back to its loading point.</summary>
    Dumping,
}

/// <summary>One truck as the simulator sees it. Published at start and on every change.</summary>
/// <param name="Route">Current assignment from its first to its last node; empty when there is none.</param>
/// <param name="CommandId">Approved command the truck is executing, if any (null for the scenario's initial plan).</param>
/// <param name="Loaded">The truck carries a load to the crusher (increment 26a); left out of the JSON when false.</param>
public sealed record FleetState(
    string TruckId,
    TruckType Type,
    string Node,
    TruckStatus Status,
    string LoadingPoint,
    IReadOnlyList<string> Route,
    string? CommandId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Loaded = false);

/// <summary>
/// A driving command on a fixed route. Agents publish it on <c>fleet.cmd.proposed</c>; only the
/// safety envelope republishes it on <c>fleet.cmd.approved</c>, and only that is executed.
/// A route with a single node (the truck's current node) means "stop here".
/// A person dispatching a truck by hand proposes on the same subject with <see cref="Controller"/> as
/// <c>ProposedBy</c>; the envelope judges it like any other proposal (decision 0005, increment 16).
/// </summary>
/// <param name="Evidence">Ids of the events that led to the proposal.</param>
/// <param name="Rationale">Explanation text; never influences the envelope.</param>
public sealed record FleetCommand(
    string Id,
    string TruckId,
    IReadOnlyList<string> Route,
    string ProposedBy,
    string Reason,
    IReadOnlyList<string>? Evidence = null,
    Rationale? Rationale = null)
{
    /// <summary><c>ProposedBy</c> of a person's dispatch command (from the inbox).</summary>
    public const string Controller = "controller";
}

/// <summary>
/// Advice to a manned truck's driver (increment 26b, <see cref="DecisionType.Advisory"/>): load at <paramref name="LoadingPoint"/>
/// from now on. A driver decides: the simulated driver follows it after <see cref="HaulCycle.DriverDelay"/>, from the node the
/// truck last passed (its next empty leg when it carries a load).
/// </summary>
/// <param name="Reason">Why, in words: the loading point closed, or another one finishes the next load earlier.</param>
public sealed record FleetAdvice(
    string Id,
    string Agent,
    string AgentVersion,
    string TruckId,
    string LoadingPoint,
    string Reason,
    DecisionType DecisionType,
    IReadOnlyList<string> Evidence,
    string InputHash,
    Rationale? Rationale = null);

/// <summary>A dispatch recommendation for a person, e.g. "manual dispatch" when no route was approved.</summary>
public sealed record FleetRecommendation(
    string Id,
    string Agent,
    string AgentVersion,
    string TruckId,
    string Recommendation,
    DecisionType DecisionType,
    IReadOnlyList<string> Evidence,
    string InputHash,
    Rationale? Rationale = null);

/// <summary>One envelope rule a command breaks, e.g. ("E3", "section-5-ramp is adjacent to section-4 at orange").</summary>
public sealed record RuleViolation(string Rule, string Detail);

/// <summary>The safety envelope's decision on a proposed <see cref="FleetCommand"/>; every violated rule is listed.</summary>
public sealed record EnvelopeVerdict(string CommandId, string TruckId, bool Approved, IReadOnlyList<RuleViolation> Violations);

/// <summary>
/// The safety envelope's decision on a maintenance window an agent wants to book on its own (increment 23,
/// <see cref="DecisionType.Autonomous"/>); every violated rule is listed. Approved, the envelope publishes the window on
/// <c>maint.window.booked</c>.
/// </summary>
public sealed record MaintenanceVerdict(string WindowId, string Equipment, string Zone, long StartSimTimeMs, bool Approved, IReadOnlyList<RuleViolation> Violations);

/// <summary>
/// The safety envelope takes back a booking it let an agent make (increment 34): its zone was locked before the window
/// started (E8), or the window broke E8-E10 when it started. The agent's window then goes to a person, as a rejected
/// booking does.
/// </summary>
public sealed record MaintenanceWithdrawal(string WindowId, string Equipment, string Zone, long StartSimTimeMs, IReadOnlyList<RuleViolation> Violations);

// Safety layer and agents -------------------------------------------------------------------

/// <summary>Zone locked or released by the exclusion zone controller. <paramref name="UntilSimTimeMs"/>: earliest release while locked.</summary>
public sealed record ZoneLock(string Zone, bool Locked, string Reason, long? UntilSimTimeMs = null);

/// <summary>
/// Stop all autonomous vehicles in <paramref name="Zone"/> now. Issued only by the deterministic safety layer. With
/// <paramref name="TruckId"/> (rule X6 ahead, increment 33; a proximity alert, increment 25) it stops only that truck, at the
/// node it is at (<paramref name="Zone"/>, which may be the decline or the crusher); the zone itself is not closed.
/// </summary>
public sealed record FleetHalt(
    string Zone,
    string Reason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TruckId = null);

/// <summary>
/// Every cause of the halt in <paramref name="Zone"/> has cleared (rule X5). Issued only by the deterministic safety layer.
/// With <paramref name="TruckId"/>, it lifts that one truck's halt (rule X6 ahead, increment 33; a proximity alert, increment 25).
/// </summary>
public sealed record FleetHaltLifted(
    string Zone,
    string Reason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TruckId = null);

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

/// <summary>
/// A proposed maintenance window for one piece of equipment, in simulated time.
/// <paramref name="Supersedes"/> names the earlier proposal this one replaces (e.g. when brought forward).
/// <paramref name="RequiredQualification"/> is who must do the work (e.g. "fitter" for a fan, increment 18e).
/// </summary>
public sealed record MaintenanceWindow(
    string Id,
    string Agent,
    string AgentVersion,
    string Equipment,
    string Zone,
    string RequiredQualification,
    long StartSimTimeMs,
    long EndSimTimeMs,
    bool BroughtForward,
    string Reason,
    DecisionType DecisionType,
    IReadOnlyList<string> Evidence,
    string InputHash,
    string? Supersedes = null,
    Rationale? Rationale = null);

public enum DecisionOutcome
{
    Approved,
    Rejected,
}

/// <summary>
/// A person's decision on a recommendation (safety officer, controller). Scripted in kernel runs,
/// from the inbox live. Only the simulated world acts on it; agents may only take note.
/// </summary>
/// <param name="Person">Who decided, by name (increment 29, <see cref="Staff"/>): the person signed in to the control room, or the
/// scenario's scripted person. Null (and not serialized) only for events written before increment 29.</param>
public sealed record HumanDecision(
    string RecommendationId,
    DecisionOutcome Outcome,
    string Role,
    string? Comment = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Person = null);

/// <summary>
/// A command a person starts on <c>bahamut.human.command</c> (increment 21), not an answer to a recommendation. Only a person
/// gives one: components act on it only when it comes from a people's source (<see cref="FromPerson"/>). Every kind
/// restricts, or lifts only what a person's command of the same level imposed:
/// <list type="bullet">
/// <item><see cref="StopWork"/> / <see cref="ResumeWork"/> (with <paramref name="Zone"/>): the exclusion zone controller locks the
/// zone and halts autonomous vehicles there (rule X7); only a person's resume-work lifts it.</item>
/// <item><see cref="Evacuate"/> (with <paramref name="Zone"/>): the crew simulator withdraws every crew in the zone, as after an
/// approved withdrawal (decision 0004).</item>
/// <item><see cref="AutonomyOff"/> / <see cref="AutonomyOn"/>: the fleet simulator stops every autonomous truck in manual dispatch
/// and ignores the dispatch agent while autonomy is off.</item>
/// <item><see cref="AgentsOff"/> / <see cref="AgentsOn"/>: a site-wide kill switch, as if every agent's switch were engaged (E6
/// for every agent); the agents' own switches are kept.</item>
/// <item><see cref="CancelBooking"/> (with <paramref name="Item"/>, increment 23): a person takes back what an agent did on its
/// own, a maintenance window it booked. Maintenance drops the booking and does not book that equipment again in this run.</item>
/// </list>
/// <paramref name="Role"/> is the role the person acted in, e.g. "safety-officer" or "controller"; <paramref name="Person"/> who
/// it was, by name (increment 29, <see cref="Staff"/>).
/// </summary>
/// <param name="Item">The id of what the command acts on: the booked window for <see cref="CancelBooking"/>; else null (and not serialized).</param>
/// <param name="Person">Who gave the command, by name; null (and not serialized) only for events written before increment 29.</param>
public sealed record HumanCommand(
    string Kind,
    string Role,
    string? Zone = null,
    string? Comment = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Item = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Person = null)
{
    public const string StopWork = "stop-work";
    public const string ResumeWork = "resume-work";
    public const string Evacuate = "evacuate";
    public const string AutonomyOff = "autonomy-off";
    public const string AutonomyOn = "autonomy-on";
    public const string AgentsOff = "agents-off";
    public const string AgentsOn = "agents-on";
    public const string CancelBooking = "cancel-booking";

    /// <summary>Every kind, in the order the control room offers them.</summary>
    public static IReadOnlyList<string> Kinds { get; } = [StopWork, ResumeWork, Evacuate, AutonomyOff, AutonomyOn, AgentsOff, AgentsOn, CancelBooking];

    /// <summary>The kinds that name a zone.</summary>
    public static IReadOnlyList<string> ZoneKinds { get; } = [StopWork, ResumeWork, Evacuate];

    /// <summary>
    /// Where a person's events come from: the script (<c>simulator</c>), the inbox and the presenter panel (the control room's
    /// commands). An agent's or the safety layer's event on <c>human.command</c> is ignored, so nothing an agent publishes
    /// can lift a person's lock.
    /// </summary>
    public static IReadOnlyList<string> PeopleSources { get; } = [ScenarioRun.Source, "inbox", "presenter-panel"];

    /// <summary>True for a kind that switches something off or stops work (shown as an alert).</summary>
    [JsonIgnore]
    public bool Restricts => Kind is StopWork or Evacuate or AutonomyOff or AgentsOff;

    /// <summary>The command in <paramref name="evt"/> if it is a person's <c>human.command</c> of a known kind (with a known zone where one is needed); null otherwise.</summary>
    public static HumanCommand? FromPerson(BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        if (evt.Subject != Subjects.HumanCommand || !PeopleSources.Contains(evt.Source))
        {
            return null;
        }

        var command = evt.Read<HumanCommand>();
        var zoneOk = ZoneKinds.Contains(command.Kind) ? command.Zone is { } zone && MineLayout.IsKnown(zone) : command.Zone is null;
        var itemOk = command.Kind == CancelBooking ? !string.IsNullOrWhiteSpace(command.Item) : command.Item is null;
        return Kinds.Contains(command.Kind) && zoneOk && itemOk && !string.IsNullOrWhiteSpace(command.Role) ? command : null;
    }
}

/// <summary>State of the live simulator, reported on <c>bahamut.sim.status</c>.</summary>
public enum SimState
{
    Running,

    /// <summary>At a presenter pause.</summary>
    Paused,

    /// <summary>At a gate: a scripted step handed over to a person (decision 0008).</summary>
    Waiting,

    Finished,

    /// <summary>In panel mode: no run in progress; waiting for the presenter to start one.</summary>
    Ready,
}

/// <summary>
/// The live simulator's state; the event's <c>SimTimeMs</c> is the simulator's current time.
/// At a gate, <paramref name="WaitingFor"/> names the role and what it should decide, e.g.
/// ("safety-officer", "rec-section-4-orange-sim-0007"). For a scripted decision, <paramref name="ScriptedOutcome"/> and
/// <paramref name="ScriptedComment"/> say what the script would have decided (increment 18e): the inbox offers the
/// comment and marks the button, and the person still decides.
/// </summary>
public sealed record SimStatus(
    SimState State,
    string? Note = null,
    string? WaitingForRole = null,
    string? WaitingFor = null,
    DecisionOutcome? ScriptedOutcome = null,
    string? ScriptedComment = null)
{
    /// <summary>
    /// The note of the last <see cref="SimState.Finished"/> status, when the clock stops after the script (decision 0013): the
    /// run is over. The <see cref="SimState.Finished"/> status before it only ends the script.
    /// </summary>
    public const string ClockStopped = "clock stopped";
}

/// <summary>A tick of the simulated clock on <c>bahamut.sim.tick</c>; the event's <c>SimTimeMs</c> is the time. Carries nothing else.</summary>
public sealed record SimTick;

/// <summary>
/// A sign of life on <c>bahamut.heartbeat.&lt;component&gt;</c> (increment 20): published on every clock tick by the safety
/// layer (<see cref="SafetyLayer"/>, read by the fleet simulator) and by every agent that is not switched off (the envelope
/// reads <c>safety-risk</c>'s). The event's <c>SimTimeMs</c> is the tick's time. The kernel does not log heartbeats, like
/// ticks; what their absence causes (a fail-safe stop, an E4 rejection) is logged.
/// </summary>
public sealed record Heartbeat(string Component)
{
    /// <summary>The safety host's heartbeat: exclusion zone controller and envelope are running.</summary>
    public const string SafetyLayer = "safety-layer";

    /// <summary>Missed heartbeats tolerated: the tick after this many ticks without a heartbeat counts as a failure.</summary>
    public const int MissedLimit = 2;

    /// <summary>The heartbeat of <paramref name="component"/> at a tick; its id names the component and the time.</summary>
    public static BusEvent At(string component, long simTimeMs)
    {
        ArgumentNullException.ThrowIfNull(component);
        return BusEvent.Create($"{component}-heartbeat-{SimClock.Format(simTimeMs)}", Subjects.Heartbeat(component), simTimeMs, component, new Heartbeat(component));
    }
}

/// <summary>
/// One line for the audience on <c>bahamut.sim.caption</c>: what the act is about, shown at the bottom of the map until
/// the next caption (increment 18d). From the scenario's pause notes and <c>caption:</c> steps; for people only.
/// <paramref name="EndCard"/> is set by an <c>endCard:</c> step (increment 18e): the show's key sentences, shown over the
/// map while the clock runs on behind them.
/// <paramref name="Holds"/> makes it a chapter (increment 18g): a caption step right after a pause at the same time comes
/// with that pause, and the control room holds it back, with the outputs of these sources at its time, until the
/// presenter's next Continue reveals them (presentation only; the simulator stays paused).
/// </summary>
public sealed record SimCaption(string Text, IReadOnlyList<string>? EndCard = null, IReadOnlyList<string>? Holds = null)
{
    /// <summary>A chapter caption: shown, with what it holds back, on the presenter's next Continue.</summary>
    [JsonIgnore]
    public bool IsChapter => Holds is { Count: > 0 };
}

/// <summary>
/// A presenter command for the simulator in panel mode, on <c>bahamut.sim.control</c>. <paramref name="Speed"/>
/// multiplies the scenario's time scale (only with <see cref="SetSpeed"/>).
/// </summary>
public sealed record SimControl(string Action, double? Speed = null)
{
    public const string Start = "start";

    /// <summary>Continue at a pause, or skip a gate without deciding.</summary>
    public const string Continue = "continue";

    public const string SetSpeed = "speed";

    /// <summary>Abort the current run; the next start begins from the scenario's start.</summary>
    public const string Reset = "reset";
}

/// <summary>One person in a proposed reassignment, with the hours they would have worked by its end.</summary>
public sealed record RosterAssignment(string PersonId, string Qualification, double HoursWorked, double ProjectedHours, bool FatigueViolation);

/// <summary>
/// A qualification the shift lacks (increment 24), flagged on a roster with the same weight as fatigue.
/// <paramref name="Rule"/> is <see cref="SupervisorRule"/> (a working section without a supervisor) or <see cref="EquipmentRule"/>
/// (failing equipment whose work needs a qualification nobody on shift has).
/// </summary>
public sealed record SkillGap(string Rule, string Qualification, string Detail, string? Zone = null, string? Equipment = null)
{
    public const string SupervisorRule = "supervisor";
    public const string EquipmentRule = "equipment";
}

/// <summary>
/// A proposed reassignment of a crew (shift planning; a recommendation for the shift boss).
/// <paramref name="Violations"/> lists every flagged rule breach in words: the fatigue limit, and since increment 24 the
/// skills the shift lacks, which <paramref name="SkillGaps"/> also lists (null, and left out of the JSON, when there are none).
/// </summary>
public sealed record ShiftRosterProposal(
    string Id,
    string Agent,
    string AgentVersion,
    string CrewId,
    string FromZone,
    string ToZone,
    long UntilSimTimeMs,
    IReadOnlyList<RosterAssignment> Members,
    IReadOnlyList<string> Violations,
    DecisionType DecisionType,
    IReadOnlyList<string> Evidence,
    string InputHash,
    Rationale? Rationale = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<SkillGap>? SkillGaps = null);

/// <summary>
/// Kill-switch commands: <see cref="Kill"/> and <see cref="Resume"/> go on the target agent's kill-switch subject.
/// </summary>
public sealed record ControlCommand(string Action, string? Target = null)
{
    public const string Kill = "kill";
    public const string Resume = "resume";

    /// <summary>Any action other than "resume" on a kill-switch subject switches the agent off (fail-safe).</summary>
    [JsonIgnore]
    public bool SwitchesOff => Action != Resume;
}
