using System.Collections.Immutable;
using System.Globalization;
using Bahamut.Agents.Core;
using Bahamut.Agents.Maintenance;
using Bahamut.Contracts;

namespace Bahamut.Agents.ShiftPlanning;

/// <summary>A crew as shift planning knows it: where it is, its people, and when it was first seen.</summary>
public sealed record CrewRecord(CrewPosition Position, long FirstSeenSimTimeMs, string EventId);

public sealed record ShiftPlanningState(
    ImmutableSortedDictionary<string, CrewRecord> Crews,
    ImmutableSortedDictionary<string, (TarpLevel Level, string EventId)> Levels,
    ImmutableSortedSet<string> Locked,
    ImmutableSortedDictionary<string, FleetState> Trucks)
{
    public TarpLevel LevelOf(string zone) => Levels.TryGetValue(zone, out var l) ? l.Level : TarpLevel.Green;

    /// <summary>Fans with rising vibration (increment 24): their zone and the reading's event id.</summary>
    public ImmutableSortedDictionary<string, (string Zone, string EventId)> FailingFans { get; init; } =
        ImmutableSortedDictionary.Create<string, (string, string)>(StringComparer.Ordinal);
}

/// <summary>
/// Shift Planning Agent (autonomy L2: recommends, the shift boss decides). When a crew is withdrawn
/// from a zone at orange or above, it proposes where the crew works for the rest of the shift
/// (until the next <see cref="ShiftCalendar"/> change): the nearest open mining section (not locked,
/// below orange) that no autonomous truck is in or heading to. It flags every person who would
/// exceed <see cref="MaxHoursPerShift"/> by then (hours worked at the scenario start plus the time
/// since the crew was first seen). Deterministic, simulated time only. Demo rule values.
/// <para>
/// Skills rules (increment 24), flagged with the same weight as fatigue: the section the crew is rostered to needs a supervisor
/// (from this crew or a crew already working there), and failing equipment (a fan with rising vibration) needs someone on shift
/// with the qualification its work needs (<see cref="MaintenanceAgent.QualificationFor"/>: a fitter). Only whether someone
/// with the qualification is on shift counts, not their hours: that conflict is for the person to see (act 4). The demo has no
/// electrical work, so there is no electrician rule.
/// </para>
/// </summary>
public sealed class ShiftPlanningAgent : IAgent<ShiftPlanningState>
{
    public const string AgentName = "shift-planning";
    public const double MaxHoursPerShift = 10.0;

    /// <summary>Versioned rationale prompt (Prompts/shift-planning.prompt.txt), loaded once so <see cref="Decide"/> stays free of I/O.</summary>
    public static PromptTemplate RationalePrompt { get; } =
        PromptTemplate.FromEmbeddedResource(typeof(ShiftPlanningAgent).Assembly, "shift-planning.prompt.txt");

    public string Name => AgentName;

    public string Version => "0.2.0";

    /// <summary>The qualification every working section needs (increment 24).</summary>
    public const string SupervisorQualification = "supervisor";

    public IReadOnlyList<string> Subscriptions { get; } =
    [
        Subjects.CrewPosition,
        Subjects.RiskZone,
        Subjects.ZoneLock,
        Subjects.FleetState,
        Subjects.SensorVentVibration,
    ];

    public ShiftPlanningState InitialState { get; } = new(
        ImmutableSortedDictionary.Create<string, CrewRecord>(StringComparer.Ordinal),
        ImmutableSortedDictionary.Create<string, (TarpLevel, string)>(StringComparer.Ordinal),
        ImmutableSortedSet.Create<string>(StringComparer.Ordinal),
        ImmutableSortedDictionary.Create<string, FleetState>(StringComparer.Ordinal));

    public AgentStep<ShiftPlanningState> Decide(ShiftPlanningState state, BusEvent evt)
    {
        switch (evt.Subject)
        {
            case Subjects.RiskZone:
                var risk = evt.Read<RiskZone>();
                return AgentStep<ShiftPlanningState>.Unchanged(state with { Levels = state.Levels.SetItem(risk.Zone, (risk.Level, evt.Id)) });

            case Subjects.ZoneLock:
                var zoneLock = evt.Read<ZoneLock>();
                return AgentStep<ShiftPlanningState>.Unchanged(state with { Locked = zoneLock.Locked ? state.Locked.Add(zoneLock.Zone) : state.Locked.Remove(zoneLock.Zone) });

            case Subjects.FleetState:
                var truck = evt.Read<FleetState>();
                return AgentStep<ShiftPlanningState>.Unchanged(state with { Trucks = state.Trucks.SetItem(truck.TruckId, truck) });

            case Subjects.SensorVentVibration:
                var vent = evt.Read<VentVibration>();
                return AgentStep<ShiftPlanningState>.Unchanged(vent.Trend == "rising" && !state.FailingFans.ContainsKey(vent.Fan)
                    ? state with { FailingFans = state.FailingFans.SetItem(vent.Fan, (vent.Zone, evt.Id)) }
                    : state);

            case Subjects.CrewPosition:
                return OnCrew(state, evt);

            default:
                return AgentStep<ShiftPlanningState>.Unchanged(state);
        }
    }

    private AgentStep<ShiftPlanningState> OnCrew(ShiftPlanningState state, BusEvent evt)
    {
        var position = evt.Read<CrewPosition>();
        state.Crews.TryGetValue(position.CrewId, out var previous);
        var record = new CrewRecord(
            position with { Members = position.Members ?? previous?.Position.Members },
            previous?.FirstSeenSimTimeMs ?? evt.SimTimeMs,
            evt.Id);
        state = state with { Crews = state.Crews.SetItem(position.CrewId, record) };

        // Withdrawn: the crew left a zone that is at orange or above.
        if (previous is null || previous.Position.Zone == position.Zone || state.LevelOf(previous.Position.Zone) < TarpLevel.Orange)
        {
            return AgentStep<ShiftPlanningState>.Unchanged(state);
        }

        var target = Target(state, position.Zone);
        if (target is null || record.Position.Members is not { Count: > 0 } members)
        {
            return AgentStep<ShiftPlanningState>.Unchanged(state);
        }

        var until = ShiftCalendar.NextChange(evt.SimTimeMs);
        var elapsed = (until - record.FirstSeenSimTimeMs) / 3_600_000.0;
        var roster = members
            .Select(m => (Member: m, Projected: Math.Round(m.HoursWorked + elapsed, 2)))
            .Select(x => new RosterAssignment(x.Member.Id, x.Member.Qualification, x.Member.HoursWorked, x.Projected, x.Projected > MaxHoursPerShift))
            .ToList();
        var gaps = SkillGaps(state, position.CrewId, target);
        var violations = roster
            .Where(r => r.FatigueViolation)
            .Select(r => Inv($"{r.PersonId} ({r.Qualification}) would work {SimClock.Hours(r.ProjectedHours)} by {SimClock.Format(until)}, more than {SimClock.Hours(MaxHoursPerShift)} per shift"))
            .Concat(gaps.Select(g => g.Detail))
            .ToList();
        var gapEvidence = gaps.Where(g => g.Equipment is not null).Select(g => state.FailingFans[g.Equipment!].EventId);

        var levelId = state.Levels[previous.Position.Zone].EventId;
        var draft = new ShiftRosterProposal(
            Id: $"roster-{position.CrewId}-{evt.Id}",
            Agent: AgentName,
            AgentVersion: Version,
            CrewId: position.CrewId,
            FromZone: previous.Position.Zone,
            ToZone: target,
            UntilSimTimeMs: until,
            Members: roster,
            Violations: violations,
            DecisionType: DecisionType.HumanDecision,
            Evidence: [levelId, previous.EventId, evt.Id, .. gapEvidence],
            InputHash: "",
            SkillGaps: gaps.Count == 0 ? null : gaps);
        draft = draft with { InputHash = Hashing.Sha256Of(draft) };
        var final = draft;

        var flagged = violations.Count == 0 ? "none" : string.Join("; ", violations);
        var prompt = RationalePrompt.Render(
        [
            new("crew", position.CrewId),
            new("from", previous.Position.Zone),
            new("to", target),
            new("until", SimClock.Format(until)),
            new("violations", flagged),
        ]);
        var fallback = $"{Capitalise(position.CrewId)} was withdrawn from {previous.Position.Zone}; proposed to work in {target} until {SimClock.Format(until)}. Flagged: {flagged}. The shift boss decides.";

        var output = new AgentOutput(
            Subjects.ShiftRosterProposed,
            final,
            new RationaleRequest(final.InputHash, prompt, fallback),
            rationale => final with { Rationale = rationale });
        return new AgentStep<ShiftPlanningState>(state, [output]);
    }

    /// <summary>
    /// The skills the shift lacks once <paramref name="crewId"/> works in <paramref name="target"/> (increment 24): a supervisor
    /// there, and for every failing fan someone on shift (any crew with people) with the qualification its work needs.
    /// </summary>
    public static IReadOnlyList<SkillGap> SkillGaps(ShiftPlanningState state, string crewId, string target)
    {
        ArgumentNullException.ThrowIfNull(state);
        var onShift = state.Crews.Values.Where(c => c.Position.Headcount > 0).ToList();
        var gaps = new List<SkillGap>();

        var there = onShift.Where(c => c.Position.CrewId == crewId || c.Position.Zone == target);
        if (!there.SelectMany(c => c.Position.Members ?? []).Any(m => m.Qualification == SupervisorQualification))
        {
            gaps.Add(new SkillGap(SkillGap.SupervisorRule, SupervisorQualification, $"{target} would have no {SupervisorQualification}", Zone: target));
        }

        var qualified = onShift.SelectMany(c => c.Position.Members ?? []).Select(m => m.Qualification).ToHashSet(StringComparer.Ordinal);
        foreach (var (fan, (zone, _)) in state.FailingFans)
        {
            var needed = MaintenanceAgent.QualificationFor(fan);
            if (!qualified.Contains(needed))
            {
                gaps.Add(new SkillGap(SkillGap.EquipmentRule, needed, $"{fan} is failing and nobody on shift is a {needed}", Zone: zone, Equipment: fan));
            }
        }

        return gaps;
    }

    /// <summary>Nearest open mining section (by road; 0 if the crew is already there) without autonomous trucks in it or heading to it.</summary>
    private static string? Target(ShiftPlanningState state, string from) =>
        MineLayout.LoadingZones
            .Where(z => !state.Locked.Contains(z) && state.LevelOf(z) < TarpLevel.Orange)
            .Where(z => !state.Trucks.Values.Any(t => t.Type == TruckType.Autonomous && (t.Node == z || (t.Route.Count > 0 && t.Route[^1] == z))))
            .Select(z => (Zone: z, Length: z == from ? 0 : MineLayout.Routes(from, z).Select(r => MineLayout.RouteLength(r)).FirstOrDefault()))
            .Where(x => x.Length is not null)
            .OrderBy(x => x.Length)
            .ThenBy(x => x.Zone, StringComparer.Ordinal)
            .Select(x => x.Zone)
            .FirstOrDefault();

    private static string Inv(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private static string Capitalise(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
