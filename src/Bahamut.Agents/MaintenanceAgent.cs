using System.Collections.Immutable;
using Bahamut.Agents.Core;
using Bahamut.Contracts;

namespace Bahamut.Agents.Maintenance;

/// <summary>
/// What Maintenance knows about one fan's work. <paramref name="ProposalId"/> is its latest window (null while it waits for the
/// zone's risk level before booking); <paramref name="Booked"/>: the envelope let it book that window (increment 23);
/// <paramref name="Cancelled"/>: a person cancelled the booking, so nothing more is proposed for this fan in this run.
/// </summary>
public sealed record FanWindow(string Fan, string Zone, string? ProposalId, bool BroughtForward, ImmutableList<string> Evidence)
{
    public bool Booked { get; init; }

    /// <summary>The booked window's id while <see cref="Booked"/> (a brought-forward proposal may have taken <see cref="ProposalId"/>).</summary>
    public string? BookingId { get; init; }

    public bool Cancelled { get; init; }

    /// <summary>The window waiting for the envelope's verdict on the booking, with its rationale's situation.</summary>
    public MaintenanceWindow? Pending { get; init; }
}

public sealed record MaintenanceState(
    ImmutableSortedDictionary<string, FanWindow> Windows,
    ImmutableSortedDictionary<string, (TarpLevel Level, string EventId)> Levels,
    ImmutableSortedDictionary<string, (CrewPosition Crew, string EventId)> Crews)
{
    public TarpLevel LevelOf(string zone) => Levels.TryGetValue(zone, out var l) ? l.Level : TarpLevel.Green;

    public bool IsEmpty(string zone) => !Crews.Values.Any(c => c.Crew.Zone == zone && c.Crew.Headcount > 0);
}

/// <summary>
/// Maintenance Trigger Agent (autonomy L3). Uses the same situation as Safety Risk differently:
/// <list type="bullet">
/// <item>Rising vibration on a fan books a window of <see cref="WindowLength"/> at the next shift change
/// (<see cref="ShiftCalendar"/>: 8-hour shifts from T+00:00) on its own (increment 23, <see cref="DecisionType.Autonomous"/>): the
/// routine slot, when nobody works there. It books once it knows the zone's risk level from Safety Risk, so the envelope, which
/// checks the booking (E4, E6, E8-E10), knows it too. Booked, the window stands; a person may cancel it
/// (<c>human.command</c> cancel-booking), and then the agent proposes nothing more for that fan in this run.</item>
/// <item>If the envelope rejects the booking, the same window goes to a person instead (<see cref="DecisionType.HumanDecision"/>).
/// So does a booking the envelope withdraws later (increment 34, <c>maint.window.withdrawn</c>: its zone was locked, or the window
/// broke a rule when it started).</item>
/// <item>If the fan's zone is at orange or above and nobody is in it, production there is stopped anyway: the agent proposes
/// to bring the window forward to now, once per fan. That stays a person's decision (maintenance in an orange zone needs
/// clearance for re-entry); approved, it supersedes the booking, rejected, the booking stands. This is checked on every
/// vibration, risk and crew event.</item>
/// </list>
/// Each window names the qualification the work needs (<see cref="QualificationFor"/>, increment 18e), so the inbox can put
/// Shift Planning's fatigue flags on those people next to it. Demo values, deterministic, simulated time only.
/// </summary>
public sealed class MaintenanceAgent : IAgent<MaintenanceState>
{
    public const string AgentName = "maintenance";

    public static readonly long WindowLength = SimClock.Minutes(2 * 60);

    /// <summary>Versioned rationale prompt (Prompts/maintenance.prompt.txt), loaded once so <see cref="Decide"/> stays free of I/O.</summary>
    public static PromptTemplate RationalePrompt { get; } =
        PromptTemplate.FromEmbeddedResource(typeof(MaintenanceAgent).Assembly, "maintenance.prompt.txt");

    /// <summary>Who decides, in the rationale's words: a booking the agent makes itself.</summary>
    public const string BookingDecision = "the agent books it itself once the safety layer has checked the booking; a person can cancel it";

    /// <summary>Who decides, in the rationale's words: a window a person approves.</summary>
    public const string PersonDecision = "a person approves the window";

    /// <summary>The only source whose withdrawals count (the safety envelope; Bahamut.Agents does not reference it).</summary>
    public const string SafetyEnvelopeSource = "safety-envelope";

    public string Name => AgentName;

    public string Version => "0.3.0";

    /// <summary>Who must do the work on <paramref name="equipment"/>: ventilation fans need a fitter (the demo's only kind of equipment).</summary>
    public static string QualificationFor(string equipment)
    {
        ArgumentNullException.ThrowIfNull(equipment);
        return "fitter";
    }

    public IReadOnlyList<string> Subscriptions { get; } =
    [
        Subjects.SensorVentVibration,
        Subjects.RiskZone,
        Subjects.CrewPosition,
        Subjects.MaintenanceVerdict,
        Subjects.MaintenanceWindowWithdrawn,
        Subjects.HumanCommand,
    ];

    public MaintenanceState InitialState { get; } = new(
        ImmutableSortedDictionary.Create<string, FanWindow>(StringComparer.Ordinal),
        ImmutableSortedDictionary.Create<string, (TarpLevel, string)>(StringComparer.Ordinal),
        ImmutableSortedDictionary.Create<string, (CrewPosition, string)>(StringComparer.Ordinal));

    public AgentStep<MaintenanceState> Decide(MaintenanceState state, BusEvent evt)
    {
        var outputs = new List<AgentOutput>();

        switch (evt.Subject)
        {
            case Subjects.SensorVentVibration:
                var vent = evt.Read<VentVibration>();
                if (vent.Trend == "rising" && !state.Windows.ContainsKey(vent.Fan))
                {
                    state = state with { Windows = state.Windows.SetItem(vent.Fan, new FanWindow(vent.Fan, vent.Zone, null, false, [evt.Id])) };
                }

                break;

            case Subjects.RiskZone:
                var risk = evt.Read<RiskZone>();
                state = state with { Levels = state.Levels.SetItem(risk.Zone, (risk.Level, evt.Id)) };
                break;

            case Subjects.CrewPosition:
                var crew = evt.Read<CrewPosition>();
                state = state with { Crews = state.Crews.SetItem(crew.CrewId, (crew, evt.Id)) };
                break;

            case Subjects.MaintenanceVerdict:
                var verdict = evt.Read<MaintenanceVerdict>();
                if (state.Windows.Values.FirstOrDefault(w => w.Pending?.Id == verdict.WindowId) is { Pending: { } pending } judged)
                {
                    if (verdict.Approved)
                    {
                        state = state with { Windows = state.Windows.SetItem(judged.Fan, judged with { Booked = true, BookingId = pending.Id, Pending = null }) };
                    }
                    else
                    {
                        // Not the agent's to book: the same window goes to a person.
                        var reasons = string.Join("; ", verdict.Violations.Select(v => v.Detail));
                        var evidence = judged.Evidence.Add(evt.Id);
                        var reason = $"vibration on {judged.Fan} is rising; the safety layer did not let the agent book it ({reasons})";
                        var window = Propose(judged.Fan, judged.Zone, pending.StartSimTimeMs, broughtForward: false, reason, evidence, pending.Id, DecisionType.HumanDecision, evt);
                        state = state with { Windows = state.Windows.SetItem(judged.Fan, judged with { ProposalId = window.Id, Pending = null, Evidence = evidence }) };
                        outputs.Add(Output(window, judged.Fan, judged.Zone, $"{reason}; next shift change is the regular slot", PersonDecision));
                    }
                }

                break;

            case Subjects.MaintenanceWindowWithdrawn when evt.Source == SafetyEnvelopeSource:
                var withdrawal = evt.Read<MaintenanceWithdrawal>();
                if (state.Windows.Values.FirstOrDefault(w => w.Booked && w.BookingId == withdrawal.WindowId) is { } taken)
                {
                    // The envelope took the booking back: the same window goes to a person (increment 34).
                    var reasons = string.Join("; ", withdrawal.Violations.Select(v => v.Detail));
                    var evidence = taken.Evidence.Add(evt.Id);
                    var reason = $"vibration on {taken.Fan} is rising; the safety layer took back the agent's booking ({reasons})";
                    var window = Propose(taken.Fan, taken.Zone, withdrawal.StartSimTimeMs, broughtForward: false, reason, evidence, withdrawal.WindowId, DecisionType.HumanDecision, evt);
                    state = state with { Windows = state.Windows.SetItem(taken.Fan, taken with { ProposalId = window.Id, Booked = false, BookingId = null, Evidence = evidence }) };
                    outputs.Add(Output(window, taken.Fan, taken.Zone, $"{reason}; next shift change is the regular slot", PersonDecision));
                }

                break;

            case Subjects.HumanCommand when HumanCommand.FromPerson(evt) is { Kind: HumanCommand.CancelBooking, Item: { } item }:
                if (state.Windows.Values.FirstOrDefault(w => w.Booked && w.BookingId == item) is { } cancelled)
                {
                    state = state with { Windows = state.Windows.SetItem(cancelled.Fan, cancelled with { Booked = false, BookingId = null, Cancelled = true }) };
                }

                break;

            default:
                return AgentStep<MaintenanceState>.Unchanged(state);
        }

        // Book every fan's routine window once its zone's risk level is known (increment 23).
        foreach (var fan in state.Windows.Values.Where(w => w.ProposalId is null && state.Levels.ContainsKey(w.Zone)).ToList())
        {
            var evidence = fan.Evidence.Add(state.Levels[fan.Zone].EventId).Distinct().ToImmutableList();
            var reason = $"vibration on {fan.Fan} is rising";
            var window = Propose(fan.Fan, fan.Zone, ShiftCalendar.NextChange(evt.SimTimeMs), broughtForward: false, reason, evidence, supersedes: null, DecisionType.Autonomous, evt);
            state = state with { Windows = state.Windows.SetItem(fan.Fan, fan with { ProposalId = window.Id, Pending = window, Evidence = evidence }) };
            outputs.Add(Output(window, fan.Fan, fan.Zone, $"{reason}; next shift change is the regular slot", BookingDecision));
        }

        // Bring forward every open window whose zone is now at orange+ and empty: a person's decision.
        foreach (var fan in state.Windows.Values.Where(w => w.ProposalId is not null && !w.BroughtForward && !w.Cancelled).ToList())
        {
            if (state.LevelOf(fan.Zone) < TarpLevel.Orange || !state.IsEmpty(fan.Zone))
            {
                continue;
            }

            var level = state.LevelOf(fan.Zone).ToString().ToLowerInvariant();
            var evidence = fan.Evidence.Add(state.Levels[fan.Zone].EventId).Add(evt.Id).Distinct().ToImmutableList();
            var reason = $"{fan.Zone} is at {level} and empty, so the window moves to now";
            var window = Propose(fan.Fan, fan.Zone, evt.SimTimeMs, broughtForward: true, reason, evidence, fan.ProposalId, DecisionType.HumanDecision, evt);
            state = state with { Windows = state.Windows.SetItem(fan.Fan, fan with { ProposalId = window.Id, BroughtForward = true, Evidence = evidence, Pending = null }) };

            // The replaced window by what it was, not by its id: the control room shows the rationale (increment 27a). The
            // payload's Supersedes keeps the id for the inbox and the log.
            var replaced = fan.Booked ? "it would replace the window booked for the next shift change" : "it replaces the window planned for the next shift change";
            outputs.Add(Output(window, fan.Fan, fan.Zone, $"vibration on {fan.Fan} is rising; {reason}; {replaced}", PersonDecision));
        }

        return new AgentStep<MaintenanceState>(state, outputs);
    }

    private MaintenanceWindow Propose(string fan, string zone, long start, bool broughtForward, string reason, IReadOnlyList<string> evidence, string? supersedes, DecisionType decisionType, BusEvent trigger)
    {
        var draft = new MaintenanceWindow(
            Id: $"maint-{fan}-{trigger.Id}",
            Agent: AgentName,
            AgentVersion: Version,
            Equipment: fan,
            Zone: zone,
            RequiredQualification: QualificationFor(fan),
            StartSimTimeMs: start,
            EndSimTimeMs: start + WindowLength,
            BroughtForward: broughtForward,
            Reason: reason,
            DecisionType: decisionType,
            Evidence: evidence,
            InputHash: "",
            Supersedes: supersedes);
        return draft with { InputHash = Hashing.Sha256Of(draft) };
    }

    private static AgentOutput Output(MaintenanceWindow window, string fan, string zone, string situation, string decision)
    {
        var span = $"{SimClock.Format(window.StartSimTimeMs)} to {SimClock.Format(window.EndSimTimeMs)}";
        var prompt = RationalePrompt.Render(
        [
            new("fan", fan),
            new("zone", zone),
            new("window", span),
            new("qualification", window.RequiredQualification),
            new("situation", situation),
            new("decision", decision),
        ]);
        var fallback = $"Maintenance window for {fan} in {zone} from {span}, done by a {window.RequiredQualification}: {situation}. {PlainDecision(decision)}.";
        return new AgentOutput(
            Subjects.MaintenanceWindowProposed,
            window,
            new RationaleRequest(window.InputHash, prompt, fallback),
            rationale => window with { Rationale = rationale });
    }

    private static string PlainDecision(string decision) => char.ToUpperInvariant(decision[0]) + decision[1..];
}
