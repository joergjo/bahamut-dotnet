using System.Text.Json;
using Bahamut.Contracts;
using Bahamut.Presentation;
using Bahamut.Safety.Envelope;
using Bahamut.Scenario;

namespace Bahamut.Tests;

/// <summary>
/// Increment 34, bookings stay within the envelope: the envelope withdraws a booking it approved as soon as its zone is locked
/// (E8), and when the window starts if it then breaks E8-E10; the window then goes to a person. Orange alone does not withdraw.
/// </summary>
public class BookingWithdrawalTests
{
    private const string Zone = "section-2";
    private static readonly long Start = SimClock.Parse("T+08:00:00");

    private static readonly MaintenanceWindow Window =
        new("maint-fan-2a-safety-risk-0001", "maintenance", "0.3.0", "fan-2a", Zone, "fitter", Start, Start + SimClock.Minutes(120),
            false, "vibration on fan-2a is rising", DecisionType.Autonomous, ["sim-0005"], "hash");

    private int sequence;

    private BusEvent At(string subject, string time, string source, object payload) =>
        BusEvent.Create($"e-{++sequence:D4}", subject, SimClock.Parse(time), source, payload);

    private BusEvent Tick(string time) => At(Subjects.SimTick, time, ScenarioRun.Source, new SimTick());

    private BusEvent Gas(string time, double percent) => At(Subjects.SensorGas, time, ScenarioRun.Source, new GasReading("ch4-2", Zone, GasReading.Methane, percent));

    private BusEvent Risk(string time, TarpLevel level) => At(Subjects.RiskZone, time, EnvelopeRules.RiskSource, new RiskZone(Zone, 0.5, level, []));

    private BusEvent Person(string time, HumanCommand command) => At(Subjects.HumanCommand, time, ScenarioRun.Source, command);

    /// <summary>Feeds the events in order and collects every withdrawal the envelope publishes.</summary>
    private static (EnvelopeState State, List<MaintenanceWithdrawal> Withdrawals) Run(EnvelopeState state, IEnumerable<BusEvent> events)
    {
        var withdrawals = new List<MaintenanceWithdrawal>();
        foreach (var evt in events)
        {
            var (next, outputs) = EnvelopeRules.Apply(state, evt);
            state = next;
            withdrawals.AddRange(outputs.Where(o => o.Subject == Subjects.MaintenanceWindowWithdrawn).Select(o => (MaintenanceWithdrawal)o.Payload));
        }

        return (state, withdrawals);
    }

    /// <summary>Safety Risk has rated the zone yellow and the envelope has booked <see cref="Window"/> at T+04:00.</summary>
    private EnvelopeState Booked()
    {
        var (state, _) = Run(EnvelopeState.Initial, [Risk("T+04:00", TarpLevel.Yellow), At(Subjects.MaintenanceWindowProposed, "T+04:00", "maintenance", Window)]);
        Assert.True(state.Bookings.ContainsKey(Window.Id));
        return state;
    }

    // ---- Before the window: a lock withdraws ------------------------------------------------------------

    [Fact]
    public void A_gas_lock_withdraws_the_booking_from_the_reading_before_the_controllers_zone_lock_arrives()
    {
        var (state, withdrawals) = Run(Booked(), [Gas("T+10:00", MethaneTarp.Orange)]);

        var withdrawal = Assert.Single(withdrawals);
        Assert.Equal((Window.Id, "fan-2a", Zone, Start), (withdrawal.WindowId, withdrawal.Equipment, withdrawal.Zone, withdrawal.StartSimTimeMs));
        Assert.Equal((EnvelopeRules.E8, "section-2 is locked"), (withdrawal.Violations.Single().Rule, withdrawal.Violations.Single().Detail));
        Assert.Empty(state.Bookings);

        // Once only: the controller's lock, the release and the window's start withdraw nothing more.
        var (_, later) = Run(state,
        [
            At(Subjects.ZoneLock, "T+10:00", EnvelopeRules.LockSource, new ZoneLock(Zone, true, "flammable gas")),
            Gas("T+15:00", MethaneTarp.Yellow / 2),
            Tick("T+08:00:00"),
        ]);
        Assert.Empty(later);
    }

    [Fact]
    public void The_controllers_zone_lock_and_a_persons_stop_work_withdraw_the_booking_too()
    {
        var (_, byController) = Run(Booked(), [At(Subjects.ZoneLock, "T+10:00", EnvelopeRules.LockSource, new ZoneLock(Zone, true, "flammable gas"))]);
        Assert.Equal(EnvelopeRules.E8, Assert.Single(byController).Violations.Single().Rule);

        var (_, byPerson) = Run(Booked(), [Person("T+10:00", new HumanCommand(HumanCommand.StopWork, "safety-officer", Zone))]);
        Assert.Equal(EnvelopeRules.E8, Assert.Single(byPerson).Violations.Single().Rule);

        // Neither an agent's lock nor an agent's stop-work counts (increment 21).
        var (kept, byAgents) = Run(Booked(),
        [
            At(Subjects.ZoneLock, "T+10:00", "fleet-dispatch", new ZoneLock(Zone, true, "flammable gas")),
            At(Subjects.HumanCommand, "T+10:00", "fleet-dispatch", new HumanCommand(HumanCommand.StopWork, "safety-officer", Zone)),
        ]);
        Assert.Empty(byAgents);
        Assert.True(kept.Bookings.ContainsKey(Window.Id));
    }

    [Fact]
    public void Orange_people_untrusted_levels_or_a_switched_off_agent_do_not_withdraw_a_booking_before_its_window()
    {
        var (state, withdrawals) = Run(Booked(),
        [
            Risk("T+06:00", TarpLevel.Orange),
            At(Subjects.CrewPosition, "T+07:00", ScenarioRun.Source, new CrewPosition("crew-c", Zone, 3)),
            At(Subjects.KillSwitch("maintenance"), "T+08:00", "presenter-panel", new ControlCommand(ControlCommand.Kill)),
            At(Subjects.KillSwitch(EnvelopeRules.RiskSource), "T+08:00", "presenter-panel", new ControlCommand(ControlCommand.Kill)),
            Tick("T+09:00"),
            Tick("T+07:59:00"),
        ]);

        Assert.Empty(withdrawals);
        Assert.True(state.Bookings.ContainsKey(Window.Id));
    }

    // ---- When the window starts: E8-E10 ----------------------------------------------------------------

    [Fact]
    public void At_the_windows_start_the_booking_is_checked_again_and_then_stands()
    {
        // People in the zone when the window starts (E10), or the zone at orange (E9): withdrawn.
        var (_, crewed) = Run(Booked(), [At(Subjects.CrewPosition, "T+7:30:00", ScenarioRun.Source, new CrewPosition("crew-c", Zone, 3)), Tick("T+08:00:00")]);
        Assert.Equal((EnvelopeRules.E10, "section-2 has people during the window (crew-c)"), (Assert.Single(crewed).Violations.Single().Rule, crewed[0].Violations.Single().Detail));

        var (_, orange) = Run(Booked(), [Risk("T+7:30:00", TarpLevel.Orange), Tick("T+08:00:00")]);
        Assert.Equal(EnvelopeRules.E9, Assert.Single(orange).Violations.Single().Rule);

        // Clean at its start: the booking stands, and the envelope no longer watches it (a lock during the work is the
        // controller's business, as for a truck already in the zone).
        var (started, clean) = Run(Booked(), [Tick("T+07:59:00"), Tick("T+08:00:00")]);
        Assert.Empty(clean);
        Assert.Empty(started.Bookings);
        Assert.Empty(Run(started, [Gas("T+08:30:00", MethaneTarp.Orange)]).Withdrawals);
    }

    // ---- Bookings that end without a withdrawal ----------------------------------------------------------

    [Fact]
    public void A_cancelled_booking_or_one_an_approved_repair_replaced_is_not_withdrawn()
    {
        var cancel = Person("T+09:00", new HumanCommand(HumanCommand.CancelBooking, "safety-officer", Item: Window.Id));
        Assert.Empty(Run(Booked(), [cancel, Gas("T+10:00", MethaneTarp.Orange)]).Withdrawals);

        var repair = Window with { Id = "maint-fan-2a-crew-sim-0001", StartSimTimeMs = SimClock.Parse("T+08:00"), EndSimTimeMs = SimClock.Parse("T+2:08:00"), BroughtForward = true, DecisionType = DecisionType.HumanDecision, Supersedes = Window.Id };
        BusEvent Decision(DecisionOutcome outcome) => At(Subjects.HumanDecision, "T+09:00", "inbox", new HumanDecision(repair.Id, outcome, "safety-officer"));
        var proposed = At(Subjects.MaintenanceWindowProposed, "T+08:00", "maintenance", repair);

        var (approved, none) = Run(Booked(), [proposed, Decision(DecisionOutcome.Approved), Gas("T+10:00", MethaneTarp.Orange)]);
        Assert.Empty(none);
        Assert.Empty(approved.Replacing);

        // Rejected (act 4 of the main show), the booking stands, so a lock still withdraws it.
        var (_, rejected) = Run(Booked(), [proposed, Decision(DecisionOutcome.Rejected), Gas("T+10:00", MethaneTarp.Orange)]);
        Assert.Single(rejected);

        // Still waiting for the person: the booking stands until then.
        Assert.Single(Run(Booked(), [proposed, Gas("T+10:00", MethaneTarp.Orange)]).Withdrawals);
    }

    // ---- The two shows --------------------------------------------------------------------------------

    private static List<BusEvent> Golden(string scenario) =>
        [.. File.ReadAllLines(Path.Combine(TestPaths.RepositoryRoot(), "tests", "golden", $"{scenario}.jsonl"))
            .Where(l => l.Length > 0)
            .Select(l => JsonSerializer.Deserialize<BusEvent>(l, BahamutJson.Options)!)];

    [Fact]
    public void The_methane_show_withdraws_fan_2a_s_booking_at_the_gas_lock_and_the_main_show_withdraws_nothing()
    {
        Assert.DoesNotContain(Golden("seismic-after-blast"), e => e.Subject == Subjects.MaintenanceWindowWithdrawn);

        var methane = Golden("methane-section-2");
        var withdrawal = Assert.Single(methane, e => e.Subject == Subjects.MaintenanceWindowWithdrawn);
        Assert.Equal((SimClock.Parse("T+10:00"), "safety-envelope"), (withdrawal.SimTimeMs, withdrawal.Source));
        Assert.Equal("maint-fan-2a-safety-risk-0001", withdrawal.Read<MaintenanceWithdrawal>().WindowId);

        // Maintenance hands the same window to a person in the same moment; nobody decides it in the show.
        var handed = methane.Single(e => e.Subject == Subjects.MaintenanceWindowProposed && e.Read<MaintenanceWindow>().Supersedes == "maint-fan-2a-safety-risk-0001" && !e.Read<MaintenanceWindow>().BroughtForward);
        var window = handed.Read<MaintenanceWindow>();
        Assert.Equal((withdrawal.SimTimeMs, DecisionType.HumanDecision, Start), (handed.SimTimeMs, window.DecisionType, window.StartSimTimeMs));
        Assert.Contains(withdrawal.Id, window.Evidence);
        Assert.DoesNotContain(methane, e => e.Subject == Subjects.HumanDecision && e.Read<HumanDecision>().RecommendationId == window.Id);
    }

    [Fact]
    public void A_withdrawal_reads_in_plain_words_and_names_its_rule()
    {
        var evt = Golden("methane-section-2").Single(e => e.Subject == Subjects.MaintenanceWindowWithdrawn);
        var entry = Feed.ToEntry(1, evt);

        Assert.Equal((Provenance.SafetyLayer, "E8", FeedTone.Warning), (entry.Provenance, entry.Rule, entry.Tone));
        Assert.Equal("maint-fan-2a-safety-risk-0001", entry.Decides);
        Assert.StartsWith("Booking withdrawn: service fan-2a at the shift change, ", entry.Plain, StringComparison.Ordinal);
        Assert.Equal("maint-fan-2a-safety-risk-0001 WITHDRAWN: E8 section-2 is locked", EventText.Describe(evt));
        Assert.Contains(ActivityStream.Lines([entry]), l => l.Entry == entry);
    }
}
