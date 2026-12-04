using System.Text;

namespace Bahamut.Contracts.Messaging;

/// <summary>
/// One process on the bus (increment 29): its NATS user, the components it hosts (by <see cref="IEventComponent.Name"/>, plus
/// the event sources it publishes under) and the subjects it may publish. NATS patterns: "*" one token, "&gt;" the rest.
/// <paramref name="KernelOnly"/>: never on the live bus, so not a NATS user (the radio baseline). <paramref name="ReadsRecord"/>:
/// may read the streams back (<see cref="BusPermissions.StreamRead"/>, increment 30a).
/// </summary>
public sealed record BusPrincipal(string User, string Process, IReadOnlyList<string> Sources, IReadOnlyList<string> Publish, bool KernelOnly = false, bool ReadsRecord = false)
{
    /// <summary>True if this process may publish on <paramref name="subject"/>.</summary>
    public bool MayPublish(string subject) => SubjectMatcher.MatchesAny(Publish, subject);
}

/// <summary>
/// Who may publish what on the bus (increment 29, decision 0020): one table for both runs. Live, NATS enforces it, from
/// <c>deploy/nats/nats.conf</c>, which <see cref="NatsConfig"/> renders from this table (a test pins that the two agree);
/// in the kernel, <c>DemoKernel</c> refuses an output its component's process may not publish. Only the safety host
/// publishes approvals, bookings, locks and halts; only the web UI and the simulator (the scripted people) publish people's
/// decisions and commands; an agent publishes its own proposals and heartbeat, nothing else. Everyone reads everything.
/// </summary>
public static class BusPermissions
{
    public const string Safety = "safety";
    public const string Simulator = "simulator";
    public const string Web = "web";
    public const string SafetyRisk = "safety-risk";
    public const string FleetDispatch = "fleet-dispatch";
    public const string Maintenance = "maintenance";
    public const string ShiftPlanning = "shift-planning";
    public const string Radio = "radio";

    /// <summary>The kernel's replay of a recorded run (increment 30b): reads the record, publishes nothing.</summary>
    public const string Replay = "replay";

    /// <summary>What every process may do besides its own subjects: read the bus, and create or look up the audit stream.</summary>
    public static IReadOnlyList<string> Subscribe { get; } = [Subjects.All, "_INBOX.>"];

    /// <summary>
    /// The JetStream API calls every host makes on connect (<c>CreateOrUpdateStreamAsync</c> on each of
    /// <see cref="AuditStreams.All"/>, increment 31). Deleting or purging a stream, or deleting a message from it, is not
    /// allowed: the audit trail stays whole, and only a stream's retention (its <c>MaxAge</c>) removes messages.
    /// </summary>
    public static IReadOnlyList<string> StreamSetup { get; } =
    [
        "$JS.API.INFO",
        .. AuditStreams.All.SelectMany(s => new[] { $"$JS.API.STREAM.INFO.{s.Name}", $"$JS.API.STREAM.CREATE.{s.Name}", $"$JS.API.STREAM.UPDATE.{s.Name}" }),
    ];

    /// <summary>
    /// The JetStream API calls that read a stream back (increment 30a, the incident report): an ordered consumer, created,
    /// pulled from and deleted again. Only the web UI and the kernel's replay (increment 30b) make them; reading never changes the
    /// streams.
    /// </summary>
    public static IReadOnlyList<string> StreamRead { get; } =
    [
        .. AuditStreams.All.SelectMany(s => new[]
        {
            $"$JS.API.CONSUMER.CREATE.{s.Name}", $"$JS.API.CONSUMER.CREATE.{s.Name}.>", $"$JS.API.CONSUMER.INFO.{s.Name}.>",
            $"$JS.API.CONSUMER.MSG.NEXT.{s.Name}.>", $"$JS.API.CONSUMER.DELETE.{s.Name}.>",
        }),
    ];

    public static IReadOnlyList<BusPrincipal> Principals { get; } =
    [
        new(Safety, "Bahamut.Safety.Host", ["exclusion-zone", "safety-envelope", Heartbeat.SafetyLayer],
        [
            Subjects.ZoneLock, Subjects.FleetHalt, Subjects.FleetHaltLifted,
            Subjects.EnvelopeVerdict, Subjects.FleetCommandApproved,
            Subjects.MaintenanceVerdict, Subjects.MaintenanceWindowBooked, Subjects.MaintenanceWindowWithdrawn,
            Subjects.Heartbeat(Heartbeat.SafetyLayer),
        ]),

        // The simulated world, and the scripted people of a scenario (decision 0008): their decisions and commands, and the
        // presenter's scripted kill switches.
        new(Simulator, "Bahamut.Simulator", [ScenarioRun.Source, "fleet-sim", "crew-sim"],
        [
            Subjects.BlastFired, "bahamut.sensor.>", Subjects.CrewPosition, Subjects.FleetState, Subjects.SurveyReport,
            Subjects.FleetCommandProposed, // manned trucks' drivers
            Subjects.HumanDecision, Subjects.HumanCommand, Subjects.Control, Subjects.KillSwitchPrefix + "*",
            Subjects.SimStatus, Subjects.SimTick, Subjects.SimCaption,
        ]),

        // People in the control room: decisions, commands, dispatch by hand, the presenter's controls.
        new(Web, "Bahamut.Web", ["inbox", "presenter-panel"],
        [
            Subjects.HumanDecision, Subjects.HumanCommand, Subjects.FleetCommandProposed,
            Subjects.SimControl, Subjects.KillSwitchPrefix + "*",
        ], ReadsRecord: true),

        // The kernel's replay of the latest run (increment 30b): it reads both streams back and publishes nothing.
        new(Replay, "Bahamut.Demo.Kernel --replay", [], [], ReadsRecord: true),

        new(SafetyRisk, "Bahamut.Agents.SafetyRisk", [SafetyRisk],
            [Subjects.RiskZone, Subjects.RiskRecommendation, Subjects.Heartbeat(SafetyRisk)]),
        new(FleetDispatch, "Bahamut.Agents.FleetDispatch", [FleetDispatch],
            [Subjects.FleetCommandProposed, Subjects.FleetRecommendation, Subjects.FleetAdvice, Subjects.Heartbeat(FleetDispatch)]),
        new(Maintenance, "Bahamut.Agents.Maintenance", [Maintenance],
            [Subjects.MaintenanceWindowProposed, Subjects.Heartbeat(Maintenance)]),
        new(ShiftPlanning, "Bahamut.Agents.ShiftPlanning", [ShiftPlanning],
            [Subjects.ShiftRosterProposed, Subjects.Heartbeat(ShiftPlanning)]),

        // The radio baseline's people (increment 22), in the kernel only: a mine without agents has no envelope, so the controller's
        // radio calls go straight to the fleet, and the shift boss evacuates.
        new(Radio, "radio baseline (kernel only)", [Radio], [Subjects.FleetCommandApproved, Subjects.HumanCommand], KernelOnly: true),
    ];

    /// <summary>The process that hosts the component, or publishes under the event source, <paramref name="source"/>; null if none does.</summary>
    public static BusPrincipal? ForSource(string source) => Principals.FirstOrDefault(p => p.Sources.Contains(source));

    /// <summary>The principal with the NATS user <paramref name="user"/>.</summary>
    public static BusPrincipal For(string user) =>
        Principals.FirstOrDefault(p => p.User == user) ?? throw new ArgumentException($"No bus user '{user}'.", nameof(user));

    /// <summary>
    /// The demo password of a bus user. Demo values, not secrets: they stand in the repository so the stack runs offline with
    /// one command. In production every process gets its own credentials (an nkey or a credentials file) from a secret store.
    /// </summary>
    public static string DemoPassword(string user) => $"{user}-demo";

    /// <summary>The processes on the live bus: every principal but the kernel-only ones.</summary>
    public static IEnumerable<BusPrincipal> Live => Principals.Where(p => !p.KernelOnly);

    /// <summary>The NATS server configuration for the demo: JetStream, monitoring on :8222 and one user per process.</summary>
    public static string NatsConfig()
    {
        var text = new StringBuilder();
        text.Append("# NATS for the Bahamut demo (increment 29): JetStream (file storage), monitoring on :8222, one user per process.\n");
        text.Append("# Generated from src/Bahamut.Contracts/Messaging/BusPermissions.cs; do not edit by hand. Regenerate with\n");
        text.Append("#   dotnet run --project src/Bahamut.Demo.Kernel -- --nats-config > deploy/nats/nats.conf\n");
        text.Append("# The passwords are demo values, not secrets; production gives each process its own credentials from a secret store.\n");
        text.Append('\n');
        text.Append("jetstream {\n  store_dir: \"/data\"\n}\n");
        text.Append("http_port: 8222\n");
        text.Append('\n');
        text.Append("authorization {\n  users: [\n");
        foreach (var p in Live)
        {
            text.Append($"    # {p.Process}\n");
            text.Append($"    {{\n      user: \"{p.User}\"\n      password: \"{DemoPassword(p.User)}\"\n      permissions: {{\n");
            text.Append($"        publish: {{ allow: [{List([.. p.Publish, .. StreamSetup, .. p.ReadsRecord ? StreamRead : []])}] }}\n");
            text.Append($"        subscribe: {{ allow: [{List(Subscribe)}] }}\n");
            text.Append("      }\n    }\n");
        }

        text.Append("  ]\n}\n");
        return text.ToString();

        static string List(IEnumerable<string> subjects) => string.Join(", ", subjects.Select(s => $"\"{s}\""));
    }
}
