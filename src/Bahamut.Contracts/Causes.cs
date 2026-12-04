using Bahamut.Contracts.Messaging;

namespace Bahamut.Contracts;

/// <summary>
/// What a person's action caused (increment 30a, the incident report): the record links every event that follows from a
/// person's decision, command or dispatch by hand back to it, so an incident report reads the effect from the record instead
/// of inferring it. The kernel and every live host stamp a component's outputs with <see cref="Stamp"/> as they hand them
/// on; components never set a cause themselves, so the rule is the same in both runs.
/// </summary>
public static class Causes
{
    /// <summary>
    /// True for a person's action on the bus: a decision on a recommendation, a command (<see cref="HumanCommand.FromPerson"/>)
    /// or a dispatch by hand (<see cref="FleetCommand.Controller"/>), each from a people's source (<see cref="HumanCommand.PeopleSources"/>).
    /// </summary>
    public static bool IsPersonsAction(BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        if (!HumanCommand.PeopleSources.Contains(evt.Source))
        {
            return false;
        }

        return evt.Subject switch
        {
            Subjects.HumanDecision => true,
            Subjects.HumanCommand => HumanCommand.FromPerson(evt) is not null,
            Subjects.FleetCommandProposed => evt.Read<FleetCommand>().ProposedBy == FleetCommand.Controller,
            _ => false,
        };
    }

    /// <summary>The cause <paramref name="trigger"/> passes on to what it triggers: its own cause, or itself if it is a person's action.</summary>
    public static string? Of(BusEvent trigger)
    {
        ArgumentNullException.ThrowIfNull(trigger);
        return trigger.Cause ?? (IsPersonsAction(trigger) ? trigger.Id : null);
    }

    /// <summary>
    /// <paramref name="output"/>, which <paramref name="component"/> published in answer to <paramref name="trigger"/>, with the
    /// trigger's cause if the output follows from the trigger (<see cref="IEventComponent.Follows"/>).
    /// </summary>
    public static BusEvent Stamp(IEventComponent component, BusEvent trigger, BusEvent output)
    {
        ArgumentNullException.ThrowIfNull(component);
        ArgumentNullException.ThrowIfNull(output);
        return output.Cause is null && Of(trigger) is { } cause && component.Follows(trigger, output) ? output with { Cause = cause } : output;
    }
}
