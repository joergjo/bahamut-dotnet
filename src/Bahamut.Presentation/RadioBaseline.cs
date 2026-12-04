using System.Collections.Concurrent;
using System.Text.Json;
using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Safety.ExclusionZone;
using Bahamut.Scenario;

namespace Bahamut.Presentation;

/// <summary>
/// The radio baseline (increment 22): the same scenario without agents, to compare the success measures against. The world
/// (fleet, crews) and the exclusion zone controller run as in the demo; there are no agents, so there is no envelope to judge their
/// proposals, and people work by radio with fixed delays (<see cref="RadioPeople"/>). The script keeps only the world's steps:
/// decisions answer agents' recommendations and kill switches switch agents, so neither exists here. The clock runs to the same
/// end as the demo run, so both are measured over the same time. Kernel only (the web computes it in-process); never on the bus.
/// </summary>
public static class RadioBaseline
{
    private static readonly ConcurrentDictionary<string, IReadOnlyList<BusEvent>> Logs = new(StringComparer.Ordinal);

    /// <summary>The baseline's script: the scenario's world steps with clock ticks up to the end of the demo run's schedule.</summary>
    public static IReadOnlyList<ScheduledItem> Schedule(ScenarioDefinition scenario)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        var end = End(scenario);
        IReadOnlyList<ScheduledItem> world = [.. ScenarioCompiler.Compile(scenario).Where(i => !i.IsPause && i.Actor == StepActor.World)];
        return ClockTicks.Insert(world, end - world[^1].SimTimeMs);
    }

    /// <summary>The end of the demo run's schedule (its last clock tick): both runs are measured up to it.</summary>
    public static long End(ScenarioDefinition scenario) => ScenarioCompiler.Schedule(scenario).Max(i => i.SimTimeMs);

    /// <summary>The baseline's components, in the kernel's order: world, safety layer, people on the radio.</summary>
    public static IReadOnlyList<IEventComponent> Components() =>
    [
        new FleetSimulator(judgedLegs: false), // no envelope: autonomous trucks drive their haul cycle unjudged
        new CrewSimulator(),
        new ExclusionZoneController(),
        new HeartbeatComponent(Heartbeat.SafetyLayer),
        new RadioPeople(),
    ];

    /// <summary>
    /// Plays the baseline under the kernel's rules (<c>DemoKernel</c>, pinned by a test): one scripted event at a time, each to every
    /// component in order, outputs drained FIFO before the next; ticks and heartbeats are not logged. Synchronous: none of these
    /// components waits for anything.
    /// </summary>
    public static IReadOnlyList<BusEvent> Run(ScenarioDefinition scenario)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        var components = Components();
        var log = new List<BusEvent>();
        var queue = new Queue<BusEvent>();
        foreach (var item in Schedule(scenario))
        {
            queue.Enqueue(item.Event!);
            while (queue.TryDequeue(out var evt))
            {
                if (evt.Subject != Subjects.SimTick && !Subjects.IsHeartbeat(evt.Subject))
                {
                    log.Add(evt);
                }

                foreach (var component in components)
                {
                    var outputs = component.HandleAsync(evt, CancellationToken.None);
                    if (!outputs.IsCompletedSuccessfully)
                    {
                        throw new InvalidOperationException($"{component.Name} did not answer synchronously.");
                    }

                    foreach (var output in outputs.Result)
                    {
                        queue.Enqueue(Causes.Stamp(component, evt, output));
                    }
                }
            }
        }

        return log;
    }

    /// <summary>The baseline log of a built-in scenario, played once and kept.</summary>
    public static IReadOnlyList<BusEvent> LogOf(string scenarioName) =>
        Logs.GetOrAdd(scenarioName, name => Run(BuiltInScenarios.ByName(name)));

    /// <summary>
    /// The baseline's values of a built-in scenario at <paramref name="untilSimTimeMs"/>, the live run's latest time: its events
    /// before that moment, and the time up to it. What happens at the moment itself counts from the next one, because the live
    /// world may not have played it yet (at a gate it waits for a person before it moves on).
    /// </summary>
    public static KpiValues At(string scenarioName, long untilSimTimeMs) =>
        KpiMeter.Measure(LogOf(scenarioName).Where(e => e.SimTimeMs < untilSimTimeMs), untilSimTimeMs);

    /// <summary>
    /// The built-in scenario a run plays, from its start: the script's crews and trucks at the start time, in order, with equal
    /// ids and payloads (anything else in <paramref name="startEvents"/>, such as captions, is ignored). Null if none matches (a
    /// scenario file of its own); then there is no baseline to compare with.
    /// </summary>
    public static string? Identify(IEnumerable<BusEvent> startEvents)
    {
        ArgumentNullException.ThrowIfNull(startEvents);
        var actual = startEvents.Where(IsStartState).ToList();
        return BuiltInScenarios.Names.FirstOrDefault(name =>
        {
            var compiled = ScenarioCompiler.Compile(BuiltInScenarios.ByName(name));
            var expected = compiled.Where(i => !i.IsPause && i.SimTimeMs == compiled[0].SimTimeMs).Select(i => i.Event!).Where(IsStartState).ToList();
            return expected.Count == actual.Count && expected.Zip(actual).All(p =>
                p.First.Id == p.Second.Id && p.First.Subject == p.Second.Subject && JsonElement.DeepEquals(p.First.Payload, p.Second.Payload));
        });
    }

    private static bool IsStartState(BusEvent evt) =>
        evt.Source == ScenarioRun.Source && evt.Subject is Subjects.CrewPosition or Subjects.FleetState;
}
