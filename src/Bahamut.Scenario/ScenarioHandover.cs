using Bahamut.Contracts;

namespace Bahamut.Scenario;

/// <summary>
/// Hands scripted steps of some actors over to people (decision 0008): such a step is not published
/// but becomes a gate that opens when a person publishes the matching event. A person's event matches a
/// step when it has the same subject and the same meaning: a decision on the same recommendation (either
/// outcome), or the same control action for the same target. Events published by the scenario itself
/// never count. A person may act before the gate is reached; the gate then opens at once.
/// </summary>
public sealed class ScenarioHandover(IEnumerable<StepActor> handedOver)
{
    private readonly HashSet<StepActor> actors = [.. handedOver];
    private readonly Lock gate = new();
    private readonly HashSet<string> seen = new(StringComparer.Ordinal);
    private readonly List<(string Key, TaskCompletionSource Done)> waiting = [];

    /// <summary>Roles whose steps are handed over.</summary>
    public IReadOnlyCollection<StepActor> Actors => actors;

    /// <summary>True when <paramref name="item"/> is an event step a person takes instead of the script.</summary>
    public bool IsHandedOver(ScheduledItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return !item.IsPause && actors.Contains(item.Actor);
    }

    /// <summary>Records a bus event; completes any gate it opens. Returns true if it matched a handed-over kind of step.</summary>
    public bool Observe(BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        if (evt.Source == ScenarioCompiler.Source || KeyOf(evt) is not { } key)
        {
            return false;
        }

        List<TaskCompletionSource> opened;
        lock (gate)
        {
            seen.Add(key);
            opened = [.. waiting.Where(w => w.Key == key).Select(w => w.Done)];
            waiting.RemoveAll(w => w.Key == key);
        }

        foreach (var done in opened)
        {
            done.TrySetResult();
        }

        return true;
    }

    /// <summary>Completes when a person has published the event that replaces <paramref name="item"/> (also if that happened earlier).</summary>
    public Task WaitAsync(ScheduledItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        var key = KeyOf(item.Event ?? throw new ArgumentException("A pause has no gate.", nameof(item)))
            ?? throw new ArgumentException($"Steps on {item.Event.Subject} cannot be handed over.", nameof(item));
        lock (gate)
        {
            if (seen.Contains(key))
            {
                return Task.CompletedTask;
            }

            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            waiting.Add((key, done));
            return done.Task.WaitAsync(cancellationToken);
        }
    }

    /// <summary>What a gate waits for, for <c>sim.status</c>: the role and the item, e.g. ("safety-officer", "rec-...").</summary>
    public static (string Role, string What) Describe(ScheduledItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var evt = item.Event ?? throw new ArgumentException("A pause has no gate.", nameof(item));
        if (evt.Subject == Subjects.HumanDecision)
        {
            var decision = evt.Read<HumanDecision>();
            return (decision.Role, decision.RecommendationId);
        }

        var command = evt.Read<ControlCommand>();
        return ("presenter", command.Target is null ? command.Action : $"{command.Action} {command.Target}");
    }

    /// <summary>What makes two events "the same step", or null for subjects that are never handed over.</summary>
    public static string? KeyOf(BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        return evt.Subject switch
        {
            Subjects.HumanDecision => $"decision|{evt.Read<HumanDecision>().RecommendationId}",
            Subjects.Control when evt.Read<ControlCommand>() is var c => $"control|{c.Action}|{c.Target}",
            var subject when Subjects.IsKillSwitch(subject, out var agent) => $"killswitch|{agent}|{(evt.Read<ControlCommand>().SwitchesOff ? "kill" : "resume")}",
            _ => null,
        };
    }
}
