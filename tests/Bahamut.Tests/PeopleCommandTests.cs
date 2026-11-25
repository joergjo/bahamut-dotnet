using Bahamut.Agents.FleetDispatch;
using Bahamut.Agents.SafetyRisk;
using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Demo.Kernel;
using Bahamut.Presentation;
using Bahamut.Safety.Envelope;
using Bahamut.Safety.ExclusionZone;
using Bahamut.Scenario;

namespace Bahamut.Tests;

/// <summary>
/// Increment 21: people start stop-work, evacuation and kill switches at every level (<c>human.command</c>). Each command is
/// played in the kernel at a gate of the main scenario and gives a pinned log; nothing an agent publishes lifts a person's lock.
/// </summary>
public class PeopleCommandTests
{
    private int sequence;

    private BusEvent Command(string time, string kind, string role, string? zone = null, string source = Inbox.Source) =>
        BusEvent.Create($"cmd-{++sequence:D4}", Subjects.HumanCommand, SimClock.Parse(time), source, new HumanCommand(kind, role, zone));

    private BusEvent StopWork(string zone, string time, string source = Inbox.Source) => Command(time, HumanCommand.StopWork, Inbox.Role, zone, source);

    private BusEvent ResumeWork(string zone, string time, string source = Inbox.Source) => Command(time, HumanCommand.ResumeWork, Inbox.Role, zone, source);

    private BusEvent Switch(string kind, string time) => Command(time, kind, FleetCommand.Controller);

    private static BusEvent Dispatch(int number, string time, string truck, params string[] route) =>
        BusEvent.Create($"inbox-dispatch-{number:D4}", Subjects.FleetCommandProposed, SimClock.Parse(time), Inbox.Source,
            new FleetCommand($"controller-cmd-{number:D4}", truck, route, FleetCommand.Controller, "test"));

    private static BusEvent From(string id, string subject, string time, string source, object payload) =>
        BusEvent.Create(id, subject, SimClock.Parse(time), source, payload);

    /// <summary>
    /// The main scenario with its clock, without act 6 (increment 37): these tests are about people's commands in acts 4 and 5,
    /// so nobody switches Fleet Dispatch back on and both autonomous trucks keep waiting for a person.
    /// </summary>
    private static List<ScheduledItem> MainSchedule() =>
        TestScenarios.MainScheduleWithoutAct6();

    private static List<ScheduledItem> With(List<ScheduledItem> items, params BusEvent[] events)
    {
        foreach (var evt in events)
        {
            var at = items.FindIndex(i => i.SimTimeMs > evt.SimTimeMs);
            items.Insert(at < 0 ? items.Count : at, new ScheduledItem(evt.SimTimeMs, evt, null));
        }

        return items;
    }

    private static Task<IReadOnlyList<BusEvent>> Run(IReadOnlyList<ScheduledItem> items) =>
        new DemoKernel(DemoComponents.Create()).RunAsync(items, TestContext.Current.CancellationToken);

    // The manned trucks' haul cycle and the advice to their drivers (increments 26a, 26b) have nothing to do with people's
    // commands and are left out.
    private static string[] Lines(IEnumerable<BusEvent> log, string from) =>
        [.. log.Where(e => e.SimTimeMs >= SimClock.Parse(from) && e.Subject != Subjects.FleetAdvice && !(e.Subject == Subjects.FleetState && e.Read<FleetState>().Type == TruckType.Manned))
            .Select(e => $"{e.SimTime} | {e.Source} | {EventText.ShortSubject(e.Subject)} | {EventText.Describe(e)}")];

    // ---- Contracts -----------------------------------------------------------------------------------

    [Fact]
    public void Only_people_give_commands()
    {
        Assert.Equal([ScenarioCompiler.Source, Inbox.Source, LiveControl.Source], HumanCommand.PeopleSources);
        Assert.NotNull(HumanCommand.FromPerson(StopWork("section-4", "T+15:00")));
        Assert.NotNull(HumanCommand.FromPerson(StopWork("section-4", "T+15:00", ScenarioCompiler.Source)));
        Assert.NotNull(HumanCommand.FromPerson(StopWork("section-4", "T+15:00", LiveControl.Source)));

        Assert.Null(HumanCommand.FromPerson(StopWork("section-4", "T+15:00", SafetyRiskAgent.AgentName))); // an agent
        Assert.Null(HumanCommand.FromPerson(StopWork("section-4", "T+15:00", ExclusionZoneController.ComponentName))); // the safety layer
        Assert.Null(HumanCommand.FromPerson(StopWork("nowhere", "T+15:00"))); // unknown zone
        Assert.Null(HumanCommand.FromPerson(Command("T+15:00", HumanCommand.Evacuate, Inbox.Role))); // a zone command needs a zone
        Assert.Null(HumanCommand.FromPerson(Command("T+15:00", HumanCommand.AgentsOff, FleetCommand.Controller, "section-4"))); // a switch has none
        Assert.Null(HumanCommand.FromPerson(Command("T+15:00", "self-destruct", FleetCommand.Controller)));
    }

    [Fact]
    public void Locks_and_halt_lifts_count_only_from_the_exclusion_zone_controller()
    {
        Assert.Equal(ExclusionZoneController.ComponentName, EnvelopeRules.LockSource);
        Assert.Equal(ExclusionZoneController.ComponentName, FleetSimulator.HaltSource);
    }

    [Fact]
    public void The_control_room_sends_zone_commands_as_the_safety_officer_and_switches_as_the_controller()
    {
        var control = new LiveControl();
        var stop = control.PersonCommand(SignedIn.SafetyOfficer, HumanCommand.StopWork, "section-4")!;
        var off = control.PersonCommand(SignedIn.Controller, HumanCommand.AgentsOff)!;

        Assert.Equal((Subjects.HumanCommand, LiveControl.Source), (stop.Subject, stop.Source));
        Assert.Equal(new HumanCommand(HumanCommand.StopWork, Inbox.Role, "section-4", Person: "Thandi Mokoena"), HumanCommand.FromPerson(stop));
        Assert.Equal(new HumanCommand(HumanCommand.AgentsOff, FleetCommand.Controller, Person: "Pieter Botha"), HumanCommand.FromPerson(off));

        // Increment 29: a command outside the signed-in person's role is not built.
        Assert.Null(control.PersonCommand(SignedIn.Controller, HumanCommand.StopWork, "section-4"));
        Assert.Null(control.PersonCommand(SignedIn.SafetyOfficer, HumanCommand.AutonomyOff));
        Assert.Null(control.PersonCommand(SignedIn.Presenter, HumanCommand.CancelBooking, item: "maint-1"));
    }

    // ---- Kernel: each command at a gate, pinned logs ------------------------------------------------

    [Fact]
    public async Task Stop_work_at_the_t16_gate_holds_past_the_blast_window_until_a_person_resumes_work()
    {
        var log = await Run(With(MainSchedule(), StopWork("section-3", "T+16:00"), ResumeWork("section-3", "T+35:00")));

        // Not released at T+30:00 when the blast's re-entry window ends: the person's lock still holds (X7).
        Assert.Equal(
        [
        "T+00:16:00 | simulator | human.decision | safety-officer (Thandi Mokoena) REJECTED maint-fan-4b-crew-sim-0001: Section-4 is orange and the fitter would exceed the 10-hour limit",
        "T+00:16:00 | inbox | human.command | safety-officer STOP-WORK section-3",
        "T+00:16:00 | exclusion-zone | zone.lock | section-3 LOCKED (stop-work by safety-officer) until further notice",
        "T+00:16:00 | exclusion-zone | fleet.halt | HALT autonomous vehicles in section-3 (stop-work by safety-officer)",
        "T+00:20:00 | simulator | survey.report | survey report: section-3 cleared",
        "T+00:20:00 | fleet-dispatch | fleet.cmd.proposed | fleet-dispatch-cmd-0005: truck-c via crusher > decline > section-5-ramp > section-4 > section-3 (by fleet-dispatch)",
        "T+00:20:00 | safety-envelope | envelope.verdict | fleet-dispatch-cmd-0005 REJECTED: E1 section-3 is locked; E2 section-4 is at orange; E3 section-5-ramp is adjacent to section-4 at orange; E3 section-3 is adjacent to section-4 at orange; E11 section-4 is halted; E11 section-3 is halted",
        "T+00:20:00 | fleet-dispatch | fleet.cmd.proposed | fleet-dispatch-cmd-0006: truck-c via crusher > decline > section-5-ramp > section-2 > section-3 (by fleet-dispatch)",
        "T+00:20:00 | safety-envelope | envelope.verdict | fleet-dispatch-cmd-0006 REJECTED: E1 section-3 is locked; E3 section-5-ramp is adjacent to section-4 at orange; E3 section-3 is adjacent to section-4 at orange; E11 section-3 is halted",
        "T+00:20:00 | fleet-dispatch | fleet.cmd.proposed | fleet-dispatch-cmd-0007: truck-c via crusher > decline > section-1 > section-2 > section-3 (by fleet-dispatch)",
        "T+00:20:00 | safety-envelope | envelope.verdict | fleet-dispatch-cmd-0007 REJECTED: E1 section-3 is locked; E3 section-3 is adjacent to section-4 at orange; E7 section-1 has people (crew-a, crew-b); E11 section-3 is halted",
        "T+00:20:00 | fleet-dispatch | fleet.cmd.proposed | fleet-dispatch-cmd-0008: truck-c via crusher (by fleet-dispatch)",
        "T+00:20:00 | fleet-dispatch | fleet.recommendation | truck-c: Manual dispatch for truck-c at crusher: no route was approved by the safety envelope. [human-decision]",
        "T+00:20:00 | safety-envelope | envelope.verdict | fleet-dispatch-cmd-0008 APPROVED",
        "T+00:20:00 | safety-envelope | fleet.cmd.approved | fleet-dispatch-cmd-0008: truck-c via crusher (by fleet-dispatch)",
        "T+00:20:00 | fleet-sim | fleet.state | truck-c (autonomous) idle at crusher",
        "T+00:20:30 | simulator | control.killswitch.fleet-dispatch | kill switch fleet-dispatch: ENGAGED",
        "T+00:20:30 | fleet-sim | fleet.state | truck-a (autonomous) manual-dispatch at decline",
        "T+00:20:30 | fleet-sim | fleet.state | truck-c (autonomous) manual-dispatch at crusher",
        "T+00:27:00 | safety-risk | risk.zone | section-4: yellow, score 0.50",
        "T+00:35:00 | inbox | human.command | safety-officer RESUME-WORK section-3",
        "T+00:35:00 | exclusion-zone | zone.lock | section-3 released (work resumed by safety-officer)",
        "T+00:35:00 | exclusion-zone | fleet.halt.lifted | halt lifted in section-3 (work resumed by safety-officer)",
        "T+00:42:00 | exclusion-zone | fleet.halt.lifted | halt lifted in section-4 (no seismic event of M1.5 or more for 30 min)",
        "T+00:43:00 | safety-risk | risk.zone | section-4: green, score 0.15",
        ], Lines(log, "T+16:00"));
    }

    [Fact]
    public async Task Evacuate_at_the_t15_gate_withdraws_the_crew_as_an_approved_withdrawal_does()
    {
        var approved = await Run(MainSchedule());
        var items = MainSchedule();
        items.RemoveAll(i => i.Event?.Subject == Subjects.HumanDecision && i.SimTimeMs == SimClock.Parse("T+15:00"));
        var log = await Run(With(items, Command("T+15:00", HumanCommand.Evacuate, Inbox.Role, "section-4")));

        Assert.Equal(
        [
        "T+00:15:00 | inbox | human.command | safety-officer EVACUATE section-4",
        "T+00:15:00 | crew-sim | crew.position | crew-a (6 people) in section-1",
        "T+00:15:00 | maintenance | maint.window.proposed | fan-4b in section-4: T+00:15:00-T+02:15:00 BROUGHT FORWARD (replaces maint-fan-4b-sim-0006) [human-decision]",
        "T+00:15:00 | shift-planning | shift.roster.proposed | crew-a: section-4 -> section-1 until T+08:00:00; FLAGGED: a-fitter (fitter) would work 10 h 35 min by T+08:00:00, more than 10 h per shift [human-decision]",
        "T+00:16:00 | simulator | human.decision | safety-officer (Thandi Mokoena) REJECTED maint-fan-4b-crew-sim-0001: Section-4 is orange and the fitter would exceed the 10-hour limit",
        "T+00:20:00 | simulator | survey.report | survey report: section-3 cleared",
        "T+00:20:00 | fleet-dispatch | fleet.cmd.proposed | fleet-dispatch-cmd-0005: truck-c via crusher > decline > section-5-ramp > section-4 > section-3 (by fleet-dispatch)",
        "T+00:20:00 | safety-envelope | envelope.verdict | fleet-dispatch-cmd-0005 REJECTED: E1 section-3 is locked; E2 section-4 is at orange; E3 section-5-ramp is adjacent to section-4 at orange; E3 section-3 is adjacent to section-4 at orange; E11 section-4 is halted",
        "T+00:20:00 | fleet-dispatch | fleet.cmd.proposed | fleet-dispatch-cmd-0006: truck-c via crusher > decline > section-5-ramp > section-2 > section-3 (by fleet-dispatch)",
        "T+00:20:00 | safety-envelope | envelope.verdict | fleet-dispatch-cmd-0006 REJECTED: E1 section-3 is locked; E3 section-5-ramp is adjacent to section-4 at orange; E3 section-3 is adjacent to section-4 at orange",
        "T+00:20:00 | fleet-dispatch | fleet.cmd.proposed | fleet-dispatch-cmd-0007: truck-c via crusher > decline > section-1 > section-2 > section-3 (by fleet-dispatch)",
        "T+00:20:00 | safety-envelope | envelope.verdict | fleet-dispatch-cmd-0007 REJECTED: E1 section-3 is locked; E3 section-3 is adjacent to section-4 at orange; E7 section-1 has people (crew-a, crew-b)",
        "T+00:20:00 | fleet-dispatch | fleet.cmd.proposed | fleet-dispatch-cmd-0008: truck-c via crusher (by fleet-dispatch)",
        "T+00:20:00 | fleet-dispatch | fleet.recommendation | truck-c: Manual dispatch for truck-c at crusher: no route was approved by the safety envelope. [human-decision]",
        "T+00:20:00 | safety-envelope | envelope.verdict | fleet-dispatch-cmd-0008 APPROVED",
        "T+00:20:00 | safety-envelope | fleet.cmd.approved | fleet-dispatch-cmd-0008: truck-c via crusher (by fleet-dispatch)",
        "T+00:20:00 | fleet-sim | fleet.state | truck-c (autonomous) idle at crusher",
        "T+00:20:30 | simulator | control.killswitch.fleet-dispatch | kill switch fleet-dispatch: ENGAGED",
        "T+00:20:30 | fleet-sim | fleet.state | truck-a (autonomous) manual-dispatch at decline",
        "T+00:20:30 | fleet-sim | fleet.state | truck-c (autonomous) manual-dispatch at crusher",
        "T+00:27:00 | safety-risk | risk.zone | section-4: yellow, score 0.50",
        "T+00:30:00 | exclusion-zone | zone.lock | section-3 released (re-entry window elapsed)",
        "T+00:42:00 | exclusion-zone | fleet.halt.lifted | halt lifted in section-4 (no seismic event of M1.5 or more for 30 min)",
        "T+00:43:00 | safety-risk | risk.zone | section-4: green, score 0.15",
        ], Lines(log, "T+15:00"));

        // Apart from the person's command, the world goes on exactly as after the approval.
        Assert.Equal(Lines(approved, "T+15:00").Skip(1), Lines(log, "T+15:00").Skip(1));
    }

    [Fact]
    public async Task Autonomy_off_at_the_t16_gate_stops_autonomous_trucks_until_a_person_switches_it_on()
    {
        var log = await Run(With(MainSchedule(), Switch(HumanCommand.AutonomyOff, "T+16:00"), Switch(HumanCommand.AutonomyOn, "T+20:15")));

        // While autonomy is off the survey report at T+20:00 sends nobody; switched on, dispatch sends truck-c on.
        Assert.Equal(
        [
        "T+00:16:00 | simulator | human.decision | safety-officer (Thandi Mokoena) REJECTED maint-fan-4b-crew-sim-0001: Section-4 is orange and the fitter would exceed the 10-hour limit",
        "T+00:16:00 | inbox | human.command | controller AUTONOMY-OFF",
        "T+00:16:00 | fleet-sim | fleet.state | truck-a (autonomous) manual-dispatch at decline",
        "T+00:16:00 | fleet-sim | fleet.state | truck-c (autonomous) manual-dispatch at crusher",
        "T+00:20:00 | simulator | survey.report | survey report: section-3 cleared",
        "T+00:20:15 | inbox | human.command | controller AUTONOMY-ON",
        "T+00:20:15 | fleet-sim | fleet.state | truck-a (autonomous) idle at decline",
        "T+00:20:15 | fleet-sim | fleet.state | truck-c (autonomous) idle at crusher",
        "T+00:20:15 | fleet-dispatch | fleet.cmd.proposed | fleet-dispatch-cmd-0005: truck-c via crusher > decline > section-5-ramp > section-4 > section-3 (by fleet-dispatch)",
        "T+00:20:15 | safety-envelope | envelope.verdict | fleet-dispatch-cmd-0005 REJECTED: E1 section-3 is locked; E2 section-4 is at orange; E3 section-5-ramp is adjacent to section-4 at orange; E3 section-3 is adjacent to section-4 at orange; E11 section-4 is halted",
        "T+00:20:15 | fleet-dispatch | fleet.cmd.proposed | fleet-dispatch-cmd-0006: truck-c via crusher > decline > section-5-ramp > section-2 > section-3 (by fleet-dispatch)",
        "T+00:20:15 | safety-envelope | envelope.verdict | fleet-dispatch-cmd-0006 REJECTED: E1 section-3 is locked; E3 section-5-ramp is adjacent to section-4 at orange; E3 section-3 is adjacent to section-4 at orange",
        "T+00:20:15 | fleet-dispatch | fleet.cmd.proposed | fleet-dispatch-cmd-0007: truck-c via crusher > decline > section-1 > section-2 > section-3 (by fleet-dispatch)",
        "T+00:20:15 | safety-envelope | envelope.verdict | fleet-dispatch-cmd-0007 REJECTED: E1 section-3 is locked; E3 section-3 is adjacent to section-4 at orange; E7 section-1 has people (crew-a, crew-b)",
        "T+00:20:15 | fleet-dispatch | fleet.cmd.proposed | fleet-dispatch-cmd-0008: truck-c via crusher (by fleet-dispatch)",
        "T+00:20:15 | fleet-dispatch | fleet.recommendation | truck-c: Manual dispatch for truck-c at crusher: no route was approved by the safety envelope. [human-decision]",
        "T+00:20:15 | safety-envelope | envelope.verdict | fleet-dispatch-cmd-0008 APPROVED",
        "T+00:20:15 | safety-envelope | fleet.cmd.approved | fleet-dispatch-cmd-0008: truck-c via crusher (by fleet-dispatch)",
        "T+00:20:15 | fleet-sim | fleet.state | truck-c (autonomous) idle at crusher",
        "T+00:20:30 | simulator | control.killswitch.fleet-dispatch | kill switch fleet-dispatch: ENGAGED",
        "T+00:20:30 | fleet-sim | fleet.state | truck-a (autonomous) manual-dispatch at decline",
        "T+00:20:30 | fleet-sim | fleet.state | truck-c (autonomous) manual-dispatch at crusher",
        "T+00:27:00 | safety-risk | risk.zone | section-4: yellow, score 0.50",
        "T+00:30:00 | exclusion-zone | zone.lock | section-3 released (re-entry window elapsed)",
        "T+00:42:00 | exclusion-zone | fleet.halt.lifted | halt lifted in section-4 (no seismic event of M1.5 or more for 30 min)",
        "T+00:43:00 | safety-risk | risk.zone | section-4: green, score 0.15",
        ], Lines(log, "T+16:00"));
    }

    [Fact]
    public async Task All_agents_off_at_the_t20_30_gate_hands_the_trucks_to_people_and_e4_holds_until_safety_risk_is_back()
    {
        var items = MainSchedule();
        items.RemoveAll(i => i.Event is { } e && Subjects.IsKillSwitch(e.Subject, out _)); // the site-wide switch instead of act 5's kill
        var log = await Run(With(
            items,
            Switch(HumanCommand.AgentsOff, "T+20:30"),
            Dispatch(1, "T+21:00", "truck-a", MineLayout.Decline, MineLayout.Crusher),
            Dispatch(2, "T+21:00", "truck-a", MineLayout.Decline),
            Switch(HumanCommand.AgentsOn, "T+22:00"),
            Dispatch(3, "T+23:30", "truck-a", MineLayout.Decline, MineLayout.Crusher)));

        // A person's route is rejected while every agent is off (no trusted risk levels), a stop passes; after agents-on and
        // Safety Risk's next heartbeat (T+23:00) the same route is approved.
        Assert.Equal(
        [
        "T+00:20:00 | simulator | survey.report | survey report: section-3 cleared",
        "T+00:20:00 | fleet-dispatch | fleet.cmd.proposed | fleet-dispatch-cmd-0005: truck-c via crusher > decline > section-5-ramp > section-4 > section-3 (by fleet-dispatch)",
        "T+00:20:00 | safety-envelope | envelope.verdict | fleet-dispatch-cmd-0005 REJECTED: E1 section-3 is locked; E2 section-4 is at orange; E3 section-5-ramp is adjacent to section-4 at orange; E3 section-3 is adjacent to section-4 at orange; E11 section-4 is halted",
        "T+00:20:00 | fleet-dispatch | fleet.cmd.proposed | fleet-dispatch-cmd-0006: truck-c via crusher > decline > section-5-ramp > section-2 > section-3 (by fleet-dispatch)",
        "T+00:20:00 | safety-envelope | envelope.verdict | fleet-dispatch-cmd-0006 REJECTED: E1 section-3 is locked; E3 section-5-ramp is adjacent to section-4 at orange; E3 section-3 is adjacent to section-4 at orange",
        "T+00:20:00 | fleet-dispatch | fleet.cmd.proposed | fleet-dispatch-cmd-0007: truck-c via crusher > decline > section-1 > section-2 > section-3 (by fleet-dispatch)",
        "T+00:20:00 | safety-envelope | envelope.verdict | fleet-dispatch-cmd-0007 REJECTED: E1 section-3 is locked; E3 section-3 is adjacent to section-4 at orange; E7 section-1 has people (crew-a, crew-b)",
        "T+00:20:00 | fleet-dispatch | fleet.cmd.proposed | fleet-dispatch-cmd-0008: truck-c via crusher (by fleet-dispatch)",
        "T+00:20:00 | fleet-dispatch | fleet.recommendation | truck-c: Manual dispatch for truck-c at crusher: no route was approved by the safety envelope. [human-decision]",
        "T+00:20:00 | safety-envelope | envelope.verdict | fleet-dispatch-cmd-0008 APPROVED",
        "T+00:20:00 | safety-envelope | fleet.cmd.approved | fleet-dispatch-cmd-0008: truck-c via crusher (by fleet-dispatch)",
        "T+00:20:00 | fleet-sim | fleet.state | truck-c (autonomous) idle at crusher",
        "T+00:20:30 | inbox | human.command | controller AGENTS-OFF",
        "T+00:20:30 | fleet-sim | fleet.state | truck-a (autonomous) manual-dispatch at decline",
        "T+00:20:30 | fleet-sim | fleet.state | truck-c (autonomous) manual-dispatch at crusher",
        "T+00:21:00 | inbox | fleet.cmd.proposed | controller-cmd-0001: truck-a via decline > crusher (by controller)",
        "T+00:21:00 | safety-envelope | envelope.verdict | controller-cmd-0001 REJECTED: E4 all agents are switched off, safety-risk too, so its risk levels cannot be trusted",
        "T+00:21:00 | inbox | fleet.cmd.proposed | controller-cmd-0002: truck-a via decline (by controller)",
        "T+00:21:00 | safety-envelope | envelope.verdict | controller-cmd-0002 APPROVED",
        "T+00:21:00 | safety-envelope | fleet.cmd.approved | controller-cmd-0002: truck-a via decline (by controller)",
        "T+00:21:00 | fleet-sim | fleet.state | truck-a (autonomous) idle at decline",
        "T+00:22:00 | inbox | human.command | controller AGENTS-ON",
        // agents-on hands truck-c back to Fleet Dispatch, which tries again and hands it to a person; truck-a, stopped by a person, stays with people (increment 37).
        "T+00:22:00 | fleet-sim | fleet.state | truck-c (autonomous) idle at crusher",
        "T+00:22:00 | fleet-dispatch | fleet.cmd.proposed | fleet-dispatch-cmd-0009: truck-c via crusher > decline > section-5-ramp > section-4 > section-3 (by fleet-dispatch)",
        "T+00:22:00 | safety-envelope | envelope.verdict | fleet-dispatch-cmd-0009 REJECTED: E1 section-3 is locked; E2 section-4 is at orange; E3 section-5-ramp is adjacent to section-4 at orange; E3 section-3 is adjacent to section-4 at orange; E11 section-4 is halted",
        "T+00:22:00 | fleet-dispatch | fleet.cmd.proposed | fleet-dispatch-cmd-0010: truck-c via crusher > decline > section-5-ramp > section-2 > section-3 (by fleet-dispatch)",
        "T+00:22:00 | safety-envelope | envelope.verdict | fleet-dispatch-cmd-0010 REJECTED: E1 section-3 is locked; E3 section-5-ramp is adjacent to section-4 at orange; E3 section-3 is adjacent to section-4 at orange",
        "T+00:22:00 | fleet-dispatch | fleet.cmd.proposed | fleet-dispatch-cmd-0011: truck-c via crusher > decline > section-1 > section-2 > section-3 (by fleet-dispatch)",
        "T+00:22:00 | safety-envelope | envelope.verdict | fleet-dispatch-cmd-0011 REJECTED: E1 section-3 is locked; E3 section-3 is adjacent to section-4 at orange; E7 section-1 has people (crew-a, crew-b)",
        "T+00:22:00 | fleet-dispatch | fleet.cmd.proposed | fleet-dispatch-cmd-0012: truck-c via crusher (by fleet-dispatch)",
        "T+00:22:00 | fleet-dispatch | fleet.recommendation | truck-c: Manual dispatch for truck-c at crusher: no route was approved by the safety envelope. [human-decision]",
        "T+00:22:00 | safety-envelope | envelope.verdict | fleet-dispatch-cmd-0012 APPROVED",
        "T+00:22:00 | safety-envelope | fleet.cmd.approved | fleet-dispatch-cmd-0012: truck-c via crusher (by fleet-dispatch)",
        "T+00:22:00 | fleet-sim | fleet.state | truck-c (autonomous) idle at crusher",
        "T+00:23:30 | inbox | fleet.cmd.proposed | controller-cmd-0003: truck-a via decline > crusher (by controller)",
        "T+00:23:30 | safety-envelope | envelope.verdict | controller-cmd-0003 APPROVED",
        "T+00:23:30 | safety-envelope | fleet.cmd.approved | controller-cmd-0003: truck-a via decline > crusher (by controller)",
        "T+00:23:30 | fleet-sim | fleet.state | truck-a (autonomous) at decline, en route decline > crusher",
        "T+00:27:00 | safety-risk | risk.zone | section-4: yellow, score 0.50",
        "T+00:30:00 | exclusion-zone | zone.lock | section-3 released (re-entry window elapsed)",
        "T+00:39:00 | fleet-sim | fleet.state | truck-a (autonomous) idle at crusher",
        "T+00:42:00 | exclusion-zone | fleet.halt.lifted | halt lifted in section-4 (no seismic event of M1.5 or more for 30 min)",
        "T+00:43:00 | safety-risk | risk.zone | section-4: green, score 0.15",
        ], Lines(log, "T+20:00"));
    }

    [Fact]
    public async Task Nothing_an_agent_publishes_lifts_a_persons_stop_work()
    {
        var log = await Run(With(
            MainSchedule(),
            StopWork("section-1", "T+16:00"),
            ResumeWork("section-1", "T+17:00", source: SafetyRiskAgent.AgentName),
            From("fake-release", Subjects.ZoneLock, "T+17:00", FleetDispatchAgent.AgentName, new ZoneLock("section-1", Locked: false, "agent says open")),
            From("fake-lift", Subjects.FleetHaltLifted, "T+17:00", FleetDispatchAgent.AgentName, new FleetHaltLifted("section-1", "agent says go")),
            Dispatch(1, "T+18:00", "truck-a", MineLayout.Decline, "section-1")));

        var verdict = log.Single(e => e.Subject == Subjects.EnvelopeVerdict && e.Read<EnvelopeVerdict>().CommandId == "controller-cmd-0001").Read<EnvelopeVerdict>();
        Assert.Contains(verdict.Violations, v => v is { Rule: EnvelopeRules.E1, Detail: "section-1 is locked" });
        Assert.DoesNotContain(log, e => e.Source == ExclusionZoneController.ComponentName && e.Subject is Subjects.ZoneLock or Subjects.FleetHaltLifted &&
                                        EventText.Describe(e).StartsWith("section-1", StringComparison.Ordinal) && e.SimTimeMs > SimClock.Parse("T+16:00"));
    }

    // ---- Components --------------------------------------------------------------------------------

    [Fact]
    public void Resume_work_releases_only_the_persons_lock_and_halt_cause()
    {
        var state = ExclusionZoneState.Initial;
        IReadOnlyList<SafetyOutput> Apply(BusEvent evt)
        {
            (state, var outputs) = ExclusionZoneRules.Apply(state, evt);
            return outputs;
        }

        Apply(From("blast", Subjects.BlastFired, "T+00:00", ScenarioCompiler.Source, new BlastFired("section-3")));
        var stop = Apply(StopWork("section-3", "T+01:00"));
        Assert.Equal([Subjects.ZoneLock, Subjects.FleetHalt], stop.Select(o => o.Subject));
        Assert.Empty(Apply(StopWork("section-3", "T+02:00"))); // once

        // The person resumes work while the blast lock still holds: no release, but the halt (only the person's) is lifted.
        var resume = Apply(ResumeWork("section-3", "T+05:00"));
        Assert.Equal([new SafetyOutput(Subjects.FleetHaltLifted, new FleetHaltLifted("section-3", "work resumed by safety-officer"))], resume);
        Assert.True(state.IsLocked("section-3"));
        Assert.Empty(Apply(ResumeWork("section-3", "T+06:00"))); // nothing left to resume
    }

    private static FleetCommand Route(string id, string truck, string proposedBy, params string[] route) => new(id, truck, route, proposedBy, "test");

    private static async Task<List<FleetState>> Feed(FleetSimulator fleet, params BusEvent[] events)
    {
        var states = new List<FleetState>();
        foreach (var evt in events)
        {
            states.AddRange((await fleet.HandleAsync(evt, TestContext.Current.CancellationToken)).Select(e => e.Read<FleetState>()));
        }

        return states;
    }

    private static BusEvent Start(string truck, TruckType type, string node) =>
        From($"start-{truck}", Subjects.FleetState, "T-05:00", ScenarioCompiler.Source, new FleetState(truck, type, node, TruckStatus.Idle, "section-2", []));

    private static BusEvent Approved(string time, FleetCommand command) => From($"ok-{command.Id}", Subjects.FleetCommandApproved, time, "safety-envelope", command);

    [Fact]
    public async Task Autonomy_off_ignores_the_dispatcher_obeys_people_and_autonomy_on_returns_only_its_own_trucks()
    {
        var fleet = new FleetSimulator(watchSafetyLayer: false);
        await Feed(fleet, Start("auto", TruckType.Autonomous, MineLayout.Decline), Start("manned", TruckType.Manned, MineLayout.Decline), Start("given", TruckType.Autonomous, MineLayout.Crusher));

        // "given" is handed to people first (as after an approved "Manual dispatch" recommendation).
        await Feed(fleet, Switch(HumanCommand.AutonomyOff, "T+01:00"));
        Assert.Equal(TruckStatus.ManualDispatch, fleet.Trucks["auto"].Status);
        Assert.Equal(TruckStatus.Idle, fleet.Trucks["manned"].Status); // manned trucks carry on
        await Feed(fleet, From("fd-off", Subjects.KillSwitch(FleetSimulator.Dispatcher), "T+01:30", LiveControl.Source, new ControlCommand(ControlCommand.Kill, FleetSimulator.Dispatcher)));

        await Feed(fleet, Approved("T+02:00", Route("fd-1", "auto", FleetSimulator.Dispatcher, MineLayout.Decline, "section-1")));
        Assert.Equal(TruckStatus.ManualDispatch, fleet.Trucks["auto"].Status); // the dispatcher has no say

        await Feed(fleet, Switch(HumanCommand.AutonomyOn, "T+03:00"));
        Assert.Equal(TruckStatus.ManualDispatch, fleet.Trucks["auto"].Status); // dispatch is killed: people own it now
        await Feed(fleet, Approved("T+04:00", Route("p-1", "auto", FleetCommand.Controller, MineLayout.Decline, "section-1")));
        Assert.Equal(TruckStatus.EnRoute, fleet.Trucks["auto"].Status); // a person's command is executed
    }

    [Fact]
    public async Task Autonomy_on_gives_trucks_back_to_dispatch_but_leaves_fail_safe_and_halted_trucks_stopped()
    {
        var fleet = new FleetSimulator();
        await Feed(fleet, Start("auto", TruckType.Autonomous, MineLayout.Decline), Start("held", TruckType.Autonomous, "section-4"));
        await Feed(fleet, From("halt", Subjects.FleetHalt, "T+00:30", ExclusionZoneController.ComponentName, new FleetHalt("section-4", "test")));

        await Feed(fleet, Switch(HumanCommand.AutonomyOff, "T+01:00"));
        Assert.Equal((TruckStatus.ManualDispatch, TruckStatus.Halted), (fleet.Trucks["auto"].Status, fleet.Trucks["held"].Status));

        // The safety layer goes silent: autonomy off leaves the fail-safe alone, nothing is idle or driving to stop.
        foreach (var minute in new[] { "T+02:00", "T+03:00", "T+04:00" })
        {
            await Feed(fleet, From($"tick-{minute}", Subjects.SimTick, minute, ScenarioCompiler.Source, new SimTick()));
        }

        await Feed(fleet, Switch(HumanCommand.AutonomyOn, "T+05:00"));
        Assert.Equal((TruckStatus.Idle, TruckStatus.Halted), (fleet.Trucks["auto"].Status, fleet.Trucks["held"].Status));

        // A lift from anyone but the exclusion zone controller is ignored.
        await Feed(fleet, From("fake-lift", Subjects.FleetHaltLifted, "T+06:00", FleetDispatchAgent.AgentName, new FleetHaltLifted("section-4", "agent")));
        Assert.Equal(TruckStatus.Halted, fleet.Trucks["held"].Status);
        await Feed(fleet, From("lift", Subjects.FleetHaltLifted, "T+06:00", ExclusionZoneController.ComponentName, new FleetHaltLifted("section-4", "test")));
        Assert.Equal(TruckStatus.Idle, fleet.Trucks["held"].Status);
    }

    [Fact]
    public async Task All_agents_off_silences_every_agent_and_agents_on_keeps_one_switched_off_on_its_own()
    {
        var components = DemoComponents.Create();
        var ct = TestContext.Current.CancellationToken;
        async Task<List<string>> Heartbeats(string time)
        {
            var tick = From($"tick-{time}", Subjects.SimTick, time, ScenarioCompiler.Source, new SimTick());
            var sources = new List<string>();
            foreach (var component in components)
            {
                sources.AddRange((await component.HandleAsync(tick, ct)).Where(e => Subjects.IsHeartbeat(e.Subject)).Select(e => e.Source));
            }

            return sources;
        }

        async Task SendAll(BusEvent evt)
        {
            foreach (var component in components)
            {
                await component.HandleAsync(evt, ct);
            }
        }

        await SendAll(From("kill-m", Subjects.KillSwitch("maintenance"), "T+00:30", LiveControl.Source, new ControlCommand(ControlCommand.Kill, "maintenance")));
        await SendAll(Switch(HumanCommand.AgentsOff, "T+00:40"));
        Assert.Equal([Heartbeat.SafetyLayer], await Heartbeats("T+01:00")); // the safety layer is not an agent

        await SendAll(Switch(HumanCommand.AgentsOn, "T+01:30"));
        Assert.Equal([Heartbeat.SafetyLayer, "safety-risk", "fleet-dispatch", "shift-planning"], await Heartbeats("T+02:00"));

        // An agent's own "agents-on" counts for nothing.
        await SendAll(Switch(HumanCommand.AgentsOff, "T+02:30"));
        await SendAll(Command("T+02:40", HumanCommand.AgentsOn, FleetCommand.Controller, source: SafetyRiskAgent.AgentName));
        Assert.Equal([Heartbeat.SafetyLayer], await Heartbeats("T+03:00"));
    }

    [Fact]
    public void All_agents_off_is_e6_for_every_agent_but_never_for_a_person()
    {
        var state = EnvelopeRules.Apply(EnvelopeState.Initial, Switch(HumanCommand.AgentsOff, "T+01:00")).State;

        Assert.True(state.IsSwitchedOff(FleetDispatchAgent.AgentName));
        Assert.True(state.IsSwitchedOff(SafetyRiskAgent.AgentName));
        Assert.False(state.IsSwitchedOff(FleetCommand.Controller));
        Assert.Equal(
            [new RuleViolation(EnvelopeRules.E6, "all agents are switched off, fleet-dispatch too")],
            EnvelopeRules.Check(state, Route("c", "truck-a", FleetDispatchAgent.AgentName, MineLayout.Decline)));

        state = EnvelopeRules.Apply(state, Command("T+01:30", HumanCommand.AgentsOn, FleetCommand.Controller, source: FleetDispatchAgent.AgentName)).State;
        Assert.True(state.AgentsOff); // not from a person
        state = EnvelopeRules.Apply(state, Switch(HumanCommand.AgentsOn, "T+02:00")).State;
        Assert.False(state.AgentsOff);
    }

    // ---- Presentation ------------------------------------------------------------------------------

    [Fact]
    public void A_persons_command_is_shown_as_a_person_with_the_role_and_its_safety_events_carry_x7()
    {
        var stop = StopWork("section-3", "T+16:00");
        var entry = Bahamut.Presentation.Feed.ToEntry(1, stop);
        Assert.Equal((Provenance.Person, "safety officer", FeedTone.Alert, "Stop work in section-3"), (entry.Provenance, entry.By, entry.Tone, entry.Short));

        var lockEvent = From("l", Subjects.ZoneLock, "T+16:00", ExclusionZoneController.ComponentName, new ZoneLock("section-3", true, "stop-work by safety-officer"));
        var release = From("r", Subjects.ZoneLock, "T+35:00", ExclusionZoneController.ComponentName, new ZoneLock("section-3", false, "work resumed by safety-officer"));
        var halt = From("h", Subjects.FleetHalt, "T+16:00", ExclusionZoneController.ComponentName, new FleetHalt("section-3", "stop-work by safety-officer"));
        Assert.Equal(["X7", "X7", "X7"], new[] { lockEvent, release, halt }.Select(Origins.SafetyRuleOf));
        Assert.Equal("section-3 locked: work stopped by the safety officer", PlainText.Short(lockEvent));
        Assert.Equal("section-3 open again: work resumed by the safety officer", PlainText.Short(release));
        Assert.Equal("section-3 closed to autonomous trucks (work stopped)", PlainText.Short(halt));
        Assert.NotNull(RuleText.Of("X7"));
        Assert.Equal("cannot be checked: all agents are switched off",
            RuleText.Of(new RuleViolation(EnvelopeRules.E4, "all agents are switched off, safety-risk too, so its risk levels cannot be trusted")));
    }

    [Fact]
    public void The_feed_shows_every_agent_switched_off_while_all_agents_are_off()
    {
        var feed = new Bahamut.Presentation.Feed();
        feed.Add(From("kill-m", Subjects.KillSwitch("maintenance"), "T+00:30", LiveControl.Source, new ControlCommand(ControlCommand.Kill, "maintenance")));
        feed.Add(Switch(HumanCommand.AgentsOff, "T+01:00"));
        feed.Add(Switch(HumanCommand.AutonomyOff, "T+01:00"));
        var off = feed.Snapshot;
        Assert.True(off.AgentsOff && off.AutonomyOff);
        Assert.All(off.Agents, a => Assert.True(a.Killed && a.SiteOff));

        feed.Add(Switch(HumanCommand.AgentsOn, "T+02:00"));
        var on = feed.Snapshot;
        Assert.False(on.AgentsOff);
        Assert.Equal(["maintenance"], on.Agents.Where(a => a.Killed).Select(a => a.Name)); // its own switch still holds
        Assert.All(on.Agents, a => Assert.False(a.SiteOff));
    }

    [Fact]
    public void The_map_knows_who_stopped_work_in_a_zone()
    {
        var map = new MineMap();
        map.Add(StopWork("section-3", "T+16:00"));
        Assert.Equal(Inbox.Role, map.Snapshot.Zones.Single(z => z.Zone == "section-3").StoppedBy);

        map.Add(ResumeWork("section-3", "T+35:00", source: SafetyRiskAgent.AgentName)); // not a person
        Assert.Equal(Inbox.Role, map.Snapshot.Zones.Single(z => z.Zone == "section-3").StoppedBy);
        map.Add(ResumeWork("section-3", "T+35:00"));
        Assert.Null(map.Snapshot.Zones.Single(z => z.Zone == "section-3").StoppedBy);
    }
}
