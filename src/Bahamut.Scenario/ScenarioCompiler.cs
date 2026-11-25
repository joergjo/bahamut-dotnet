using Bahamut.Contracts;

namespace Bahamut.Scenario;

/// <summary>A compiled line of the script: either an event to publish or a presenter pause.</summary>
/// <summary>Who takes a scripted step on stage (decision 0008).</summary>
public enum StepActor
{
    /// <summary>The simulated world: sensors, blasts, the initial crews and trucks.</summary>
    World,

    /// <summary>A person's decision (<c>decision:</c> steps); live, the inbox can take it over.</summary>
    SafetyOfficer,

    /// <summary>Presenter actions and pauses (<c>action:</c> and <c>pause:</c> steps); live, the panel can take them over.</summary>
    Presenter,
}

/// <summary>One scripted step: an event, or a presenter pause when <see cref="Event"/> is null.</summary>
public sealed record ScheduledItem(long SimTimeMs, BusEvent? Event, string? PauseNote, StepActor Actor = StepActor.World)
{
    public bool IsPause => Event is null;

    /// <summary>An act caption for the map (increment 18d): published by the live simulator, never seen by components.</summary>
    public bool IsCaption => Event?.Subject == Subjects.SimCaption;
}

/// <summary>
/// Turns a scenario into an ordered, fully deterministic list of bus events.
/// Ids are sequence numbers ("sim-0001"), times are simulated, ordering is stable.
/// </summary>
public static class ScenarioCompiler
{
    public const string Source = ScenarioRun.Source;

    /// <summary>Prefix of caption ids (<c>caption-0001</c>); captions have their own sequence, so the <c>sim-</c> ids do not shift.</summary>
    public const string CaptionIdPrefix = "caption-";

    /// <summary>Prefix of parked trucks' initial state ids (<c>parked-0001</c>, increment 18g); their own sequence, so the <c>sim-</c> ids do not shift.</summary>
    public const string ParkedIdPrefix = "parked-";

    /// <summary>Prefix of extra trucks' initial state ids (<c>extra-0001</c>, increment 26b); their own sequence, so the <c>sim-</c> ids do not shift.</summary>
    public const string ExtraIdPrefix = "extra-";

    /// <summary>The caption line that goes with an end card (increment 18e).</summary>
    public const string EndCardText = "End of the show";

    /// <summary>The compiled scenario with the simulated clock's ticks (<see cref="ClockTicks"/>): what the kernel and the live simulator play.</summary>
    /// <param name="captions">Include the act captions (the live simulator does; the kernel and the golden logs do not).</param>
    public static IReadOnlyList<ScheduledItem> Schedule(ScenarioDefinition scenario, long? afterEnd = null, bool captions = false) =>
        ClockTicks.Insert(Compile(scenario, captions), afterEnd);

    /// <param name="captions">
    /// Include the act captions (increment 18d): one before each pause, with its note, and one for each <c>caption:</c>
    /// step, in script order. They carry ids of their own, so the scripted events are the same with or without them.
    /// A caption step with <c>holds</c> right after a pause at the same time is a chapter (increment 18g): it moves before
    /// that pause, so the simulator publishes it with the pause and the control room can hold it for the next Continue.
    /// </param>
    public static IReadOnlyList<ScheduledItem> Compile(ScenarioDefinition scenario, bool captions = false)
    {
        var start = SimClock.Parse(scenario.Start);
        var lines = new List<(long At, int Order, Func<string, ScheduledItem> Build)>();
        var order = 0;

        foreach (var crew in scenario.Crews)
        {
            RequireZone(crew.Zone, $"crew '{crew.Id}'");
            var payload = new CrewPosition(crew.Id, crew.Zone, crew.Headcount, Members(crew));
            lines.Add((start, order++, id => Event(id, Subjects.CrewPosition, start, payload)));
        }

        foreach (var truck in scenario.Trucks.Where(t => !t.Parked && !t.Extra))
        {
            var payload = InitialState(truck, scenario.Trucks);
            lines.Add((start, order++, id => Event(id, Subjects.FleetState, start, payload)));
        }

        // Parked trucks come after the other start events, with ids of their own (see ParkedIdPrefix).
        var parkedSeq = 0;
        foreach (var truck in scenario.Trucks.Where(t => t.Parked))
        {
            var payload = InitialState(truck, scenario.Trucks);
            var id = $"{ParkedIdPrefix}{++parkedSeq:D4}";
            lines.Add((start, order++, _ => Event(id, Subjects.FleetState, start, payload)));
        }

        // Extra trucks after them, with ids of their own too (see ExtraIdPrefix).
        var extraSeq = 0;
        foreach (var truck in scenario.Trucks.Where(t => t.Extra && !t.Parked))
        {
            var payload = InitialState(truck, scenario.Trucks);
            var id = $"{ExtraIdPrefix}{++extraSeq:D4}";
            lines.Add((start, order++, _ => Event(id, Subjects.FleetState, start, payload)));
        }

        var lastPause = -1; // index in lines of the pause the previous step added, for a chapter caption

        for (var i = 0; i < scenario.Steps.Count; i++)
        {
            var step = scenario.Steps[i];
            var at = SimClock.Parse(step.At);
            var where = $"step {i + 1} ({step.At})";
            var pauseBefore = lastPause;
            lastPause = -1;

            if (step.EndCard is { } endCard)
            {
                if (step.Pause || step.Event is not null || step.Action is not null || step.Decision is not null || step.Caption is not null ||
                    endCard.Count == 0 || endCard.Any(string.IsNullOrWhiteSpace))
                {
                    throw new InvalidOperationException($"{where}: an end card step has only 'at' and a non-empty list 'endCard'.");
                }

                if (captions)
                {
                    lines.Add((at, order++, _ => Caption(at, EndCardText, [.. endCard])));
                }

                continue;
            }

            if (step.Caption is { } caption)
            {
                if (step.Pause || step.Event is not null || step.Action is not null || step.Decision is not null || string.IsNullOrWhiteSpace(caption))
                {
                    throw new InvalidOperationException($"{where}: a caption step has only 'at' and a non-empty 'caption'.");
                }

                if (step.Holds is { } holds)
                {
                    if (holds.Count == 0 || holds.Any(string.IsNullOrWhiteSpace) || pauseBefore < 0 || lines[pauseBefore].At != at)
                    {
                        throw new InvalidOperationException($"{where}: a caption with 'holds' (a chapter) follows a pause at the same time and names at least one source.");
                    }

                    if (captions)
                    {
                        // The chapter takes the pause's place in the order; the pause moves behind it.
                        var pause = lines[pauseBefore];
                        lines[pauseBefore] = (pause.At, order++, pause.Build);
                        lines.Add((at, pause.Order, _ => Caption(at, caption, holds: [.. holds])));
                    }

                    continue;
                }

                if (captions)
                {
                    lines.Add((at, order++, _ => Caption(at, caption)));
                }

                continue;
            }

            if (step.Pause)
            {
                if (captions && step.Note is { Length: > 0 } note)
                {
                    lines.Add((at, order++, _ => Caption(at, note)));
                }

                lastPause = lines.Count;
                lines.Add((at, order++, _ => new ScheduledItem(at, null, step.Note ?? "Presenter pause", StepActor.Presenter)));
                continue;
            }

            if (step.Decision is { } decision)
            {
                var outcome = decision switch
                {
                    "approved" => DecisionOutcome.Approved,
                    "rejected" => DecisionOutcome.Rejected,
                    _ => throw new InvalidOperationException($"{where}: decision must be 'approved' or 'rejected', not '{decision}'."),
                };
                var role = step.Role ?? Staff.SafetyOfficer;
                var payload = new HumanDecision(
                    step.Recommendation ?? throw Missing("recommendation", where),
                    outcome,
                    role,
                    step.Comment,
                    step.Person ?? Staff.ForRole(role)?.Name);
                lines.Add((at, order++, id => Event(id, Subjects.HumanDecision, at, payload, StepActor.SafetyOfficer)));
                continue;
            }

            if (step.Action is { } action)
            {
                var (controlSubject, command) = BuildControl(action, step.Target, where);
                lines.Add((at, order++, id => Event(id, controlSubject, at, command, StepActor.Presenter)));
                continue;
            }

            var (subject, eventPayload) = BuildEvent(step, where);
            if (eventPayload is ProximityAlert alert && !scenario.Trucks.Any(t => t.Id == alert.TruckId))
            {
                throw new InvalidOperationException($"{where}: unknown truck '{alert.TruckId}'.");
            }

            lines.Add((at, order++, id => Event(id, subject, at, eventPayload)));
        }

        var seq = 0;
        var captionSeq = 0;
        var items = new List<ScheduledItem>(lines.Count);
        foreach (var line in lines.OrderBy(l => l.At).ThenBy(l => l.Order))
        {
            var item = line.Build($"sim-{seq + 1:D4}");
            if (item.Event?.Id.StartsWith(ParkedIdPrefix, StringComparison.Ordinal) == true || item.Event?.Id.StartsWith(ExtraIdPrefix, StringComparison.Ordinal) == true)
            {
                // A parked or extra truck's own id; the sim- sequence goes on without it.
            }
            else if (item.IsCaption)
            {
                item = item with { Event = item.Event! with { Id = $"{CaptionIdPrefix}{++captionSeq:D4}" } };
            }
            else if (!item.IsPause)
            {
                seq++;
            }

            items.Add(item);
        }

        return items;
    }

    private static ScheduledItem Caption(long at, string text, IReadOnlyList<string>? endCard = null, IReadOnlyList<string>? holds = null) =>
        new(at, BusEvent.Create(CaptionIdPrefix, Subjects.SimCaption, at, Source, new SimCaption(text, endCard, holds)), null);

    private static IReadOnlyList<CrewMember>? Members(CrewDefinition crew)
    {
        if (crew.Members.Count == 0)
        {
            return null;
        }

        var where = $"crew '{crew.Id}'";
        if (crew.Members.Count != crew.Headcount)
        {
            throw new InvalidOperationException($"{where}: {crew.Members.Count} members listed, but headcount is {crew.Headcount}.");
        }

        if (crew.Members.Any(m => string.IsNullOrWhiteSpace(m.Id) || string.IsNullOrWhiteSpace(m.Qualification) || m.HoursWorked < 0) ||
            crew.Members.Select(m => m.Id).Distinct().Count() != crew.Members.Count)
        {
            throw new InvalidOperationException($"{where}: members need a unique id, a qualification and hours worked of 0 or more.");
        }

        return [.. crew.Members.Select(m => new CrewMember(m.Id, m.Qualification, m.HoursWorked))];
    }

    /// <summary>A truck at its start node, on the shortest fixed route to its loading point (idle if already there or parked).</summary>
    private static FleetState InitialState(TruckDefinition truck, IReadOnlyList<TruckDefinition> all)
    {
        var where = $"truck '{truck.Id}'";
        if (string.IsNullOrWhiteSpace(truck.Id) || all.Count(t => t.Id == truck.Id) > 1)
        {
            throw new InvalidOperationException($"{where}: truck ids must be present and unique.");
        }

        var type = truck.Type switch
        {
            "autonomous" => TruckType.Autonomous,
            "manned" => TruckType.Manned,
            _ => throw new InvalidOperationException($"{where}: type must be 'autonomous' or 'manned', not '{truck.Type}'."),
        };

        if (!MineLayout.IsNode(truck.Start))
        {
            throw new InvalidOperationException($"{where}: unknown start '{truck.Start}'. Known: {string.Join(", ", MineLayout.Nodes)}.");
        }

        RequireZone(truck.LoadingPoint, $"{where} loading point");
        if (truck.Start == truck.LoadingPoint || truck.Parked)
        {
            return new FleetState(truck.Id, type, truck.Start, TruckStatus.Idle, truck.LoadingPoint, []);
        }

        var route = MineLayout.Routes(truck.Start, truck.LoadingPoint)[0];
        return new FleetState(truck.Id, type, truck.Start, TruckStatus.EnRoute, truck.LoadingPoint, route);
    }

    /// <summary>
    /// <c>kill</c> and <c>resume</c> need a <c>target</c> and go on that agent's kill-switch subject, exactly as the
    /// presenter panel sends them.
    /// </summary>
    private static (string Subject, ControlCommand Command) BuildControl(string action, string? target, string where) =>
        action switch
        {
            ControlCommand.Kill or ControlCommand.Resume => string.IsNullOrWhiteSpace(target)
                ? throw Missing("target", where)
                : (Subjects.KillSwitch(target), new ControlCommand(action, target)),
            _ => throw new InvalidOperationException(
                $"{where}: unknown action '{action}'. Known: {ControlCommand.Kill}, {ControlCommand.Resume}."),
        };

    private static (string Subject, object Payload) BuildEvent(ScenarioStep step, string where) =>
        step.Event switch
        {
            "blast.fired" => (Subjects.BlastFired, new BlastFired(RequireZone(step.Zone, where))),
            "sensor.seismic" => (Subjects.SensorSeismic,
                new SeismicEvent(RequireZone(step.Near, where), step.Magnitude ?? throw Missing("magnitude", where))),
            "sensor.vent.vibration" => (Subjects.SensorVentVibration,
                new VentVibration(step.Fan ?? throw Missing("fan", where), RequireZone(step.Zone, where), step.Trend ?? "rising")),
            "sensor.gas" => (Subjects.SensorGas, new GasReading(
                step.Sensor ?? throw Missing("sensor", where),
                RequireZone(step.Zone, where),
                step.Gas ?? GasReading.Methane,
                step.Percent is { } percent and >= 0 ? percent : throw Missing("percent (0 or more)", where))),
            "sensor.proximity" => (Subjects.SensorProximity, new ProximityAlert(
                step.Truck ?? throw Missing("truck", where),
                RequireZone(step.Zone, where),
                step.Metres is { } metres and > 0 ? metres : throw Missing("metres (more than 0)", where))),
            "survey.report" => (Subjects.SurveyReport, new SurveyReport(RequireZone(step.Zone, where), step.Status ?? SurveyReport.Cleared)),
            "crew.position" => (Subjects.CrewPosition,
                new CrewPosition(step.Crew ?? throw Missing("crew", where), RequireZone(step.Zone, where), step.Headcount ?? throw Missing("headcount", where))),
            null => throw new InvalidOperationException($"{where}: needs 'event', 'action', 'decision' or 'pause'."),
            var other => throw new InvalidOperationException($"{where}: unknown event '{other}'."),
        };

    private static ScheduledItem Event(string id, string subject, long at, object payload, StepActor actor = StepActor.World) =>
        new(at, BusEvent.Create(id, subject, at, Source, payload), null, actor);

    private static string RequireZone(string? zone, string where) =>
        zone is not null && MineLayout.IsKnown(zone)
            ? zone
            : throw new InvalidOperationException($"{where}: unknown or missing zone '{zone}'. Known: {string.Join(", ", MineLayout.Zones)}.");

    private static InvalidOperationException Missing(string field, string where) =>
        new($"{where}: missing '{field}'.");
}
