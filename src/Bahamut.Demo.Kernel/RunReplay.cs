using System.Text.Json;
using System.Text.Json.Nodes;
using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Scenario;

namespace Bahamut.Demo.Kernel;

/// <summary>How a recorded event and the kernel's replay of it disagree (increment 30b).</summary>
public enum ReplayDifferenceKind
{
    /// <summary>The kernel published it; the recorded run has no event with its id.</summary>
    Missing,

    /// <summary>The recorded run has it; the kernel published nothing with its id.</summary>
    Extra,

    /// <summary>Both have it, with different content (rationale text and model aside).</summary>
    Different,

    /// <summary>The recorded run has it more than once (two stacks on one bus, a host that was not fresh).</summary>
    Doubled,
}

/// <param name="Kernel">The kernel's event; null when it is <see cref="ReplayDifferenceKind.Extra"/>.</param>
/// <param name="Recorded">The recorded event (its first copy); null when it is <see cref="ReplayDifferenceKind.Missing"/>.</param>
public sealed record ReplayDifference(ReplayDifferenceKind Kind, string Id, BusEvent? Kernel, BusEvent? Recorded)
{
    /// <summary>Whichever of the two exists, for its time, subject and text.</summary>
    public BusEvent Event => Kernel ?? Recorded!;
}

/// <summary>What a replay found.</summary>
/// <param name="Inputs">What the kernel was fed: the simulator's events (ticks included) and people's steps, as recorded.</param>
/// <param name="Compared">How many of the kernel's outputs were compared with the record.</param>
/// <param name="Finished">True if the simulator reported its clock stopped; false if the run was read while it played.</param>
public sealed record ReplayReport(IReadOnlyList<BusEvent> Inputs, int Compared, IReadOnlyList<ReplayDifference> Differences, bool Finished)
{
    /// <summary>True if the kernel reproduces the recorded run.</summary>
    public bool Same => Differences.Count == 0;

    /// <summary>The people's steps among the inputs: decisions, commands, dispatches by hand, kill switches, scripted or live.</summary>
    public IReadOnlyList<BusEvent> PeoplesSteps =>
        [.. Inputs.Where(e => Causes.IsPersonsAction(e) || Subjects.IsKillSwitch(e.Subject, out _) || e.Subject == Subjects.Control)];
}

/// <summary>
/// Re-runs a recorded live run in the kernel and compares the two (increment 30b, decision 0022's follow-up): the kernel is
/// fed what the live components were fed, the simulator's events (ticks included) and people's steps as they were recorded,
/// and must publish what the live components published. A difference means the live system went wrong somewhere: an event
/// lost or doubled, a host that was not fresh, a race between processes. People's choices are not differences: a rejection
/// where the script approves is replayed as the rejection it was.
/// <para>Left out on both sides: heartbeats, ticks, the simulator's status, captions and presenter controls, which the kernel
/// does not log or never sees. The rationale's text and model are not compared: the model only writes text and is not
/// byte-reproducible (decisions 0001, 0007); its prompt hash and version are compared.</para>
/// </summary>
public static class RunReplay
{
    private static readonly IReadOnlySet<string> LiveOnly = new HashSet<string>(StringComparer.Ordinal)
    {
        Subjects.SimStatus, Subjects.SimCaption, Subjects.SimControl,
    };

    /// <summary>The latest run in <paramref name="events"/> (in recorded order): from the last <see cref="ScenarioRun.Starts"/> on; empty if none.</summary>
    public static IReadOnlyList<BusEvent> LatestRun(IReadOnlyList<BusEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        var start = events.ToList().FindLastIndex(ScenarioRun.Starts);
        return start < 0 ? [] : [.. events.Skip(start)];
    }

    /// <summary>
    /// The events of <paramref name="run"/> the kernel is fed: everything no kernel component published (by its source),
    /// except what only the live simulator and the control room exchange (status, captions, presenter controls) and heartbeats.
    /// </summary>
    public static IReadOnlyList<BusEvent> InputsOf(IReadOnlyList<BusEvent> run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var components = ComponentNames();
        return [.. run.Where(e => !components.Contains(e.Source) && IsCompared(e))];
    }

    /// <summary>Replays <paramref name="run"/> (one run, in recorded order) in the kernel and compares the outputs.</summary>
    public static async Task<ReplayReport> RunAsync(IReadOnlyList<BusEvent> run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        var differences = new List<ReplayDifference>();

        // A doubled input is fed once: it is a difference of its own, and feeding it twice would only add more.
        var fed = new HashSet<BusEvent>(ReferenceEqualityComparer.Instance);
        foreach (var copies in InputsOf(run).GroupBy(e => e.Id, StringComparer.Ordinal))
        {
            fed.Add(copies.First());
            if (copies.Count() > 1)
            {
                differences.Add(new ReplayDifference(ReplayDifferenceKind.Doubled, copies.Key, null, copies.First()));
            }
        }

        List<BusEvent> inputs = [.. run.Where(fed.Contains)];
        var log = await new DemoKernel(DemoComponents.Create()).RunAsync(inputs.Select(e => new ScheduledItem(e.SimTimeMs, e, null)), cancellationToken);
        var kernel = log.Where(e => !fed.Contains(e) && IsCompared(e)).ToList();

        var inputIds = inputs.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        var recorded = run.Where(e => !inputIds.Contains(e.Id) && IsCompared(e))
            .GroupBy(e => e.Id, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        foreach (var expected in kernel)
        {
            if (!recorded.TryGetValue(expected.Id, out var copies))
            {
                differences.Add(new ReplayDifference(ReplayDifferenceKind.Missing, expected.Id, expected, null));
                continue;
            }

            var line = Comparable(expected);
            if (copies.Any(c => Comparable(c) != line))
            {
                differences.Add(new ReplayDifference(ReplayDifferenceKind.Different, expected.Id, expected, copies.First(c => Comparable(c) != line)));
            }
            else if (copies.Count > 1)
            {
                differences.Add(new ReplayDifference(ReplayDifferenceKind.Doubled, expected.Id, expected, copies[0]));
            }
        }

        var published = kernel.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        differences.AddRange(recorded.Values.Where(c => !published.Contains(c[0].Id))
            .Select(c => new ReplayDifference(ReplayDifferenceKind.Extra, c[0].Id, null, c[0])));

        var finished = run.Any(e => e.Subject == Subjects.SimStatus && e.Read<SimStatus>() is { State: SimState.Finished, Note: SimStatus.ClockStopped });
        return new ReplayReport(inputs, kernel.Count, differences, finished);
    }

    /// <summary>
    /// <paramref name="evt"/> as the replay compares it: the golden-log line with every rationale's text and model left out.
    /// </summary>
    public static string Comparable(BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        var node = JsonSerializer.SerializeToNode(evt, BahamutJson.Options)!;
        WithoutModelText(node);
        return node.ToJsonString();
    }

    private static void WithoutModelText(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                if (obj["rationale"] is JsonObject rationale)
                {
                    rationale.Remove("text");
                    rationale.Remove("model");
                }

                foreach (var (_, child) in obj)
                {
                    WithoutModelText(child);
                }

                break;
            case JsonArray array:
                foreach (var child in array)
                {
                    WithoutModelText(child);
                }

                break;
        }
    }

    private static bool IsCompared(BusEvent evt) => !LiveOnly.Contains(evt.Subject) && !Subjects.IsHeartbeat(evt.Subject);

    private static HashSet<string> ComponentNames() => [.. DemoComponents.Create().Select(c => c.Name)];
}
