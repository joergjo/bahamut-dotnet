using Bahamut.Contracts;

namespace Bahamut.Presentation;

/// <summary>
/// Where a truck is on the road graph: on the road from <paramref name="From"/> to <paramref name="To"/>, the given
/// <paramref name="Fraction"/> of the way along it, or at the node <paramref name="From"/> when <paramref name="To"/> is null.
/// </summary>
public readonly record struct TruckPosition(string From, string? To, double Fraction);

/// <summary>
/// Moves the trucks on the map between the fleet simulator's reports (increment 18d). The simulator reports a truck only
/// when it passes a node; between reports it drives its route at <see cref="MineLayout.TruckMetresPerMinute"/> from the
/// time it started it, so the map can place it on the road from the route, the speed and the latest simulated time.
/// Deterministic: the same snapshot gives the same positions. The clock's ticks move the latest time every simulated minute.
/// </summary>
public static class TruckMotion
{
    /// <summary>
    /// Where <paramref name="truck"/> is at <paramref name="now"/>. A truck that is not driving is at its node: halted,
    /// in manual dispatch or idle trucks are where the simulator put them, the last node passed (decision 0003). A
    /// driving truck is never drawn behind the node it was last reported at, and never past the end of its route.
    /// </summary>
    public static TruckPosition At(TruckView truck, long now)
    {
        ArgumentNullException.ThrowIfNull(truck);
        var route = truck.Route;
        if (truck.Status != TruckStatus.EnRoute || truck.DepartedSimTimeMs is not { } departed || route.Count < 2 || MineLayout.RouteLength(route) is null)
        {
            return new TruckPosition(truck.Node, null, 0);
        }

        var travelled = Math.Max(0, now - departed) * (double)MineLayout.TruckMetresPerMinute / SimClock.Minutes(1);
        var reported = route.ToList().IndexOf(truck.Node);
        var covered = 0.0;
        for (var i = 1; i < route.Count; i++)
        {
            var length = (double)MineLayout.RoadLength(route[i - 1], route[i])!.Value;
            if (i > reported && travelled < covered + length)
            {
                return new TruckPosition(route[i - 1], route[i], Math.Max(0, travelled - covered) / length);
            }

            covered += length;
        }

        return new TruckPosition(route[^1], null, 0);
    }
}

/// <summary>A world event that animates once on the map (increment 18d): a blast ring, a seismic ripple, a fan's vibration, a gas gauge.</summary>
/// <param name="Id">The event's id; the animation is keyed by it, so it plays once.</param>
/// <param name="Level">For gas: the reading as a share of the methane limit (1.0 at <see cref="MethaneTarp.Orange"/>).</param>
public sealed record MapEffect(string Id, MarkKind Kind, string Zone, long SimTimeMs, string Label, double? Level);

/// <summary>The act caption at the bottom of the map (increment 18d), from <c>sim.caption</c>.</summary>
/// <param name="EndCard">The show's key sentences, shown over the map (increment 18e); null for an act caption.</param>
public sealed record MapCaption(string Text, long SimTimeMs, IReadOnlyList<string>? EndCard = null);

/// <summary>
/// Whether the end card is on screen (increment 18f): the script's end card caption makes it ready, the presenter shows it
/// ("Show summary" or F) and hides it (again, or a click on the card). Remembered by the card's time, so a new run's end card
/// waits for the presenter again. One per page: the show is one window, mirrored to the projector.
/// </summary>
public sealed class SummaryToggle
{
    private long? shownFor;

    /// <summary>The script's end card has arrived.</summary>
    public static bool IsReady(MapCaption? caption) => caption?.EndCard is not null;

    /// <summary>The presenter asked for this end card.</summary>
    public bool IsShown(MapCaption? caption) => IsReady(caption) && shownFor == caption!.SimTimeMs;

    /// <summary>Shows a ready end card, or hides the one on screen.</summary>
    public void Toggle(MapCaption? caption) => shownFor = IsShown(caption) || !IsReady(caption) ? null : caption!.SimTimeMs;
}
