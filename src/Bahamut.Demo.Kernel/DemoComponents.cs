using Bahamut.Agents.Core;
using Bahamut.Agents.FleetDispatch;
using Bahamut.Agents.Maintenance;
using Bahamut.Agents.ShiftPlanning;
using Bahamut.Agents.SafetyRisk;
using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Safety.Envelope;
using Bahamut.Safety.ExclusionZone;
using Bahamut.Scenario;

namespace Bahamut.Demo.Kernel;

/// <summary>
/// The demo's components in their fixed registration order: the simulated world (fleet) first, then
/// the safety layer, then agents. So at the same simulated time, world changes come before safety
/// reactions, and safety reactions before agent output.
/// Rationales default to the template text: no model, fully deterministic.
/// </summary>
public static class DemoComponents
{
    public static IReadOnlyList<IEventComponent> Create(IRationaleProvider? rationale = null)
    {
        rationale ??= new TemplateRationaleProvider();
        return
        [
            // Simulated world
            new FleetSimulator(),
            new CrewSimulator(),

            // Deterministic safety layer
            new ExclusionZoneController(),
            new SafetyEnvelope(),
            new HeartbeatComponent(Heartbeat.SafetyLayer),

            // Agents
            new AgentComponent<SafetyRiskState>(new SafetyRiskAgent(), rationale),
            new AgentComponent<FleetDispatchState>(new FleetDispatchAgent(), rationale),
            new AgentComponent<MaintenanceState>(new MaintenanceAgent(), rationale),
            new AgentComponent<ShiftPlanningState>(new ShiftPlanningAgent(), rationale),
        ];
    }
}
