using Bahamut.Bus.Nats;
using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Safety.Envelope;
using Bahamut.Safety.ExclusionZone;

// The deterministic safety layer on the bus. No LLM and no kill-switch of its own (the envelope reads the
// agents' kill switches for E6); configuration: NATS_URL.
var natsUrl = Environment.GetEnvironmentVariable("NATS_URL") ?? "nats://localhost:4222";

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

await using var bus = await NatsEventBus.ConnectAsync(natsUrl, BusPermissions.Safety, cts.Token);
Console.WriteLine($"[{ExclusionZoneController.ComponentName}] listening on {string.Join(", ", ExclusionZoneRules.WorldSubjects)}");
Console.WriteLine($"[{SafetyEnvelope.ComponentName}] checking {Subjects.FleetCommandProposed} (rules E1-E7, E11) and bookings on {Subjects.MaintenanceWindowProposed} (E4, E6, E8-E10); withdraws a booking on {Subjects.MaintenanceWindowWithdrawn} (E8-E10)");
Console.WriteLine($"[{Heartbeat.SafetyLayer}] heartbeat on {Subjects.Heartbeat(Heartbeat.SafetyLayer)} every clock tick");

try
{
    // One subscription per component keeps each one's event order deterministic; each scenario run
    // starts from a fresh component (decision 0009).
    await Task.WhenAll(
        new ComponentHost(() => new ExclusionZoneController(), bus, Console.Out).RunAsync(cts.Token),
        new ComponentHost(() => new SafetyEnvelope(), bus, Console.Out).RunAsync(cts.Token),
        new ComponentHost(new HeartbeatComponent(Heartbeat.SafetyLayer), bus, TextWriter.Null).RunAsync(cts.Token));
}
catch (OperationCanceledException)
{
    // Ctrl+C
}
