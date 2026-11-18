using System.Globalization;
using Bahamut.Contracts;

namespace Bahamut.Presentation;

/// <summary>What the presenter panel shows: the simulator's state and the act 5 switches.</summary>
/// <param name="State">The simulator's last reported state; null if none was seen (not in panel mode, or not started).</param>
/// <param name="Gate">The simulator waits at this gate (decision 0008), or null.</param>
/// <param name="Speed">The last speed the panel set (a multiplier on the scenario's time scale).</param>
public sealed record PanelSnapshot(int Run, SimState? State, string? Note, SimStatus? Gate, long? LatestSimTimeMs, bool CloudConnected, double Speed)
{
    /// <summary>A start is accepted: no run in progress.</summary>
    public bool CanStart => State is null or SimState.Ready or SimState.Finished;

    /// <summary>Something waits for the presenter's continue (a pause, or a gate to skip).</summary>
    public bool CanContinue => State is SimState.Paused or SimState.Waiting;

    /// <summary>A run is in progress and can be aborted.</summary>
    public bool CanReset => State is SimState.Running or SimState.Paused or SimState.Waiting or SimState.Finished;

    /// <summary>The presenter action the simulator waits for, e.g. "kill fleet-dispatch", or null.</summary>
    public string? ExpectedPresenterAction => Gate is { WaitingForRole: LiveControl.PresenterRole } gate ? gate.WaitingFor : null;
}

/// <summary>
/// The presenter panel's model (increment 13, decisions 0008 and 0009): tracks <c>sim.status</c>, the cloud link
/// and the panel's speed, and builds the panel's events. Every event has source <see cref="Source"/>, an id
/// <c>presenter-panel-NNNN</c>, and the latest simulated time seen on the bus, which is the gate's time while
/// the simulator waits at one. Kill switches and cloud actions are the same messages the script sends.
/// </summary>
public sealed class LiveControl
{
    public const string Source = "presenter-panel";

    /// <summary>The role a presenter gate names in <c>sim.status</c>.</summary>
    public const string PresenterRole = "presenter";

    private readonly Lock gate = new();
    private readonly HashSet<string> seen = new(StringComparer.Ordinal);
    private int run;
    private int sequence;
    private SimState? state;
    private string? note;
    private SimStatus? waiting;
    private long? latest;
    private bool cloudConnected = true;
    private double speed = 1;

    /// <summary>Raised after every change, on the thread that made it.</summary>
    public event Action? Changed;

    public PanelSnapshot Snapshot
    {
        get
        {
            lock (gate)
            {
                return new PanelSnapshot(run, state, note, waiting, latest, cloudConnected, speed);
            }
        }
    }

    /// <summary>How a gate names a presenter action: "cloud.disconnect", "kill fleet-dispatch".</summary>
    public static string Describe(ControlCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command.Target is null ? command.Action : $"{command.Action} {command.Target}";
    }

    /// <summary>Applies a bus event; returns true if the panel changed.</summary>
    public bool Add(BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        lock (gate)
        {
            if (ScenarioRun.Starts(evt))
            {
                run++;
                seen.Clear();
                cloudConnected = true;
                waiting = null;

                // The commands are stamped with this run's time from now on, not the previous run's end: the simulated
                // world advances its clock with every event it sees (increment 14).
                latest = null;
            }

            if (!seen.Add(evt.Id))
            {
                return false;
            }

            latest = latest is { } l ? Math.Max(l, evt.SimTimeMs) : evt.SimTimeMs;
            switch (evt.Subject)
            {
                case Subjects.SimStatus:
                    var status = evt.Read<SimStatus>();
                    state = status.State;
                    note = status.Note;
                    waiting = status.State == SimState.Waiting ? status : null;
                    if (status.State == SimState.Ready)
                    {
                        latest = null; // a reset: the next run starts from the scenario's start
                    }

                    break;

                case Subjects.CloudStatus:
                    cloudConnected = evt.Read<CloudStatus>().Connected;
                    break;

                case Subjects.SimControl when evt.Read<SimControl>() is { Action: SimControl.SetSpeed, Speed: { } multiplier }:
                    speed = multiplier;
                    break;
            }
        }

        Changed?.Invoke();
        return true;
    }

    /// <summary>A command for the simulator: start, continue, speed (with <paramref name="speedMultiplier"/>) or reset.</summary>
    public BusEvent Command(string action, double? speedMultiplier = null) =>
        Create(Subjects.SimControl, new SimControl(action, action == SimControl.SetSpeed ? speedMultiplier ?? 1 : null));

    /// <summary>Switches an agent off (<paramref name="off"/>) or on again, on its kill-switch subject.</summary>
    public BusEvent KillSwitch(string agent, bool off) =>
        Create(Subjects.KillSwitch(agent), new ControlCommand(off ? ControlCommand.Kill : ControlCommand.Resume, agent));

    /// <summary>Drops (<paramref name="disconnect"/>) or restores the cloud link, on <c>bahamut.control</c>.</summary>
    public BusEvent CloudLink(bool disconnect) =>
        Create(Subjects.Control, new ControlCommand(disconnect ? ControlCommand.CloudDisconnect : ControlCommand.CloudReconnect));

    private BusEvent Create(string subject, object payload)
    {
        lock (gate)
        {
            var id = string.Create(CultureInfo.InvariantCulture, $"{Source}-{++sequence:D4}");
            return BusEvent.Create(id, subject, latest ?? 0, Source, payload);
        }
    }
}
