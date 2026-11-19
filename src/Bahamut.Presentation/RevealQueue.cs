using Bahamut.Contracts;
using Bahamut.Safety.Envelope;
using Bahamut.Safety.ExclusionZone;
using Bahamut.Scenario;

namespace Bahamut.Presentation;

/// <summary>
/// Reveals the events of one busy simulated moment step by step (increment 18e, <c>docs/storyboard.md</c>): at T+12:00 the
/// sensor, the safety layer, Safety Risk, its recommendation and every dispatch proposal and verdict all carry the same
/// simulated time and arrive within milliseconds. The control room shows them in order, <see cref="Step"/> apart, so the
/// presenter can follow the chain.
/// <list type="bullet">
/// <item>Presentation only: events keep their order and content; only when the views see them changes. The kernel, the
/// golden logs and the inbox are not affected (the inbox and the presenter's controls get every event at once, so items
/// and gates are never held back).</item>
/// <item>A <em>step</em> is an agent or safety-layer output, a sensor reading, a blast or a person's decision (<see cref="IsStep"/>).
/// Everything else (ticks, status, telemetry, captions, the approved command next to its verdict) rides along with the
/// step before it, in order.</item>
/// <item>A moment is paced when it has more than <see cref="Threshold"/> agent or safety-layer outputs (<see cref="Counts"/>).
/// Its first step waits <see cref="Settle"/> after arriving, so the outputs that follow within that time are counted.
/// Moments with fewer outputs (the blast and its lock) show at once after that settle time.</item>
/// <item>A new run (<see cref="Feed.FirstScenarioEventId"/>) drops whatever the old run still had queued.</item>
/// </list>
/// Real time is passed in (milliseconds on any monotonic clock), so the model is deterministic; the web host drives it.
/// Thread-safe: the bus listener adds, the pump takes.
/// </summary>
public sealed class RevealQueue(TimeSpan step, TimeSpan settle, int threshold)
{
    /// <summary>Time between two revealed steps of a paced moment.</summary>
    public static readonly TimeSpan DefaultStep = TimeSpan.FromSeconds(1.5);

    /// <summary>How long the first step of a moment waits for the outputs that follow it.</summary>
    public static readonly TimeSpan DefaultSettle = TimeSpan.FromMilliseconds(300);

    /// <summary>A moment with more agent or safety-layer outputs than this is revealed step by step.</summary>
    public const int DefaultThreshold = 3;

    private readonly Lock gate = new();
    private readonly List<(BusEvent Event, long ArrivedMs)> pending = [];
    private Moment? moment;

    public RevealQueue()
        : this(DefaultStep, DefaultSettle, DefaultThreshold)
    {
    }

    public TimeSpan Step { get; } = step;

    public TimeSpan Settle { get; } = settle;

    public int Threshold { get; } = threshold;

    /// <summary>Events waiting to be revealed.</summary>
    public int Pending
    {
        get
        {
            lock (gate)
            {
                return pending.Count;
            }
        }
    }

    /// <summary>An agent or safety-layer output; the approved command the envelope publishes next to its verdict does not count.</summary>
    public static bool Counts(BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        return evt.Subject != Subjects.FleetCommandApproved &&
               (Feed.AgentNames.Contains(evt.Source) || evt.Source is ExclusionZoneController.ComponentName or SafetyEnvelope.ComponentName);
    }

    /// <summary>Something the audience should see as a step of its own: an output (<see cref="Counts"/>), a sensor reading, a blast or a person's decision.</summary>
    public static bool IsStep(BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        return Counts(evt) ||
               evt.Subject is Subjects.BlastFired or Subjects.HumanDecision or Subjects.SensorSeismic or Subjects.SensorVentVibration or Subjects.SensorGas;
    }

    /// <summary>Queues an event that arrived at <paramref name="nowMs"/>.</summary>
    public void Add(BusEvent evt, long nowMs)
    {
        ArgumentNullException.ThrowIfNull(evt);
        lock (gate)
        {
            if (evt.Source == ScenarioCompiler.Source && evt.Id == Feed.FirstScenarioEventId)
            {
                pending.Clear(); // a new run: the old run's queue is void
                moment = null;
            }

            pending.Add((evt, nowMs));
        }
    }

    /// <summary>The events to reveal now, in arrival order.</summary>
    public IReadOnlyList<BusEvent> TakeDue(long nowMs)
    {
        var due = new List<BusEvent>();
        lock (gate)
        {
            while (pending.Count > 0 && DueAt(nowMs) <= nowMs)
            {
                var (evt, _) = pending[0];
                pending.RemoveAt(0);
                if (IsStep(evt))
                {
                    if (moment is not { } m || m.SimTimeMs != evt.SimTimeMs)
                    {
                        m = new Moment(evt.SimTimeMs);
                    }

                    moment = m with { Outputs = m.Outputs + (Counts(evt) ? 1 : 0), LastStepMs = nowMs };
                }

                due.Add(evt);
            }
        }

        return due;
    }

    /// <summary>When the next queued event is due (it may already be), or null if nothing waits.</summary>
    public long? NextDueMs(long nowMs)
    {
        lock (gate)
        {
            return pending.Count == 0 ? null : DueAt(nowMs);
        }
    }

    // When the head of the queue may be revealed.
    private long DueAt(long nowMs)
    {
        var (head, arrived) = pending[0];
        if (!IsStep(head))
        {
            return nowMs; // rides along with the step before it
        }

        if (moment is not { } m || m.SimTimeMs != head.SimTimeMs)
        {
            return arrived + (long)Settle.TotalMilliseconds; // a new moment: wait for its outputs to arrive
        }

        var outputs = m.Outputs + pending.Count(p => p.Event.SimTimeMs == m.SimTimeMs && Counts(p.Event));
        return outputs > Threshold && m.LastStepMs is { } last ? last + (long)Step.TotalMilliseconds : nowMs;
    }

    private sealed record Moment(long SimTimeMs, int Outputs = 0, long? LastStepMs = null);
}
