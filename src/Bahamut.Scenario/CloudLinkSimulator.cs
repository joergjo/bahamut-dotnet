using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;

namespace Bahamut.Scenario;

/// <summary>
/// Stub of the mine's cloud sync link. It starts connected, follows the presenter's
/// <c>cloud.disconnect</c> and <c>cloud.reconnect</c> on <c>bahamut.control</c>, and reports every
/// change on <c>cloud.status</c>. It only reports: no agent, safety rule or simulator reads it, so
/// losing the cloud changes nothing on site (act 5).
/// </summary>
public sealed class CloudLinkSimulator : IEventComponent
{
    public const string ComponentName = "cloud-link";

    private int sequence;

    public string Name => ComponentName;

    public bool Connected { get; private set; } = true;

    public Task<IReadOnlyList<BusEvent>> HandleAsync(BusEvent evt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(evt);
        if (evt.Subject != Subjects.Control)
        {
            return Task.FromResult<IReadOnlyList<BusEvent>>([]);
        }

        var connected = evt.Read<ControlCommand>().Action switch
        {
            ControlCommand.CloudDisconnect => false,
            ControlCommand.CloudReconnect => true,
            _ => Connected,
        };

        if (connected == Connected)
        {
            return Task.FromResult<IReadOnlyList<BusEvent>>([]);
        }

        Connected = connected;
        var status = new CloudStatus(connected, connected ? "link restored" : "link lost; site systems run locally");
        return Task.FromResult<IReadOnlyList<BusEvent>>(
            [BusEvent.Create($"{ComponentName}-{++sequence:D4}", Subjects.CloudStatus, evt.SimTimeMs, ComponentName, status)]);
    }
}
