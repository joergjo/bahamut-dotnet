using Bahamut.Contracts;
using Bahamut.Safety.Envelope;

namespace Bahamut.Presentation;

/// <summary>
/// The routes a person may send a waiting truck on, judged in advance (increment 22a): one per destination (the loading zones
/// and the crusher; the shortest route, <see cref="MineLayout.Routes"/>), each checked with the envelope's own rule code
/// (<see cref="EnvelopeRules.Check"/>) on the same inputs the envelope folds from the bus (<see cref="EnvelopeRules.Apply"/>:
/// risk levels, locks, crews, trucks, Safety Risk's heartbeat, the switches), as a person's command (<see cref="FleetCommand.Controller"/>).
/// Allowed routes first, shortest first; blocked ones after them with the plain reason of their first broken rule. It only says
/// in advance what the envelope will say: the envelope still judges every command.
/// </summary>
public static class RouteCheck
{
    /// <summary>Where a person can send a truck: the loading zones, and back to the crusher (increment 19).</summary>
    public static IReadOnlyList<string> Destinations { get; } = [.. MineLayout.LoadingZones, MineLayout.Crusher];

    public static IReadOnlyList<DispatchRoute> For(EnvelopeState state, string truckId)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(truckId);
        if (!state.Trucks.TryGetValue(truckId, out var truck))
        {
            return [];
        }

        return
        [
            .. Destinations
                .Where(d => d != truck.Node)
                .Select(d => MineLayout.Routes(truck.Node, d).FirstOrDefault())
                .OfType<IReadOnlyList<string>>()
                .Select(route =>
                {
                    var violations = EnvelopeRules.Check(state, new FleetCommand("pre-check", truckId, route, FleetCommand.Controller, "pre-check"));
                    return new DispatchRoute(route[^1], route, MineLayout.RouteLength(route)!.Value, violations.Count == 0 ? null : RuleText.Of(violations[0]));
                })
                .OrderBy(r => r.Blocked is not null)
                .ThenBy(r => r.Metres)
                .ThenBy(r => r.Destination, StringComparer.Ordinal),
        ];
    }
}
