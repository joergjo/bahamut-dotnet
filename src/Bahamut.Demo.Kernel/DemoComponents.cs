using Bahamut.Agents.Core;
using Bahamut.Agents.SafetyRisk;
using Bahamut.Contracts.Messaging;

namespace Bahamut.Demo.Kernel;

/// <summary>
/// The demo's components in their fixed registration order. Safety-layer components go first
/// (from increment 2), so their outputs precede agent outputs at the same simulated time.
/// Rationales default to the template text: no model, fully deterministic.
/// </summary>
public static class DemoComponents
{
    public static IReadOnlyList<IEventComponent> Create(IRationaleProvider? rationale = null)
    {
        rationale ??= new TemplateRationaleProvider();
        return
        [
            new AgentComponent<SafetyRiskState>(new SafetyRiskAgent(), rationale),
        ];
    }
}
