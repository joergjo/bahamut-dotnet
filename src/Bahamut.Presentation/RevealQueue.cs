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
/// <item>A chapter caption (<see cref="SimCaption.IsChapter"/>, increment 18g) holds itself and the outputs of the sources it
/// names at its simulated time: they stay queued, while everything else flows past them, until <see cref="Release"/> (the
/// presenter's Continue) or until an event from a later simulated time arrives. Then they are revealed like any moment.</item>
/// <item>A shift roster comes before a maintenance window of the same moment, <see cref="Step"/> apart however few outputs the
/// moment has (increment 22c): the window needs a person the roster may flag, so the audience sees the flag first (act 4).
/// A window waits <see cref="Settle"/> after arriving for a roster that may still be on its way.</item>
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
    private Chapter? chapter;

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

    /// <summary>A chapter is held: the presenter's next Continue should <see cref="Release"/> it instead of resuming the simulator.</summary>
    public bool ChapterHeld
    {
        get
        {
            lock (gate)
            {
                return chapter is not null;
            }
        }
    }

    /// <summary>Reveals the held chapter, step by step from now on; returns false if none was held.</summary>
    public bool Release()
    {
        lock (gate)
        {
            var held = chapter is not null;
            chapter = null;
            return held;
        }
    }

    /// <summary>An agent or safety-layer output; the approved command the envelope publishes next to its verdict does not count.</summary>
    public static bool Counts(BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        return evt.Subject != Subjects.FleetCommandApproved && !Subjects.IsHeartbeat(evt.Subject) &&
               (Feed.AgentNames.Contains(evt.Source) || evt.Source is ExclusionZoneController.ComponentName or SafetyEnvelope.ComponentName);
    }

    /// <summary>Something the audience should see as a step of its own: an output (<see cref="Counts"/>), a sensor reading, a blast, a person's decision or command.</summary>
    public static bool IsStep(BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        return Counts(evt) ||
               evt.Subject is Subjects.BlastFired or Subjects.HumanDecision or Subjects.HumanCommand or Subjects.SensorSeismic or Subjects.SensorVentVibration or Subjects.SensorGas or Subjects.SensorProximity;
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
                chapter = null;
            }

            if (chapter is { } c && evt.SimTimeMs > c.SimTimeMs)
            {
                chapter = null; // the simulator went on without a Continue here (no pause): reveal the chapter in order
            }

            if (evt.Subject == Subjects.SimCaption && evt.Read<SimCaption>() is { IsChapter: true } caption)
            {
                chapter = new Chapter(evt.Id, evt.SimTimeMs, new HashSet<string>(caption.Holds!, StringComparer.Ordinal));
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
            while (Next() is var next and >= 0 && DueAt(next, nowMs) <= nowMs)
            {
                var (evt, _) = pending[next];
                pending.RemoveAt(next);
                if (IsStep(evt))
                {
                    if (moment is not { } m || m.SimTimeMs != evt.SimTimeMs)
                    {
                        m = new Moment(evt.SimTimeMs);
                    }

                    moment = m with { Outputs = m.Outputs + (Counts(evt) ? 1 : 0), LastStepMs = nowMs, Roster = m.Roster || evt.Subject == Subjects.ShiftRosterProposed };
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
            return Next() is var next and >= 0 ? DueAt(next, nowMs) : null;
        }
    }

    // The first queued event that a held chapter does not hold back, or -1; a roster of the same moment goes before a window.
    private int Next()
    {
        for (var i = 0; i < pending.Count; i++)
        {
            if (Free(i))
            {
                var evt = pending[i].Event;
                if (evt.Subject == Subjects.MaintenanceWindowProposed)
                {
                    for (var j = i + 1; j < pending.Count; j++)
                    {
                        if (Free(j) && pending[j].Event is { Subject: Subjects.ShiftRosterProposed } roster && roster.SimTimeMs == evt.SimTimeMs)
                        {
                            return j;
                        }
                    }
                }

                return i;
            }
        }

        return -1;
    }

    private bool Free(int index) => chapter is not { } c || !c.Holds(pending[index].Event);

    // When the queued event at index may be revealed.
    private long DueAt(int index, long nowMs)
    {
        var (head, arrived) = pending[index];
        if (!IsStep(head))
        {
            return nowMs; // rides along with the step before it
        }

        if (moment is not { } m || m.SimTimeMs != head.SimTimeMs)
        {
            return arrived + (long)Settle.TotalMilliseconds; // a new moment: wait for its outputs to arrive
        }

        var outputs = m.Outputs + pending.Count(p => p.Event.SimTimeMs == m.SimTimeMs && Counts(p.Event));
        var window = head.Subject == Subjects.MaintenanceWindowProposed;
        var paced = outputs > Threshold || (window && m.Roster);
        var due = paced && m.LastStepMs is { } last ? last + (long)Step.TotalMilliseconds : nowMs;
        return window && !m.Roster ? Math.Max(due, arrived + (long)Settle.TotalMilliseconds) : due;
    }

    private sealed record Moment(long SimTimeMs, int Outputs = 0, long? LastStepMs = null, bool Roster = false);

    private sealed record Chapter(string CaptionId, long SimTimeMs, IReadOnlySet<string> Sources)
    {
        public bool Holds(BusEvent evt) => evt.Id == CaptionId || (evt.SimTimeMs == SimTimeMs && Sources.Contains(evt.Source));
    }
}
