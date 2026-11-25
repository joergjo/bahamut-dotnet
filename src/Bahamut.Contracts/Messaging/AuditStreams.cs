namespace Bahamut.Contracts.Messaging;

/// <summary>
/// A JetStream stream that keeps part of the bus (increment 31): its name, the subjects it captures and how long it keeps
/// them (<paramref name="MaxAge"/>; JetStream drops older messages on its own).
/// </summary>
/// <param name="Purpose">Why it keeps what it keeps, in words (docs/governance.md).</param>
public sealed record AuditStream(string Name, IReadOnlyList<string> Subjects, TimeSpan MaxAge, string Purpose)
{
    /// <summary>True if this stream keeps <paramref name="subject"/>.</summary>
    public bool Captures(string subject) => SubjectMatcher.MatchesAny(Subjects, subject);
}

/// <summary>
/// Where the bus is kept, and for how long (increment 31, decision 0021, <c>docs/governance.md</c>). Two streams with
/// different retention, and every subject in exactly one of them (a test pins it against <see cref="Contracts.Subjects"/>
/// and both golden logs):
/// <list type="bullet">
/// <item><see cref="Operations"/>: the audit trail the Mine Health and Safety Act asks for (evidence, scores, proposals,
/// verdicts, locks and halts, people's decisions and commands, with the person's name). Demo value: three years.</item>
/// <item><see cref="WorkerData"/>: data about workers that POPIA asks to keep no longer than its purpose needs (where a crew
/// is and who is in it, rosters with hours worked). Demo value: 30 days.</item>
/// </list>
/// Nobody may delete or purge either stream (<see cref="BusPermissions.StreamSetup"/>): only their age removes messages.
/// A new top-level subject token must be added to one of them.
/// </summary>
public static class AuditStreams
{
    public const string OperationsName = "BAHAMUT";
    public const string WorkerDataName = "BAHAMUT_PEOPLE";

    /// <summary>The audit trail: everything on the bus but worker data.</summary>
    public static AuditStream Operations { get; } = new(
        OperationsName,
        [
            "bahamut.blast.>", "bahamut.sensor.>", "bahamut.fleet.>", "bahamut.survey.>", "bahamut.zone.>",
            "bahamut.envelope.>", "bahamut.maint.>", "bahamut.risk.>", "bahamut.human.>",
            "bahamut.control", "bahamut.control.>", "bahamut.sim.>", "bahamut.heartbeat.>",
        ],
        TimeSpan.FromDays(3 * 365),
        "Accountability (Mine Health and Safety Act): what happened, who decided and why");

    /// <summary>Worker data: crew positions and members, shift rosters with hours worked.</summary>
    public static AuditStream WorkerData { get; } = new(
        WorkerDataName,
        ["bahamut.crew.>", "bahamut.shift.>"],
        TimeSpan.FromDays(30),
        "Worker data (POPIA): only as long as the fatigue and skills rules and a shift's review need it");

    /// <summary>
    /// Both streams, in the order hosts set them up: <see cref="Operations"/> first, so a stream from before increment 31
    /// (which captured all of <c>bahamut.&gt;</c>) gives up the worker subjects before <see cref="WorkerData"/> takes them.
    /// </summary>
    public static IReadOnlyList<AuditStream> All { get; } = [Operations, WorkerData];

    /// <summary>The stream that keeps <paramref name="subject"/>; null if none does.</summary>
    public static AuditStream? For(string subject) => All.FirstOrDefault(s => s.Captures(subject));
}
