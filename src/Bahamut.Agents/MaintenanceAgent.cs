using System.Collections.Immutable;
using Bahamut.Agents.Core;
using Bahamut.Contracts;

namespace Bahamut.Agents.Maintenance;

/// <summary>An open maintenance proposal for one fan.</summary>
public sealed record FanWindow(string Fan, string Zone, string ProposalId, bool BroughtForward, ImmutableList<string> Evidence);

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
/// <item>Rising vibration on a fan proposes a window of <see cref="WindowLength"/> at the next shift
/// change (<see cref="ShiftCalendar"/>: 8-hour shifts from T+00:00).</item>
/// <item>If the fan's zone is at orange or above and nobody is in it, production there is stopped anyway:
/// the window is brought forward to now, once per fan, superseding the earlier proposal. This is checked
/// on every vibration, risk and crew event.</item>
/// </list>
/// Windows are proposals for a person (<see cref="DecisionType.HumanDecision"/>): maintenance in an
/// orange zone needs clearance for re-entry. Each window names the qualification the work needs
/// (<see cref="QualificationFor"/>, increment 18e), so the inbox can put Shift Planning's fatigue flags on
/// those people next to it. Demo values, deterministic, simulated time only.
/// </summary>
public sealed class MaintenanceAgent : IAgent<MaintenanceState>
{
    public const string AgentName = "maintenance";

    public static readonly long WindowLength = SimClock.Minutes(2 * 60);

    /// <summary>Versioned rationale prompt (Prompts/maintenance.prompt.txt), loaded once so <see cref="Decide"/> stays free of I/O.</summary>
    public static PromptTemplate RationalePrompt { get; } =
        PromptTemplate.FromEmbeddedResource(typeof(MaintenanceAgent).Assembly, "maintenance.prompt.txt");

    public string Name => AgentName;

    public string Version => "0.2.0";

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
                    var start = ShiftCalendar.NextChange(evt.SimTimeMs);
                    var reason = $"vibration on {vent.Fan} is rising";
                    var window = Propose(vent.Fan, vent.Zone, start, broughtForward: false, reason, [evt.Id], supersedes: null, evt);
                    state = state with { Windows = state.Windows.SetItem(vent.Fan, new FanWindow(vent.Fan, vent.Zone, window.Id, false, [evt.Id])) };
                    outputs.Add(Output(window, vent.Fan, vent.Zone, $"{reason}; next shift change is the regular slot"));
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

            default:
                return AgentStep<MaintenanceState>.Unchanged(state);
        }

        // Bring forward every open window whose zone is now at orange+ and empty.
        foreach (var fan in state.Windows.Values.Where(w => !w.BroughtForward).ToList())
        {
            if (state.LevelOf(fan.Zone) < TarpLevel.Orange || !state.IsEmpty(fan.Zone))
            {
                continue;
            }

            var level = state.LevelOf(fan.Zone).ToString().ToLowerInvariant();
            var evidence = fan.Evidence.Add(state.Levels[fan.Zone].EventId).Add(evt.Id).Distinct().ToImmutableList();
            var reason = $"{fan.Zone} is at {level} and empty, so the window moves to now";
            var window = Propose(fan.Fan, fan.Zone, evt.SimTimeMs, broughtForward: true, reason, evidence, fan.ProposalId, evt);
            state = state with { Windows = state.Windows.SetItem(fan.Fan, fan with { ProposalId = window.Id, BroughtForward = true, Evidence = evidence }) };
            // The replaced window by what it was, not by its id: the control room shows the rationale (increment 27a). The
            // payload's Supersedes keeps the id for the inbox and the log.
            outputs.Add(Output(window, fan.Fan, fan.Zone, $"vibration on {fan.Fan} is rising; {reason}; it replaces the window planned for the next shift change"));
        }

        return new AgentStep<MaintenanceState>(state, outputs);
    }

    private MaintenanceWindow Propose(string fan, string zone, long start, bool broughtForward, string reason, IReadOnlyList<string> evidence, string? supersedes, BusEvent trigger)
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
            DecisionType: DecisionType.HumanDecision,
            Evidence: evidence,
            InputHash: "",
            Supersedes: supersedes);
        return draft with { InputHash = Hashing.Sha256Of(draft) };
    }

    private static AgentOutput Output(MaintenanceWindow window, string fan, string zone, string situation)
    {
        var span = $"{SimClock.Format(window.StartSimTimeMs)} to {SimClock.Format(window.EndSimTimeMs)}";
        var prompt = RationalePrompt.Render(
        [
            new("fan", fan),
            new("zone", zone),
            new("window", span),
            new("qualification", window.RequiredQualification),
            new("situation", situation),
        ]);
        var fallback = $"Maintenance window for {fan} in {zone} from {span}, done by a {window.RequiredQualification}: {situation}. A person approves the window.";
        return new AgentOutput(
            Subjects.MaintenanceWindowProposed,
            window,
            new RationaleRequest(window.InputHash, prompt, fallback),
            rationale => window with { Rationale = rationale });
    }
}
