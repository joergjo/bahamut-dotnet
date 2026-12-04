using System.Globalization;
using System.Text.Json;
using Bahamut.Bus.Nats;
using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Presentation;

namespace Bahamut.Demo.Kernel;

/// <summary>
/// <c>--replay</c> on the kernel's command line (increment 30b): reads the latest run from JetStream (as the bus user
/// <see cref="BusPermissions.Replay"/>) or from a JSON Lines file, replays it (<see cref="RunReplay"/>) and prints the result.
/// Exit codes: 0 the kernel reproduces the run, 3 it does not, 1 nothing to replay.
/// </summary>
public static class ReplayCommand
{
    public const int Differs = 3;

    /// <summary>How long reading the record may take before the command gives up.</summary>
    public static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(30);

    /// <param name="file">The run to replay as JSON Lines; null to read the latest run from JetStream.</param>
    /// <param name="save">Where to write the run read from JetStream as JSON Lines, to replay it later; null for nowhere.</param>
    public static async Task<int> RunAsync(string? file, string? save, TextWriter output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        IReadOnlyList<BusEvent> run;
        string from;
        if (file is not null)
        {
            run = RunReplay.LatestRun(ReadLines(await File.ReadAllLinesAsync(file, cancellationToken)));
            from = $"the file {Path.GetFullPath(file)}";
        }
        else
        {
            var url = Environment.GetEnvironmentVariable("NATS_URL") ?? "nats://localhost:4222";
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(ReadTimeout);
            RunRecord record;
            try
            {
                await using var bus = await NatsEventBus.ConnectAsync(url, BusPermissions.Replay, timeout.Token);
                record = await RunRecord.ReadLatestAsync(bus, timeout.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                output.WriteLine($"Could not read the record from {url}: {ex.Message}");
                output.WriteLine("Is NATS running (scripts/demo.sh start), and started with the current deploy/nats/nats.conf?");
                return 1;
            }

            run = record.Events;
            from = record.StartedAt is { } started
                ? $"JetStream at {url}, started {started.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} UTC"
                : $"JetStream at {url}";
        }

        if (run.Count == 0)
        {
            output.WriteLine($"No run to replay in {from}.");
            return 1;
        }

        if (save is not null)
        {
            await File.WriteAllTextAsync(save, EventLog.ToJsonLines(run), cancellationToken);
            output.WriteLine($"Saved the run to {Path.GetFullPath(save)}; replay it later with --replay={save}.");
        }

        var report = await RunReplay.RunAsync(run, cancellationToken);
        Write(report, run.Count, from, output);
        return report.Same ? 0 : Differs;
    }

    /// <summary>Events from JSON Lines (the golden-log format, also what <c>--save</c> writes); blank lines are skipped.</summary>
    public static IReadOnlyList<BusEvent> ReadLines(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return [.. lines.Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => JsonSerializer.Deserialize<BusEvent>(l, BahamutJson.Options)!)];
    }

    public static void Write(ReplayReport report, int recorded, string from, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(output);
        output.WriteLine($"Replay of the latest run from {from}.");
        output.WriteLine($"  {recorded} recorded events; the kernel was fed {report.Inputs.Count} of them (the simulator's events, ticks and people's steps)");
        output.WriteLine($"  and published {report.Compared}, compared with the record. Not compared: heartbeats, the simulator's status, captions,");
        output.WriteLine("  presenter controls, and the rationales' text and model.");
        if (!report.Finished)
        {
            output.WriteLine("  The run had not finished when it was read (its clock was still running): the replay covers what was recorded by then.");
        }

        output.WriteLine();
        output.WriteLine(report.PeoplesSteps.Count == 0 ? "People's steps: none." : "People's steps, replayed as recorded:");
        foreach (var step in report.PeoplesSteps)
        {
            output.WriteLine($"  {step.SimTime,-11} {step.Source,-15} {step.Id,-34} {EventText.Describe(step)}");
        }

        output.WriteLine();
        if (report.Same)
        {
            output.WriteLine($"The kernel reproduces the run: all {report.Compared} outputs match.");
            return;
        }

        output.WriteLine($"The kernel does not reproduce the run: {report.Differences.Count} difference(s).");
        foreach (var difference in report.Differences)
        {
            var evt = difference.Event;
            output.WriteLine($"  {difference.Kind.ToString().ToUpperInvariant(),-9} {evt.SimTime,-11} {evt.Id,-34} {EventText.ShortSubject(evt.Subject),-24} {EventText.Describe(evt)}");
            if (difference.Kind == ReplayDifferenceKind.Different)
            {
                output.WriteLine($"    kernel:   {RunReplay.Comparable(difference.Kernel!)}");
                output.WriteLine($"    recorded: {RunReplay.Comparable(difference.Recorded!)}");
            }
        }
    }
}
