using Bahamut.Agents.Core;
using Bahamut.Agents.FleetDispatch;
using Bahamut.Agents.Maintenance;
using Bahamut.Agents.SafetyRisk;
using Bahamut.Agents.ShiftPlanning;
using Bahamut.Contracts;
using Bahamut.Safety.ExclusionZone;

namespace Bahamut.Presentation;

/// <summary>
/// Who produced something on screen (increment 18c, <c>docs/ux-plan.md</c> "Agent provenance"). The control room
/// draws each origin the same way on the map, in the activity column and on inbox items.
/// </summary>
public enum Provenance
{
    /// <summary>An agent's output: its deterministic decision (the rationale text is the model's, see <see cref="ModelText"/>).</summary>
    Agent,

    /// <summary>The deterministic safety layer: exclusion zone controller and safety envelope, with a rule id.</summary>
    SafetyLayer,

    /// <summary>A person: inbox decisions, dispatch by hand, the presenter's commands and kill switches.</summary>
    Person,

    /// <summary>The simulated world and its sensors: blasts, readings, positions, the simulator's status.</summary>
    World,
}

/// <summary>Derives an entry's <see cref="Provenance"/>, its label and the safety rule behind it.</summary>
public static class Origins
{
    /// <summary>The role shown for the presenter's commands (kill switches, simulator control).</summary>
    public const string Presenter = "presenter";

    private static readonly string SimStatusSubject = EventText.ShortSubject(Subjects.SimStatus);
    private static readonly string SimCaptionSubject = EventText.ShortSubject(Subjects.SimCaption);

    private static readonly Dictionary<string, string> AgentDisplayNames = new(StringComparer.Ordinal)
    {
        [SafetyRiskAgent.AgentName] = "Safety Risk",
        [FleetDispatchAgent.AgentName] = "Fleet Dispatch",
        [MaintenanceAgent.AgentName] = "Maintenance",
        [ShiftPlanningAgent.AgentName] = "Shift Planning",
    };

    /// <summary>
    /// The provenance of a feed category. Control is split by subject: kill switches and simulator commands come from
    /// the presenter (a person), the simulator's own status and the script's captions belong to the world.
    /// </summary>
    public static Provenance Of(FeedCategory category, string subject)
    {
        ArgumentNullException.ThrowIfNull(subject);
        return category switch
        {
            FeedCategory.Agent => Provenance.Agent,
            FeedCategory.Safety => Provenance.SafetyLayer,
            FeedCategory.Decision => Provenance.Person,
            FeedCategory.Control => subject == SimStatusSubject || subject == SimCaptionSubject ? Provenance.World : Provenance.Person,
            _ => Provenance.World,
        };
    }

    /// <summary>"Fleet Dispatch" for <c>fleet-dispatch</c>; any other name unchanged.</summary>
    public static string AgentDisplayName(string agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        return AgentDisplayNames.GetValueOrDefault(agent, agent);
    }

    /// <summary>
    /// The label next to the provenance mark: the agent's name, "Safety layer", the person by name and role ("T. Mokoena, safety
    /// officer", increment 29; the role alone for an event without a person), "survey" for a survey report (increment 18g), or the
    /// source for the rest of the world.
    /// </summary>
    public static string LabelOf(BusEvent evt, Provenance provenance)
    {
        ArgumentNullException.ThrowIfNull(evt);
        return provenance switch
        {
            Provenance.Agent => AgentDisplayName(evt.Source),
            Provenance.SafetyLayer => "Safety layer",
            Provenance.Person => evt.Subject switch
            {
                Subjects.HumanDecision when evt.Read<HumanDecision>() is var d => PersonLabel(d.Person, d.Role),
                Subjects.HumanCommand when evt.Read<HumanCommand>() is var c => PersonLabel(c.Person, c.Role),
                Subjects.FleetCommandProposed => FleetCommand.Controller,
                _ => Presenter,
            },
            _ when evt.Subject == Subjects.SurveyReport => Survey,
            _ => evt.Source,
        };
    }

    /// <summary>A person's label: "T. Mokoena, safety officer", or "safety officer" without a name.</summary>
    public static string PersonLabel(string? person, string role)
    {
        ArgumentNullException.ThrowIfNull(role);
        var roleText = role.Replace('-', ' ');
        return person is { Length: > 0 } name ? $"{Staff.Short(name)}, {roleText}" : roleText;
    }

    /// <summary>The label of a survey report (increment 18g).</summary>
    public const string Survey = "survey";

    /// <summary>
    /// The safety rule behind a safety-layer event: X1 blast lock and its release, X2 seismic halt, X4 gas lock, halt
    /// and release, X5 lifting a halt, X6 people next to an autonomous truck (also ahead of it, or close to it by a proximity alert), X7 a person's stop-work lock, halt and release, and the envelope's broken rules ("E3") or "E1–E6" for an approval. Null for any
    /// other event. Locks and halts carry no rule id on the bus, so it is read from their reasons (pinned against
    /// both golden logs).
    /// </summary>
    public static string? SafetyRuleOf(BusEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);
        return evt.Subject switch
        {
            Subjects.ZoneLock when evt.Read<ZoneLock>() is var l => l.Reason switch
            {
                ExclusionZoneRules.BlastReentry or ExclusionZoneRules.ReentryWindowElapsed => "X1",
                var r when ByPerson(r) => "X7",
                _ => "X4",
            },
            Subjects.FleetHalt => evt.Read<FleetHalt>().Reason switch
            {
                var r when ByPerson(r) => "X7",
                var r when r.StartsWith("seismic", StringComparison.Ordinal) => "X2",
                var r when r.StartsWith(ExclusionZoneRules.PeopleAndTruck, StringComparison.Ordinal) => "X6",
                var r when ExclusionZoneRules.ZoneAhead(r) is not null => "X6",
                var r when ExclusionZoneRules.IsProximity(r) => "X6",
                _ => "X4",
            },
            Subjects.FleetHaltLifted => "X5",
            Subjects.EnvelopeVerdict when evt.Read<EnvelopeVerdict>() is var v => v.Approved
                ? "E1–E6"
                : string.Join(' ', v.Violations.Select(x => x.Rule).Distinct(StringComparer.Ordinal)),
            Subjects.FleetCommandApproved => "E1–E6",
            Subjects.MaintenanceVerdict when evt.Read<MaintenanceVerdict>() is var v => v.Approved
                ? RuleText.BookingChecks
                : string.Join(' ', v.Violations.Select(x => x.Rule).Distinct(StringComparer.Ordinal)),
            Subjects.MaintenanceWindowBooked => RuleText.BookingChecks,
            Subjects.MaintenanceWindowWithdrawn => string.Join(' ', evt.Read<MaintenanceWithdrawal>().Violations.Select(x => x.Rule).Distinct(StringComparer.Ordinal)),
            _ => null,
        };
    }

    /// <summary>A lock's, halt's or release's reason that names a person's stop-work or resume-work (rule X7).</summary>
    public static bool ByPerson(string reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        return reason.StartsWith(ExclusionZoneRules.StopWorkBy, StringComparison.Ordinal) || reason.StartsWith(ExclusionZoneRules.WorkResumedBy, StringComparison.Ordinal);
    }
}

/// <summary>
/// How a rationale is labelled: text a model wrote ("written by gemma4:26b · prompt safety-risk/v2"), or the agent's
/// template text when no model was available. The recommendation itself is always the agent's deterministic decision.
/// </summary>
public static class ModelText
{
    /// <summary>No model wrote this text: it is the agent's deterministic template.</summary>
    public static bool IsTemplate(Rationale rationale)
    {
        ArgumentNullException.ThrowIfNull(rationale);
        return rationale.Model == TemplateRationaleProvider.ModelName;
    }

    /// <summary>The label under the text.</summary>
    public static string Label(Rationale rationale)
    {
        ArgumentNullException.ThrowIfNull(rationale);
        var prompt = rationale.PromptVersion is { } version ? $"prompt {version}" : "unversioned prompt";
        return IsTemplate(rationale) ? $"template text, no model · {prompt}" : $"written by {rationale.Model} · {prompt}";
    }
}
