using System.Security.Claims;
using Bahamut.Contracts;
using Bahamut.Presentation;
using Bahamut.Scenario;
using Bahamut.Web;

namespace Bahamut.Tests;

/// <summary>
/// Increment 29, accountability: the control room's people, one role each; every decision and command records the person.
/// </summary>
public class AccountabilityTests
{
    [Fact]
    public void The_control_room_has_one_person_per_role_and_the_roles_split_the_commands()
    {
        Assert.Equal([Staff.SafetyOfficer, Staff.Controller, Staff.Presenter], Staff.ControlRoom.Select(p => p.Role));
        Assert.Equal(Staff.ControlRoom.Count, Staff.ControlRoom.Select(p => p.Id).Distinct().Count());
        Assert.Equal(Inbox.Role, Staff.SafetyOfficer);

        Assert.All([HumanCommand.StopWork, HumanCommand.ResumeWork, HumanCommand.Evacuate, HumanCommand.CancelBooking], k => Assert.Equal(Staff.SafetyOfficer, Staff.RoleFor(k)));
        Assert.All([HumanCommand.AutonomyOff, HumanCommand.AutonomyOn, HumanCommand.AgentsOff, HumanCommand.AgentsOn], k => Assert.Equal(Staff.Controller, Staff.RoleFor(k)));
        Assert.DoesNotContain(HumanCommand.Kinds, k => Staff.RoleFor(k) == Staff.Presenter);
    }

    [Fact]
    public void The_sign_in_cookie_stands_for_a_person_on_the_staff_list_only()
    {
        static ClaimsPrincipal User(string id, bool authenticated = true) =>
            new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id)], authenticated ? "cookie" : null));

        Assert.Equal(SignedIn.Controller, User("pieter-botha").Person());
        Assert.Null(User("pieter-botha", authenticated: false).Person());
        Assert.Null(User("somebody-else").Person());
    }

    [Fact]
    public void A_person_reads_by_name_and_role_and_an_event_without_one_by_role()
    {
        Assert.Equal("T. Mokoena", Staff.Short("Thandi Mokoena"));
        Assert.Equal("T. Mokoena, safety officer", Origins.PersonLabel("Thandi Mokoena", Staff.SafetyOfficer));
        Assert.Equal("controller", Origins.PersonLabel(null, Staff.Controller));

        var command = BusEvent.Create("presenter-panel-0001", Subjects.HumanCommand, 0, LiveControl.Source,
            new HumanCommand(HumanCommand.AutonomyOff, Staff.Controller, Person: "Pieter Botha"));
        Assert.Equal("P. Botha, controller", Feed.ToEntry(1, command).By);
        Assert.Equal("controller (Pieter Botha) AUTONOMY-OFF", EventText.Describe(command));

        // Before increment 29 an event had no person; it still reads, and the field stays out of the JSON when empty.
        Assert.DoesNotContain("person", System.Text.Json.JsonSerializer.Serialize(new HumanDecision("rec-1", DecisionOutcome.Approved, Staff.SafetyOfficer), BahamutJson.Options), StringComparison.Ordinal);
    }

    [Fact]
    public void Both_scripts_name_the_safety_officer_on_every_scripted_decision()
    {
        foreach (var name in BuiltInScenarios.Names)
        {
            var decisions = ScenarioCompiler.Compile(BuiltInScenarios.ByName(name)).Where(i => i.Event?.Subject == Subjects.HumanDecision).ToList();
            Assert.NotEmpty(decisions);
            Assert.All(decisions, d => Assert.Equal("Thandi Mokoena", d.Event!.Read<HumanDecision>().Person));
        }
    }
}
