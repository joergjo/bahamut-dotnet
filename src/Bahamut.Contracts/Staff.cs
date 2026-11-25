namespace Bahamut.Contracts;

/// <summary>A person who signs in to the control room, or a scenario's scripted person (increment 29): one role each.</summary>
/// <param name="Id">Stable id, the sign-in's key, e.g. "thandi-mokoena".</param>
/// <param name="Name">The name every decision and command records, e.g. "Thandi Mokoena".</param>
/// <param name="Role">The role, as people's events carry it: <see cref="Staff.SafetyOfficer"/>, <see cref="Staff.Controller"/> or <see cref="Staff.Presenter"/>.</param>
public sealed record StaffMember(string Id, string Name, string Role)
{
    /// <summary>The role in words: "safety officer".</summary>
    public string RoleText => Role.Replace('-', ' ');
}

/// <summary>
/// The demo's people (increment 29, decision 0020). Fictional names, demo values: in production the mine's identity provider
/// signs people in, and their roles come from it.
/// <list type="bullet">
/// <item>The safety officer decides what an agent recommends and gives the zone commands (stop-work, resume-work, evacuate,
/// cancel a booking).</item>
/// <item>The controller dispatches by hand and switches autonomy and all agents off or on.</item>
/// <item>The presenter runs the show (start, continue, speed, reset, an agent's kill switch) and decides nothing for the mine.</item>
/// </list>
/// The scenarios' scripted decisions are the same safety officer's.
/// </summary>
public static class Staff
{
    public const string SafetyOfficer = "safety-officer";
    public const string Controller = "controller";
    public const string Presenter = "presenter";

    /// <summary>The radio baseline's shift boss (increment 22): on the radio only, never signed in.</summary>
    public const string ShiftBoss = "shift-boss";

    /// <summary>The people who can sign in to the control room, in the order the sign-in page lists them.</summary>
    public static IReadOnlyList<StaffMember> ControlRoom { get; } =
    [
        new("thandi-mokoena", "Thandi Mokoena", SafetyOfficer),
        new("pieter-botha", "Pieter Botha", Controller),
        new("lerato-khumalo", "Lerato Khumalo", Presenter),
    ];

    /// <summary>The shift boss on the radio in the radio baseline.</summary>
    public static StaffMember RadioShiftBoss { get; } = new("sipho-ndlovu", "Sipho Ndlovu", ShiftBoss);

    /// <summary>The control room's person with <paramref name="id"/>; null if there is none.</summary>
    public static StaffMember? ById(string? id) => ControlRoom.FirstOrDefault(p => p.Id == id);

    /// <summary>The control room's person in <paramref name="role"/> (the scripted person of a scenario's step); null if none.</summary>
    public static StaffMember? ForRole(string role) => ControlRoom.FirstOrDefault(p => p.Role == role);

    /// <summary>The role that gives a person's command of <paramref name="kind"/>: the zone commands and cancel-booking are the safety officer's, the site-wide switches the controller's.</summary>
    public static string RoleFor(string kind) =>
        HumanCommand.ZoneKinds.Contains(kind) || kind == HumanCommand.CancelBooking ? SafetyOfficer : Controller;

    /// <summary>A name as the screen shows it: "T. Mokoena".</summary>
    public static string Short(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var space = name.IndexOf(' ', StringComparison.Ordinal);
        return space > 0 ? $"{name[0]}. {name[(space + 1)..]}" : name;
    }
}
