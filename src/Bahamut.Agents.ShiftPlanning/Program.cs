using Bahamut.Agents.ShiftPlanning;
using Bahamut.Bus.Nats;
using Bahamut.Contracts.Messaging;
using Bahamut.Llm;

// Shift Planning agent on NATS. LLM settings: appsettings.json, overridable by environment variables
// (e.g. Llm__Model, Llm__Endpoint). "--no-llm" uses template text only.
await AgentHosting.RunAsync(
    new ShiftPlanningAgent(),
    args,
    async ct => await NatsEventBus.ConnectAsync(AgentHosting.NatsUrl, BusPermissions.ShiftPlanning, ct));
