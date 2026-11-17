using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Bahamut.Contracts;
using Bahamut.Presentation;

namespace Bahamut.Demo.Kernel;

/// <summary>Renders a kernel run as JSON Lines (golden log) or as a table for the console (texts from <see cref="EventText"/>).</summary>
public static class EventLog
{
    private static readonly JsonSerializerOptions LineOptions = new(BahamutJson.Options)
    {
        // Readable log lines ("T+00:12:00" instead of "T+00:12:00"); the file is never embedded in HTML.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>One JSON object per event, "\n"-terminated, in processing order.</summary>
    public static string ToJsonLines(IEnumerable<BusEvent> events)
    {
        var text = new StringBuilder();
        foreach (var evt in events)
        {
            text.Append(JsonSerializer.Serialize(evt, LineOptions)).Append('\n');
        }

        return text.ToString();
    }

    public static string ToTable(IEnumerable<BusEvent> events)
    {
        var rows = events.Select(e => (Time: e.SimTime, e.Source, Subject: EventText.ShortSubject(e.Subject), Details: EventText.Describe(e), Rationale: EventText.RationaleOf(e))).ToList();
        var sourceWidth = Math.Max("Source".Length, rows.Count == 0 ? 0 : rows.Max(r => r.Source.Length));
        var subjectWidth = Math.Max("Subject".Length, rows.Count == 0 ? 0 : rows.Max(r => r.Subject.Length));

        var text = new StringBuilder();
        void Line(string time, string source, string subject, string details) =>
            text.Append(string.Create(CultureInfo.InvariantCulture, $"{time,-11} | {source.PadRight(sourceWidth)} | {subject.PadRight(subjectWidth)} | {details}").TrimEnd()).Append('\n');

        Line("Sim time", "Source", "Subject", "Details");
        Line(new string('-', 11), new string('-', sourceWidth), new string('-', subjectWidth), new string('-', 7));
        foreach (var row in rows)
        {
            Line(row.Time, row.Source, row.Subject, row.Details);
            if (row.Rationale is { } rationale)
            {
                Line("", "", "", $"  rationale ({rationale.Model}, {rationale.PromptVersion}): {rationale.Text}");
            }
        }

        return text.ToString();
    }
}
