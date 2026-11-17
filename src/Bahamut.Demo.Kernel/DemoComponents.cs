using Bahamut.Agents.Core;
using Bahamut.Agents.SafetyRisk;
using Bahamut.Contracts.Messaging;
using Bahamut.Safety.ExclusionZone;

namespace Bahamut.Demo.Kernel;

/// <summary>
/// The demo's components in their fixed registration order. Safety-layer components go first,
/// so their outputs precede agent outputs at the same simulated time.
/// Rationales default to the template text: no model, fully deterministic.
/// </summary>
public static class DemoComponents
{
    public static IReadOnlyList<IEventComponent> Create(IRationaleProvider? rationale = null)
    {
        rationale ??= new TemplateRationaleProvider();
        return
        [
            // Deterministic safety layer
            new ExclusionZoneController(),

            // Agents
            new AgentComponent<SafetyRiskState>(new SafetyRiskAgent(), rationale),
        ];
    }
}
