namespace Bahamut.Contracts.Messaging;

/// <summary>
/// Runs an <see cref="IEventComponent"/> against a bus: one subscription on <see cref="Subjects.All"/>,
/// events handled strictly in delivery order, outputs published as they come.
/// <para>With a factory, every new scenario run (<see cref="ScenarioRun.Starts"/>) gets a fresh component, so a
/// host can stay up across runs and still behave like the kernel (decision 0009).</para>
/// </summary>
public sealed class ComponentHost
{
    private readonly Func<IEventComponent> create;
    private readonly IEventBus bus;
    private readonly TextWriter log;
    private IEventComponent component;

    /// <summary>Hosts one component for the host's lifetime; it keeps its state across scenario runs.</summary>
    public ComponentHost(IEventComponent component, IEventBus bus, TextWriter log)
        : this(() => component, bus, log, fresh: false)
    {
    }

    /// <summary>Hosts a component that <paramref name="create"/> builds anew at the start of every scenario run.</summary>
    public ComponentHost(Func<IEventComponent> create, IEventBus bus, TextWriter log)
        : this(create, bus, log, fresh: true)
    {
    }

    private ComponentHost(Func<IEventComponent> create, IEventBus bus, TextWriter log, bool fresh)
    {
        this.create = fresh ? create : () => component!;
        this.bus = bus;
        this.log = log;
        component = create();
    }

    /// <summary>Number of scenario runs that started while this host ran.</summary>
    public int Runs { get; private set; }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await foreach (var evt in bus.SubscribeAsync(Subjects.All, cancellationToken))
        {
            if (ScenarioRun.Starts(evt))
            {
                if (Runs++ > 0)
                {
                    component = create();
                    log.WriteLine($"[{component.Name}] new scenario run: state reset");
                }
            }

            if (evt.Subject == Subjects.SimCaption)
            {
                continue; // for people only; components never see captions (as in the kernel)
            }

            foreach (var answer in await component.HandleAsync(evt, cancellationToken))
            {
                var output = Causes.Stamp(component, evt, answer);
                await bus.PublishAsync(output, cancellationToken);
                log.WriteLine($"[{component.Name}] {output.SimTime} -> {output.Subject} ({output.Id})");
            }
        }
    }
}
