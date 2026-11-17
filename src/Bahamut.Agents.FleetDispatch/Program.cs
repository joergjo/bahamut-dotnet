using Bahamut.Agents.FleetDispatch;
using Bahamut.Bus.Nats;
using Bahamut.Llm;

// Fleet Dispatch agent on NATS. LLM settings: appsettings.json, overridable by environment variables
// (e.g. Llm__Model, Llm__Endpoint). "--no-llm" uses template text only.
await AgentHosting.RunAsync(
    new FleetDispatchAgent(),
    args,
    async ct => await NatsEventBus.ConnectAsync(AgentHosting.NatsUrl, "bahamut-fleet-dispatch", ct));
