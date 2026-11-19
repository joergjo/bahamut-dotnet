using System.Collections.Immutable;
using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;

namespace Bahamut.Scenario;

/// <summary>
/// The simulated crews. Knows where each crew is (from every <c>crew.position</c>) and which risk
/// recommendations are open. It moves people only on a person's approval: a <c>human.decision</c>
/// that approves a <c>risk.recommendation</c> withdraws every crew in that zone to the muster zone
/// (<see cref="MineLayout.MusterZone"/>, or else the nearest open zone), reachable without entering a
/// locked or orange zone, once per recommendation. Crews move at once (no travel time). Rejections and
/// decisions on anything else move nobody. A person's <c>evacuate</c> command (<c>human.command</c> from a people's source,
/// increment 21) withdraws the crews of its zone the same way, without a recommendation.
/// </summary>
public sealed class CrewSimulator : IEventComponent
{
    public const string ComponentName = "crew-sim";

    private ImmutableSortedDictionary<string, CrewPosition> crews = ImmutableSortedDictionary.Create<string, CrewPosition>(StringComparer.Ordinal);
    private ImmutableSortedDictionary<string, RiskRecommendation> open = ImmutableSortedDictionary.Create<string, RiskRecommendation>(StringComparer.Ordinal);
    private ImmutableSortedDictionary<string, TarpLevel> levels = ImmutableSortedDictionary.Create<string, TarpLevel>(StringComparer.Ordinal);
    private ImmutableSortedSet<string> locked = ImmutableSortedSet.Create<string>(StringComparer.Ordinal);
    private int sequence;

    public string Name => ComponentName;

    public IReadOnlyDictionary<string, CrewPosition> Crews => crews;

    public Task<IReadOnlyList<BusEvent>> HandleAsync(BusEvent evt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(evt);
        IReadOnlyList<CrewPosition> moved = [];

        switch (evt.Subject)
        {
            case Subjects.CrewPosition:
                var crew = evt.Read<CrewPosition>();
                crews = crews.SetItem(crew.CrewId, crew);
                break;

            case Subjects.RiskRecommendation:
                var recommendation = evt.Read<RiskRecommendation>();
                open = open.SetItem(recommendation.Id, recommendation);
                break;

            case Subjects.RiskZone:
                var risk = evt.Read<RiskZone>();
                levels = levels.SetItem(risk.Zone, risk.Level);
                break;

            case Subjects.ZoneLock:
                var zoneLock = evt.Read<ZoneLock>();
                locked = zoneLock.Locked ? locked.Add(zoneLock.Zone) : locked.Remove(zoneLock.Zone);
                break;

            case Subjects.HumanDecision:
                var decision = evt.Read<HumanDecision>();
                if (decision.Outcome == DecisionOutcome.Approved && open.TryGetValue(decision.RecommendationId, out var approved))
                {
                    open = open.Remove(decision.RecommendationId);
                    moved = Withdraw(approved.Zone);
                }

                break;

            case Subjects.HumanCommand when HumanCommand.FromPerson(evt) is { Kind: HumanCommand.Evacuate, Zone: { } zone }:
                moved = Withdraw(zone);
                break;
        }

        IReadOnlyList<BusEvent> published =
        [
            .. moved.Select(c => BusEvent.Create($"{ComponentName}-{++sequence:D4}", Subjects.CrewPosition, evt.SimTimeMs, ComponentName, c)),
        ];
        return Task.FromResult(published);
    }

    private List<CrewPosition> Withdraw(string zone)
    {
        var target = MusterFor(zone);
        if (target is null)
        {
            return [];
        }

        var moved = new List<CrewPosition>();
        foreach (var crew in crews.Values.Where(c => c.Zone == zone && c.Headcount > 0))
        {
            var next = crew with { Zone = target };
            crews = crews.SetItem(crew.CrewId, next);
            moved.Add(next);
        }

        return moved;
    }

    /// <summary>
    /// The muster zone, or else the nearest open zone, in both cases only if a road leads there
    /// without entering a locked zone or one at orange or above. Null if there is none.
    /// </summary>
    private string? MusterFor(string zone)
    {
        bool Closed(string z) => locked.Contains(z) || (levels.TryGetValue(z, out var l) ? l : TarpLevel.Green) >= TarpLevel.Orange;

        int? SafeDistance(string target) => target == zone || Closed(target)
            ? null
            : MineLayout.Routes(zone, target)
                .Where(r => !r.Skip(1).Where(MineLayout.IsKnown).Any(Closed))
                .Select(r => MineLayout.RouteLength(r))
                .FirstOrDefault();

        if (SafeDistance(MineLayout.MusterZone) is not null)
        {
            return MineLayout.MusterZone;
        }

        return MineLayout.Zones
            .Select(z => (Zone: z, Length: SafeDistance(z)))
            .Where(x => x.Length is not null)
            .OrderBy(x => x.Length)
            .ThenBy(x => x.Zone, StringComparer.Ordinal)
            .Select(x => x.Zone)
            .FirstOrDefault();
    }
}
