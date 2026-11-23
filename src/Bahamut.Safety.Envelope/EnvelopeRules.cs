using System.Collections.Immutable;
using Bahamut.Contracts;
using Bahamut.Safety.ExclusionZone;

namespace Bahamut.Safety.Envelope;

/// <summary>What the envelope knows: locked zones, reported risk levels, the trucks and which agents are switched off.</summary>
public sealed record EnvelopeState(
    ImmutableSortedSet<string> LockedZones,
    ImmutableSortedDictionary<string, TarpLevel> RiskLevels,
    bool RiskFeedSeen,
    ImmutableSortedDictionary<string, FleetState> Trucks,
    ImmutableSortedSet<string> SwitchedOff)
{
    public static EnvelopeState Initial { get; } = new(
        ImmutableSortedSet.Create<string>(StringComparer.Ordinal),
        ImmutableSortedDictionary.Create<string, TarpLevel>(StringComparer.Ordinal),
        RiskFeedSeen: false,
        ImmutableSortedDictionary.Create<string, FleetState>(StringComparer.Ordinal),
        ImmutableSortedSet.Create<string>(StringComparer.Ordinal));

    /// <summary>The latest position of every crew (increment 19, rule E7).</summary>
    public ImmutableSortedDictionary<string, CrewPosition> Crews { get; init; } = ImmutableSortedDictionary.Create<string, CrewPosition>(StringComparer.Ordinal);

    /// <summary>Reported level; zones never reported are green (risk.zone is published on change only).</summary>
    public TarpLevel LevelOf(string zone) => RiskLevels.TryGetValue(zone, out var level) ? level : TarpLevel.Green;

    /// <summary>The crews with people in <paramref name="zone"/>, in id order.</summary>
    public IReadOnlyList<string> CrewsIn(string zone) => [.. Crews.Values.Where(c => c.Zone == zone && c.Headcount > 0).Select(c => c.CrewId)];

    /// <summary>Clock ticks since the last sign of life (heartbeat or output) from Safety Risk (increment 20).</summary>
    public int RiskSilentTicks { get; init; }

    /// <summary>Time of Safety Risk's last sign of life; null before the first.</summary>
    public long? RiskLastSignMs { get; init; }

    /// <summary>
    /// Zones the exclusion zone controller has halted (a zone's <c>fleet.halt</c> until it is lifted; increment 37, rule E11): from
    /// <see cref="Zones"/> as soon as the world event that halts the zone arrives, and from the controller's own events.
    /// </summary>
    public ImmutableSortedSet<string> HaltedZones { get; init; } = ImmutableSortedSet.Create<string>(StringComparer.Ordinal);

    /// <summary>
    /// The envelope's own copy of the exclusion zone controller's state: the same pure rules (<see cref="ExclusionZoneRules"/>) on
    /// the same world events. The controller runs in its own subscription, so live its lock or halt can reach the bus after a
    /// proposal or booking that the same world event caused through an agent; the copy knows it when that event arrives (E1, E8,
    /// E11; increments 37 and 38).
    /// </summary>
    public ExclusionZoneState Zones { get; init; } = ExclusionZoneState.Initial;

    /// <summary>A person switched every agent off (site-wide kill switch, increment 21); the agents' own switches are kept.</summary>
    public bool AgentsOff { get; init; }

    /// <summary>
    /// The bookings the envelope let an agent make whose window has not started yet, by window id (increment 34). A booking
    /// leaves when the envelope withdraws it, when its window starts, when a person cancels it or when a window a person
    /// approved replaces it.
    /// </summary>
    public ImmutableSortedDictionary<string, MaintenanceWindow> Bookings { get; init; } = ImmutableSortedDictionary.Create<string, MaintenanceWindow>(StringComparer.Ordinal);

    /// <summary>Windows waiting for a person that would replace a booking (a brought-forward window): proposal id to booking id.</summary>
    public ImmutableSortedDictionary<string, string> Replacing { get; init; } = ImmutableSortedDictionary.Create<string, string>(StringComparer.Ordinal);

    /// <summary>True when <paramref name="agent"/> has no say: its own switch is engaged, or a person switched all agents off.</summary>
    public bool IsSwitchedOff(string agent) => SwitchedOff.Contains(agent) || (AgentsOff && agent != FleetCommand.Controller);
}

/// <summary>Something the envelope publishes: a subject and its payload.</summary>
public sealed record EnvelopeOutput(string Subject, object Payload);

/// <summary>
/// The safety envelope: agents propose fleet commands, the envelope decides. Fixed rules, no LLM,
/// not an agent, restrict-only. E1-E3 apply to the nodes a truck would enter (its route without the
/// start), so a truck may always drive out of a zone that turned dangerous around it.
/// <list type="bullet">
/// <item>E1: no route through a locked zone (every truck).</item>
/// <item>E2: no autonomous truck into a zone at orange or above.</item>
/// <item>E3: no autonomous route through a zone adjacent to a zone at orange or above (demo rule; hits section-5-ramp).</item>
/// <item>E7: no autonomous route into a zone with people (the latest <c>crew.position</c> per crew, headcount above zero;
/// increment 19). Manned trucks are not affected.</item>
/// <item>E11: no autonomous route into a zone the exclusion zone controller has halted (a zone's <c>fleet.halt</c> until its
/// <c>fleet.halt.lifted</c>; increment 37). A halt stops the trucks in the zone; E11 keeps others from driving in while it holds.
/// A halt that names one truck (rule X6 ahead, proximity) closes no zone. The envelope also runs the controller's rules on the world
/// events itself, so it knows a halt as soon as the event that causes it arrives, before the controller's <c>fleet.halt</c> may.
/// Checked last, so the reasons of the other rules come first.</item>
/// <item>A single-node route is a stop command: it enters no zone, so only E4 can reject it.</item>
/// <item>E4: fail-safe: reject when the data to judge the command is missing or inconsistent: unknown truck,
/// route not starting at the truck's current node, unknown node or missing road, or no risk assessment received yet.</item>
/// <item>E5: the envelope never issues its own driving commands. It publishes <c>envelope.verdict</c> and, on
/// approval only, the proposed command unchanged on <c>fleet.cmd.approved</c>.</item>
/// <item>E6: kill switch: commands proposed by an agent whose kill switch is engaged are rejected, so
/// proposals still in flight when the presenter pulls the switch are discarded. Resume lifts it. The
/// envelope itself has no kill switch; it only reads the agents' switches.</item>
/// <item>E4 also fails safe on stale risk levels (increment 20): while <see cref="RiskSource"/> is switched off, or has given no
/// sign of life (heartbeat or output) for more than <see cref="Heartbeat.MissedLimit"/> clock ticks, its levels are untrusted
/// and every route an autonomous truck would drive is rejected, whoever proposes it. Stop commands and manned trucks pass.
/// Its next heartbeat (after a resume) restores normal judging.</item>
/// <item>Site-wide kill switch (increment 21): a person's <c>agents-off</c> (<c>human.command</c> from a people's source) makes E6
/// reject every agent's proposal and E4 distrust the risk levels at once; <c>agents-on</c> lifts it, and the agents' own switches
/// still count. A person's dispatch by hand (<see cref="FleetCommand.Controller"/>) is never switched off.</item>
/// <item>Locks count only from the exclusion zone controller (<see cref="LockSource"/>, increment 21): a <c>zone.lock</c> from
/// anyone else, an agent above all, neither locks nor releases a zone here, so nothing an agent publishes lifts a person's lock.
/// The envelope also runs the controller's rules on the world events itself (increment 38, as for E11), so a zone counts as
/// locked as soon as the event that locks it arrives, before the controller's <c>zone.lock</c> may.</item>
/// <item>Maintenance an agent books on its own (increment 23, <c>maint.window.proposed</c> with
/// <see cref="DecisionType.Autonomous"/>): E6 and E4 as for routes (its agent switched off; no or untrusted risk levels, an
/// unknown zone or an empty window), then E8: no booking in a locked zone; E9: none in a zone at orange or above; E10: none while
/// people are in the zone during the window (a crew there now counts until its shift ends, <see cref="ShiftCalendar"/>; the
/// next shift's roster is not known). Approved, the window goes out unchanged on <c>maint.window.booked</c>. Windows a person
/// decides are not the envelope's business.</item>
/// <item>A booking stays within the envelope (increment 34): the envelope keeps the bookings it approved until their window starts
/// and withdraws one (<c>maint.window.withdrawn</c>) as soon as its zone is locked (E8), and when the window starts if it then
/// breaks E8, E9 or E10. Maintenance then hands the window to a person, as it does a rejected booking. Orange alone does not
/// withdraw a booking before its window: a level comes and goes, and the window is hours away. A switched-off agent or untrusted
/// risk levels do not withdraw a booking either; they only stop new ones. A person's cancel and an approved window that replaces
/// the booking (<c>supersedes</c>) end it without a withdrawal.</item>
/// </list>
/// </summary>
public static class EnvelopeRules
{
    public const string E1 = "E1";
    public const string E2 = "E2";
    public const string E3 = "E3";
    public const string E4 = "E4";
    public const string E6 = "E6";
    public const string E7 = "E7";
    public const string E8 = "E8";
    public const string E9 = "E9";
    public const string E10 = "E10";
    public const string E11 = "E11";

    /// <summary>The agent whose <c>risk.zone</c> levels E2 and E3 rely on.</summary>
    public const string RiskSource = "safety-risk";

    /// <summary>The only source of <c>zone.lock</c> events E1 relies on (the exclusion zone controller).</summary>
    public const string LockSource = "exclusion-zone";

    /// <summary>
    /// E1, E8 and E11: runs the controller's rules on <paramref name="evt"/> in the envelope's copy (<see cref="EnvelopeState.Zones"/>)
    /// and applies the zone locks, releases, halts and lifts they would publish (increments 37 and 38). The controller's own
    /// <c>zone.lock</c> and <c>fleet.halt</c> events then change nothing, whichever comes first; a halt that names one truck closes
    /// no zone.
    /// </summary>
    private static EnvelopeState TrackZones(EnvelopeState state, BusEvent evt)
    {
        var (zones, outputs) = ExclusionZoneRules.Apply(state.Zones, evt);
        var locked = state.LockedZones;
        var halted = state.HaltedZones;
        foreach (var output in outputs)
        {
            switch (output.Payload)
            {
                case ZoneLock zoneLock:
                    locked = zoneLock.Locked ? locked.Add(zoneLock.Zone) : locked.Remove(zoneLock.Zone);
                    break;
                case FleetHalt { TruckId: null } halt:
                    halted = halted.Add(halt.Zone);
                    break;
                case FleetHaltLifted { TruckId: null } lifted:
                    halted = halted.Remove(lifted.Zone);
                    break;
            }
        }

        return state with { Zones = zones, LockedZones = locked, HaltedZones = halted };
    }

    public static (EnvelopeState State, IReadOnlyList<EnvelopeOutput> Outputs) Apply(EnvelopeState state, BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(evt);

        var (judged, outputs) = Judge(state, evt);
        var (kept, withdrawn) = Withdraw(judged, evt);
        return withdrawn.Count == 0 ? (kept, outputs) : (kept, [.. outputs, .. withdrawn]);
    }

    /// <summary>
    /// Increment 34: withdraws every booking whose zone is now locked (E8), and, on a clock tick, re-checks E8-E10 for every
    /// booking whose window has started; a booking that passes then stands and is no longer watched.
    /// </summary>
    private static (EnvelopeState State, IReadOnlyList<EnvelopeOutput> Outputs) Withdraw(EnvelopeState state, BusEvent evt)
    {
        if (state.Bookings.IsEmpty)
        {
            return (state, []);
        }

        var bookings = state.Bookings;
        var outputs = new List<EnvelopeOutput>();
        foreach (var booking in state.Bookings.Values)
        {
            var started = evt.Subject == Subjects.SimTick && booking.StartSimTimeMs <= evt.SimTimeMs;
            IReadOnlyList<RuleViolation> broken = started
                ? ZoneChecks(state, booking, evt.SimTimeMs)
                : state.LockedZones.Contains(booking.Zone) ? [new(E8, $"{booking.Zone} is locked")] : [];
            if (broken.Count > 0)
            {
                outputs.Add(new(Subjects.MaintenanceWindowWithdrawn, new MaintenanceWithdrawal(booking.Id, booking.Equipment, booking.Zone, booking.StartSimTimeMs, broken)));
            }

            if (broken.Count > 0 || started)
            {
                bookings = bookings.Remove(booking.Id);
            }
        }

        return (state with { Bookings = bookings }, outputs);
    }

    private static (EnvelopeState State, IReadOnlyList<EnvelopeOutput> Outputs) Judge(EnvelopeState state, BusEvent evt)
    {
        if (evt.Source == RiskSource)
        {
            state = state with { RiskSilentTicks = 0, RiskLastSignMs = evt.SimTimeMs };
        }

        state = TrackZones(state, evt);

        switch (evt.Subject)
        {
            case Subjects.SimTick:
                return (state with { RiskSilentTicks = state.RiskSilentTicks + 1 }, []);

            case Subjects.HumanCommand when HumanCommand.FromPerson(evt) is { Kind: HumanCommand.AgentsOff or HumanCommand.AgentsOn } person:
                return (state with { AgentsOff = person.Kind == HumanCommand.AgentsOff }, []);

            case Subjects.HumanCommand when HumanCommand.FromPerson(evt) is { Kind: HumanCommand.CancelBooking, Item: { } cancelled }:
                return (state with { Bookings = state.Bookings.Remove(cancelled) }, []);

            case Subjects.HumanDecision when evt.Read<HumanDecision>() is var decision && state.Replacing.TryGetValue(decision.RecommendationId, out var replaced):
                return (state with
                {
                    Bookings = decision.Outcome == DecisionOutcome.Approved ? state.Bookings.Remove(replaced) : state.Bookings,
                    Replacing = state.Replacing.Remove(decision.RecommendationId),
                }, []);

            case Subjects.ZoneLock when evt.Source == LockSource:
                var zoneLock = evt.Read<ZoneLock>();
                return (state with { LockedZones = zoneLock.Locked ? state.LockedZones.Add(zoneLock.Zone) : state.LockedZones.Remove(zoneLock.Zone) }, []);

            case Subjects.FleetHalt when evt.Source == LockSource && evt.Read<FleetHalt>() is { TruckId: null } halt:
                return (state with { HaltedZones = state.HaltedZones.Add(halt.Zone) }, []);

            case Subjects.FleetHaltLifted when evt.Source == LockSource && evt.Read<FleetHaltLifted>() is { TruckId: null } lifted:
                return (state with { HaltedZones = state.HaltedZones.Remove(lifted.Zone) }, []);

            case Subjects.RiskZone:
                var risk = evt.Read<RiskZone>();
                return (state with { RiskLevels = state.RiskLevels.SetItem(risk.Zone, risk.Level), RiskFeedSeen = true }, []);

            case Subjects.CrewPosition:
                var crew = evt.Read<CrewPosition>();
                return (state with { Crews = state.Crews.SetItem(crew.CrewId, crew) }, []);

            case Subjects.FleetState:
                var truck = evt.Read<FleetState>();
                return (state with { Trucks = state.Trucks.SetItem(truck.TruckId, truck) }, []);

            case var subject when Subjects.IsKillSwitch(subject, out var agent):
                var switchedOff = evt.Read<ControlCommand>().SwitchesOff;
                return (state with { SwitchedOff = switchedOff ? state.SwitchedOff.Add(agent) : state.SwitchedOff.Remove(agent) }, []);

            case Subjects.FleetCommandProposed:
                var command = evt.Read<FleetCommand>();
                var violations = Check(state, command);
                var verdict = new EnvelopeVerdict(command.Id, command.TruckId, violations.Count == 0, violations);
                IReadOnlyList<EnvelopeOutput> outputs = verdict.Approved
                    ? [new(Subjects.EnvelopeVerdict, verdict), new(Subjects.FleetCommandApproved, command)]
                    : [new(Subjects.EnvelopeVerdict, verdict)];
                return (state, outputs);

            case Subjects.MaintenanceWindowProposed when evt.Read<MaintenanceWindow>() is { DecisionType: DecisionType.Autonomous } window:
                var broken = CheckBooking(state, window, evt.SimTimeMs);
                var judged = new MaintenanceVerdict(window.Id, window.Equipment, window.Zone, window.StartSimTimeMs, broken.Count == 0, broken);
                IReadOnlyList<EnvelopeOutput> booked = judged.Approved
                    ? [new(Subjects.MaintenanceVerdict, judged), new(Subjects.MaintenanceWindowBooked, window)]
                    : [new(Subjects.MaintenanceVerdict, judged)];
                return (judged.Approved ? state with { Bookings = state.Bookings.SetItem(window.Id, window) } : state, booked);

            case Subjects.MaintenanceWindowProposed when evt.Read<MaintenanceWindow>() is { Supersedes: { } supersedes } replacement && state.Bookings.ContainsKey(supersedes):
                return (state with { Replacing = state.Replacing.SetItem(replacement.Id, supersedes) }, []);

            default:
                return (state, []);
        }
    }

    /// <summary>
    /// Every rule a booking breaks (increment 23): E6 alone if its agent is switched off, else E4 first, then E8-E10; empty means
    /// the agent may book it. <paramref name="nowMs"/> is the proposal's time, which decides whose shift is still on.
    /// </summary>
    public static IReadOnlyList<RuleViolation> CheckBooking(EnvelopeState state, MaintenanceWindow window, long nowMs)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(window);

        if (state.IsSwitchedOff(window.Agent))
        {
            return [new(E6, state.SwitchedOff.Contains(window.Agent) ? $"{window.Agent} is switched off" : $"all agents are switched off, {window.Agent} too")];
        }

        var missing = new List<RuleViolation>();
        if (!MineLayout.IsKnown(window.Zone))
        {
            missing.Add(new(E4, $"unknown zone {window.Zone}"));
        }

        if (window.EndSimTimeMs <= window.StartSimTimeMs)
        {
            missing.Add(new(E4, "the window has no length"));
        }

        if (!state.RiskFeedSeen)
        {
            missing.Add(new(E4, "no risk assessment received yet"));
        }
        else if (RiskDistrust(state) is { } distrust)
        {
            missing.Add(new(E4, distrust));
        }

        return missing.Count > 0 ? missing : ZoneChecks(state, window, nowMs);
    }

    /// <summary>E8-E10 for a booking at <paramref name="nowMs"/>: locked, orange or above, people in the zone during the window.</summary>
    private static List<RuleViolation> ZoneChecks(EnvelopeState state, MaintenanceWindow window, long nowMs)
    {
        var violations = new List<RuleViolation>();
        if (state.LockedZones.Contains(window.Zone))
        {
            violations.Add(new(E8, $"{window.Zone} is locked"));
        }

        if (state.LevelOf(window.Zone) >= TarpLevel.Orange)
        {
            violations.Add(new(E9, $"{window.Zone} is at {Level(state.LevelOf(window.Zone))}"));
        }

        if (state.CrewsIn(window.Zone) is { Count: > 0 } crews && window.StartSimTimeMs < ShiftCalendar.NextChange(nowMs))
        {
            violations.Add(new(E10, $"{window.Zone} has people during the window ({string.Join(", ", crews)})"));
        }

        return violations;
    }

    /// <summary>Every rule the command breaks, E6 alone if its agent is switched off, else E4 first; empty means approved.</summary>
    public static IReadOnlyList<RuleViolation> Check(EnvelopeState state, FleetCommand command)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(command);

        // E6: a switched-off agent has no say, whatever it proposes.
        if (state.IsSwitchedOff(command.ProposedBy))
        {
            return [new(E6, state.SwitchedOff.Contains(command.ProposedBy) ? $"{command.ProposedBy} is switched off" : $"all agents are switched off, {command.ProposedBy} too")];
        }

        // E4: without trustworthy data nothing else can be judged.
        var missing = new List<RuleViolation>();
        if (!state.Trucks.TryGetValue(command.TruckId, out var truck))
        {
            missing.Add(new(E4, $"no fleet state for truck {command.TruckId}"));
        }
        else if (command.Route.Count == 0 || command.Route[0] != truck.Node)
        {
            missing.Add(new(E4, $"route starts at {(command.Route.Count == 0 ? "nothing" : command.Route[0])}, but {truck.TruckId} is at {truck.Node}"));
        }

        if (command.Route.Count == 0 || command.Route.Any(n => !MineLayout.IsNode(n)) || MineLayout.RouteLength(command.Route) is null)
        {
            missing.Add(new(E4, $"route {string.Join(" > ", command.Route)} does not follow the road graph"));
        }

        if (!state.RiskFeedSeen)
        {
            missing.Add(new(E4, "no risk assessment received yet"));
        }
        else if (truck is { Type: TruckType.Autonomous } && command.Route.Count > 1 && RiskDistrust(state) is { } distrust)
        {
            missing.Add(new(E4, distrust));
        }

        if (missing.Count > 0)
        {
            return missing;
        }

        var entered = command.Route.Skip(1).Where(MineLayout.IsKnown).Distinct().ToList();
        var autonomous = truck!.Type == TruckType.Autonomous;
        var violations = new List<RuleViolation>();

        violations.AddRange(entered.Where(state.LockedZones.Contains).Select(z => new RuleViolation(E1, $"{z} is locked")));

        if (autonomous)
        {
            violations.AddRange(entered
                .Where(z => state.LevelOf(z) >= TarpLevel.Orange)
                .Select(z => new RuleViolation(E2, $"{z} is at {Level(state.LevelOf(z))}")));

            foreach (var zone in entered)
            {
                foreach (var hot in MineLayout.Neighbours(zone).Where(n => state.LevelOf(n) >= TarpLevel.Orange))
                {
                    violations.Add(new(E3, $"{zone} is adjacent to {hot} at {Level(state.LevelOf(hot))}"));
                }
            }

            foreach (var zone in entered)
            {
                if (state.CrewsIn(zone) is { Count: > 0 } crews)
                {
                    violations.Add(new(E7, $"{zone} has people ({string.Join(", ", crews)})"));
                }
            }

            violations.AddRange(entered.Where(state.HaltedZones.Contains).Select(z => new RuleViolation(E11, $"{z} is halted")));
        }

        return violations;
    }

    /// <summary>Why Safety Risk's levels cannot be trusted right now (switched off, or silent too long); null when they can.</summary>
    public static string? RiskDistrust(EnvelopeState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.IsSwitchedOff(RiskSource))
        {
            return state.SwitchedOff.Contains(RiskSource)
                ? $"{RiskSource} is switched off, so its risk levels cannot be trusted"
                : $"all agents are switched off, {RiskSource} too, so its risk levels cannot be trusted";
        }

        if (state.RiskSilentTicks > Heartbeat.MissedLimit)
        {
            return state.RiskLastSignMs is { } last
                ? $"no sign of life from {RiskSource} since {SimClock.Format(last)}, so its risk levels cannot be trusted"
                : $"no sign of life from {RiskSource}, so its risk levels cannot be trusted";
        }

        return null;
    }

    private static string Level(TarpLevel level) => level.ToString().ToLowerInvariant();
}
