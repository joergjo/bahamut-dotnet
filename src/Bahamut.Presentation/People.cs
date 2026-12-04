using Bahamut.Agents.Maintenance;
using Bahamut.Contracts;

namespace Bahamut.Presentation;

/// <summary>
/// A person as the control room shows them (increment 22c, <c>docs/storyboard.md</c> "On-screen language", People): one
/// chip with the same text on every card that is about them, and a figure on the map. <paramref name="Name"/> is the plain
/// name ("crew-a's fitter"); the person id is for matching only and never shown.
/// </summary>
/// <param name="Hours">The hours a flag says they would work ("10 h 35 min"), or null if no agent flags them.</param>
/// <param name="FlagText">The flag in words, for a tooltip: "Fitter would work 10 h 35 min (limit 10 h)".</param>
public sealed record PersonChip(string PersonId, string Name, string? Hours = null, string? FlagText = null)
{
    /// <summary>"crew-a's fitter ⚠ 10 h 35 min", or just the name.</summary>
    public string Text => Hours is null ? Name : $"{Name} ⚠ {Hours}";

    /// <summary>The chip as <paramref name="viewer"/> sees it (increment 31): "crew-a's fitter ⚠ over 10 h" for anyone but the safety officer.</summary>
    public string TextFor(StaffMember? viewer) => Hours is null ? Name : $"{Name} ⚠ {WorkerData.Hours(Hours, viewer)}";

    /// <summary>The tooltip as <paramref name="viewer"/> sees it: the flag in words, without the hours for anyone but the safety officer.</summary>
    public string TitleFor(StaffMember? viewer) => FlagText is null ? Name : WorkerData.For(FlagText, viewer);
}

/// <summary>A person drawn as a figure at their crew's badge on the map (increment 22c).</summary>
/// <param name="Index">The figure's place at the badge, for a crew with more than one figure.</param>
/// <param name="Flag">The latest roster's fatigue flag on them, if any: "10 h 35 min".</param>
/// <param name="FlagEventId">The roster that flagged them.</param>
public sealed record PersonFigure(string PersonId, string CrewId, string Qualification, string Name, int Index, string? Flag = null, string? FlagEventId = null);

/// <summary>
/// A dashed agent line from an output's callout to the person it needs (increment 22c): a maintenance window brought
/// forward needs a fitter, from the moment it is revealed until a person decides on it.
/// </summary>
/// <param name="CalloutId">The callout the line starts at (the window's event id).</param>
public sealed record PersonLine(string CalloutId, string WindowId, string PersonId, string Label);

/// <summary>Which people the control room shows as people, and how it names them (increment 22c).</summary>
public static class People
{
    /// <summary>
    /// Only people that matter to the story get a figure: today the fitter, whom maintenance work needs
    /// (<see cref="MaintenanceAgent.QualificationFor"/>). The rest stay part of their crew's count.
    /// </summary>
    public static bool HasFigure(string qualification)
    {
        ArgumentNullException.ThrowIfNull(qualification);
        return qualification == MaintenanceAgent.QualificationFor("fan");
    }

    /// <summary>"crew-a's fitter": the crew and the qualification, never the person id.</summary>
    public static string Name(string crewId, string qualification)
    {
        ArgumentNullException.ThrowIfNull(crewId);
        ArgumentNullException.ThrowIfNull(qualification);
        return $"{crewId}'s {qualification}";
    }

    /// <summary>The chip for a person on a roster, with the hours when the roster flags them.</summary>
    public static PersonChip Chip(string crewId, RosterAssignment member)
    {
        ArgumentNullException.ThrowIfNull(member);
        return member.FatigueViolation
            ? new PersonChip(member.PersonId, Name(crewId, member.Qualification), SimClock.Hours(member.ProjectedHours), PlainText.FatigueFlag(member))
            : new PersonChip(member.PersonId, Name(crewId, member.Qualification));
    }

    /// <summary>The label on the line from a window's callout to the person it needs: "needs this fitter".</summary>
    public static string NeedsLabel(string qualification) => $"needs this {qualification}";

    /// <summary>
    /// The person a maintenance window needs (the same join as <see cref="Inbox"/>'s conflicts, increment 18e): the member with
    /// the required qualification of the crew whose latest roster moved it out of the window's zone; null if there is none.
    /// </summary>
    public static (string CrewId, RosterAssignment Member)? NeededBy(MaintenanceWindow window, IEnumerable<ShiftRosterProposal> rosters)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(rosters);
        return rosters
            .Where(r => r.FromZone == window.Zone)
            .SelectMany(r => r.Members.Where(m => m.Qualification == window.RequiredQualification).Select(m => (r.CrewId, Member: m)))
            .OrderByDescending(p => p.Member.FatigueViolation)
            .Cast<(string, RosterAssignment)?>()
            .FirstOrDefault();
    }
}
