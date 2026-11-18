using System.Threading.Channels;

namespace Bahamut.Simulator;

/// <summary>
/// The presenter's Enter key. One background thread reads console lines into a channel, so a wait that
/// is cancelled (a gate a person opened first) never swallows the next Enter.
/// </summary>
public sealed class PresenterConsole
{
    private readonly Channel<string> lines = Channel.CreateUnbounded<string>();

    public PresenterConsole(TextReader input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var reader = new Thread(() =>
        {
            while (input.ReadLine() is { } line)
            {
                lines.Writer.TryWrite(line);
            }

            lines.Writer.TryComplete();
        })
        {
            IsBackground = true,
            Name = "presenter-console",
        };
        reader.Start();
    }

    /// <summary>Completes on the next line the presenter enters, or at once when the console has closed.</summary>
    public async Task WaitAsync(CancellationToken cancellationToken)
    {
        try
        {
            await lines.Reader.ReadAsync(cancellationToken);
        }
        catch (ChannelClosedException)
        {
            // End of input (Ctrl+D): nobody can press Enter any more, so do not wait.
        }
    }
}
