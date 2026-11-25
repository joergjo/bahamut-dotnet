using Bahamut.Agents.Maintenance;
using Bahamut.Bus.Nats;
using Bahamut.Contracts.Messaging;
using Bahamut.Llm;

// Maintenance agent on NATS. LLM settings: appsettings.json, overridable by environment variables
// (e.g. Llm__Model, Llm__Endpoint). "--no-llm" uses template text only.
await AgentHosting.RunAsync(
    new MaintenanceAgent(),
    args,
    async ct => await NatsEventBus.ConnectAsync(AgentHosting.NatsUrl, BusPermissions.Maintenance, ct));
