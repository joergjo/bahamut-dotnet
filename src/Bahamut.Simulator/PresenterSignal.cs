namespace Bahamut.Simulator;

/// <summary>
/// The presenter's "continue": Enter at the console or the panel's continue (decision 0009). A press completes
/// whatever waits for it right now (a pause, or a gate to skip); a press while nothing waits is dropped, so a
/// stray click or Enter never skips the next pause.
/// </summary>
public sealed class PresenterSignal
{
    private readonly Lock gate = new();
    private TaskCompletionSource? waiter;

    /// <summary>True while a pause or gate waits for the presenter.</summary>
    public bool IsWaiting
    {
        get
        {
            lock (gate)
            {
                return waiter is not null;
            }
        }
    }

    /// <summary>Completes on the next press.</summary>
    public Task WaitAsync(CancellationToken cancellationToken)
    {
        lock (gate)
        {
            waiter ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return waiter.Task.WaitAsync(cancellationToken);
        }
    }

    /// <summary>Continues whatever waits; returns false if nothing did.</summary>
    public bool Press()
    {
        TaskCompletionSource? done;
        lock (gate)
        {
            done = waiter;
            waiter = null;
        }

        return done?.TrySetResult() ?? false;
    }

    /// <summary>Presses on every line the presenter enters at the console (one background thread).</summary>
    public void ReadConsole(TextReader input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var reader = new Thread(() =>
        {
            while (input.ReadLine() is not null)
            {
                Press();
            }
        })
        {
            IsBackground = true,
            Name = "presenter-console",
        };
        reader.Start();
    }
}

/// <summary>The presenter's speed: a multiplier on the scenario's time scale, changeable during a run.</summary>
public sealed class SimPace
{
    public const double Min = 0.25;
    public const double Max = 16;

    private double multiplier = 1;

    public double Multiplier
    {
        get => Volatile.Read(ref multiplier);
        set => Volatile.Write(ref multiplier, Math.Clamp(value, Min, Max));
    }
}
