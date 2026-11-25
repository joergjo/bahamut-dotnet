using Bahamut.Contracts;

namespace Bahamut.Tests;

/// <summary>The control room's people as tests sign them in (increment 29).</summary>
internal static class SignedIn
{
    public static StaffMember SafetyOfficer => Staff.ForRole(Staff.SafetyOfficer)!;

    public static StaffMember Controller => Staff.ForRole(Staff.Controller)!;

    public static StaffMember Presenter => Staff.ForRole(Staff.Presenter)!;
}
