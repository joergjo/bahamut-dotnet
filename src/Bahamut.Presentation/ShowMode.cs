using Bahamut.Contracts;

namespace Bahamut.Presentation;

/// <summary>What the control room offers (increment 22a, <c>docs/storyboard.md</c> "Q&amp;A · after Show summary").</summary>
public enum ControlRoomMode
{
    /// <summary>During the acts: only the controls the current act uses.</summary>
    Show,

    /// <summary>After Show summary: every control, for questions.</summary>
    QandA,
}

/// <summary>Which controls a mode shows (increment 22a). Show mode keeps only what an act uses; Q&amp;A mode shows everything.</summary>
/// <param name="SiteSwitches">Autonomy off/on and All agents off/on in the header.</param>
/// <param name="ZoneCommands">Stop work, Resume work and Evacuate when a zone is clicked.</param>
/// <param name="EveryAgentSwitch">Every agent's switch; otherwise only the one a presenter gate expects.</param>
/// <param name="HandOverDecisions">Approve and Reject on a "hand the truck over" card.</param>
/// <param name="Dispatch">Routes and Dispatch on a waiting truck's card.</param>
/// <param name="Ask">Ask with the model on the selected activity entry: preset questions and a question field (increment 27).</param>
/// <param name="CancelBooking">Cancel booking on a selected booking of an agent (increment 23).</param>
public sealed record ModeControls(bool SiteSwitches, bool ZoneCommands, bool EveryAgentSwitch, bool HandOverDecisions, bool Dispatch, bool Ask, bool CancelBooking)
{
    public static ModeControls For(ControlRoomMode mode) => mode == ControlRoomMode.QandA
        ? new(SiteSwitches: true, ZoneCommands: true, EveryAgentSwitch: true, HandOverDecisions: true, Dispatch: true, Ask: true, CancelBooking: true)
        : new(SiteSwitches: false, ZoneCommands: false, EveryAgentSwitch: false, HandOverDecisions: false, Dispatch: false, Ask: false, CancelBooking: false);

    /// <summary>
    /// The agent's switch is shown: in Q&amp;A mode every one, in show mode only the one a presenter gate expects
    /// (<paramref name="expectedAction"/>, e.g. "kill fleet-dispatch").
    /// </summary>
    public bool ShowsSwitchOf(string agent, string? expectedAction)
    {
        ArgumentNullException.ThrowIfNull(agent);
        return EveryAgentSwitch || expectedAction == $"{ControlCommand.Kill} {agent}" || expectedAction == $"{ControlCommand.Resume} {agent}";
    }
}

/// <summary>
/// The control room's mode, shared by every page like the end card's script (increment 22a): show mode from a run's start
/// (and after a reset), Q&amp;A mode once the presenter presses Show summary. Every viewer, the stage run's browser too, sees
/// the same mode. Fed every bus event; <see cref="EnterQandA"/> is called by the page that shows the summary.
/// </summary>
public sealed class ShowMode
{
    private readonly Lock gate = new();
    private ControlRoomMode mode = ControlRoomMode.Show;

    /// <summary>Raised after the mode changed, on the thread that changed it.</summary>
    public event Action? Changed;

    public ControlRoomMode Mode
    {
        get
        {
            lock (gate)
            {
                return mode;
            }
        }
    }

    public ModeControls Controls => ModeControls.For(Mode);

    /// <summary>A new run or a reset starts in show mode again.</summary>
    public void Add(BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        if (ScenarioRun.Starts(evt) || (evt.Subject == Subjects.SimStatus && evt.Read<SimStatus>().State == SimState.Ready))
        {
            Set(ControlRoomMode.Show);
        }
    }

    /// <summary>The presenter showed the summary: questions from now on, until the next run.</summary>
    public void EnterQandA() => Set(ControlRoomMode.QandA);

    private void Set(ControlRoomMode next)
    {
        lock (gate)
        {
            if (mode == next)
            {
                return;
            }

            mode = next;
        }

        Changed?.Invoke();
    }
}
