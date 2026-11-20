using System.Text;
using Bahamut.Agents.Core;
using Bahamut.Contracts;

namespace Bahamut.Presentation;

/// <summary>Where an answer to a person's question came from (increment 27).</summary>
public enum AnswerSource
{
    /// <summary>The local model wrote it, and it passed the grounding check (live or from the cache).</summary>
    Model,

    /// <summary>The evidence chain in plain words: no model (<c>--no-llm</c>), or the model failed or timed out.</summary>
    Template,

    /// <summary>The model answered, but its answer did not match the evidence: the template answer instead, nothing cached.</summary>
    NotGrounded,
}

/// <summary>
/// A question about one activity line (increment 27): the line, the evidence it builds on (oldest first) and the request
/// the rationale pipeline answers it with. <see cref="RationaleRequest.Facts"/> is everything the model may use, which the
/// grounding check compares the answer against; the question is not part of it.
/// </summary>
public sealed record AskRequest(string Question, ActivityLine Line, IReadOnlyList<FeedEntry> Evidence, RationaleRequest Rationale);

/// <summary>An answer as the control room shows it: model text or the template, labelled with where it came from (18c's provenance look).</summary>
public sealed record AskAnswer(string Question, string Text, AnswerSource Source, int EvidenceCount, string? Model = null)
{
    public bool IsModelText => Source == AnswerSource.Model;

    public string Label => Source switch
    {
        AnswerSource.Model => $"model text · {Model} · from {Pieces(EvidenceCount)}",
        AnswerSource.NotGrounded => "template · the model's answer did not match the evidence",
        _ => $"template · from {Pieces(EvidenceCount)}",
    };

    private static string Pieces(int count) => count == 1 ? "1 piece of evidence" : $"{count} pieces of evidence";
}

/// <summary>
/// "Ask with the model" (increment 27, <c>docs/storyboard.md</c> Q&amp;A "Where is the AI?"): preset questions per kind of
/// output, and the prompt over an output's evidence chain. Package-free: the web host sends <see cref="AskRequest.Rationale"/>
/// through the cache and the Agent Framework provider; the kernel's cache check derives the preset answers' keys from it.
/// Asking changes nothing: no bus event, no decision.
/// </summary>
public static class Ask
{
    /// <summary>The prompt (<c>Prompts/ask.prompt.txt</c>); its id, <c>ask/v1</c>, is part of every answer's cache key.</summary>
    public static PromptTemplate Prompt { get; } = PromptTemplate.FromEmbeddedResource(typeof(Ask).Assembly, "ask.prompt.txt");

    /// <summary>The longest question the control room's field takes.</summary>
    public const int MaxQuestionLength = 200;

    public const string WhatIsThisBasedOn = "What is this based on?";
    public const string WhyWasThisNeeded = "Why was this needed?";
    public const string WhatIfApproved = "What happens if a person approves?";

    private static readonly string RiskZone = EventText.ShortSubject(Subjects.RiskZone);
    private static readonly string RiskRecommendation = EventText.ShortSubject(Subjects.RiskRecommendation);
    private static readonly string FleetRecommendation = EventText.ShortSubject(Subjects.FleetRecommendation);
    private static readonly string Advice = EventText.ShortSubject(Subjects.FleetAdvice);
    private static readonly string Proposal = EventText.ShortSubject(Subjects.FleetCommandProposed);
    private static readonly string MaintenanceWindow = EventText.ShortSubject(Subjects.MaintenanceWindowProposed);
    private static readonly string Roster = EventText.ShortSubject(Subjects.ShiftRosterProposed);
    private static readonly string Decision = EventText.ShortSubject(Subjects.HumanDecision);

    /// <summary>
    /// Names the grounding check knows even without a digit: the mine's zones and nodes and the agents' names. An answer that
    /// names one the evidence does not is rejected.
    /// </summary>
    public static IReadOnlyCollection<string> KnownNames { get; } =
        [.. MineLayout.Nodes, .. Feed.AgentNames.Select(Origins.AgentDisplayName)];

    /// <summary>The preset questions for a line, two or three per kind of output; empty for lines without (the free question still works).</summary>
    public static IReadOnlyList<string> PresetsFor(ActivityLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var entry = line.Entry;
        return entry.Subject switch
        {
            var s when s == RiskZone => ["Why this level?", WhatIsThisBasedOn],
            var s when s == MaintenanceWindow && IsBooking(line) => line.Verdict is { Tone: FeedTone.Warning }
                ? ["Why was this not booked?", WhatIsThisBasedOn]
                : ["Why did the agent book this?", WhatIsThisBasedOn, "What happens if a person cancels it?"],
            var s when s == RiskRecommendation || s == MaintenanceWindow || s == Roster => [WhyWasThisNeeded, WhatIsThisBasedOn, WhatIfApproved],
            var s when s == FleetRecommendation => ["Why does a person take over?", WhatIsThisBasedOn, WhatIfApproved],
            var s when s == Advice => ["Why this loading point?", WhatIsThisBasedOn],
            var s when s == Proposal => [line.Verdict is { Tone: FeedTone.Warning } ? "Why was this rejected?" : WhyWasThisNeeded, WhatIsThisBasedOn],
            var s when s == Decision => ["What was decided, and why?", WhatIsThisBasedOn],
            _ when entry.Provenance == Provenance.SafetyLayer => ["Why did the safety layer do this?", WhatIsThisBasedOn],
            _ => [],
        };
    }

    /// <summary>
    /// The line is an agent's booking (increment 23): a maintenance window nobody needs to approve. Its verdict line says whether the
    /// envelope booked it.
    /// </summary>
    public static bool IsBooking(ActivityLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Entry.Subject == MaintenanceWindow && !line.Entry.NeedsDecision;
    }

    /// <summary>The question as it keys the cache: trimmed, single spaces, lower case.</summary>
    public static string Normalise(string question)
    {
        ArgumentNullException.ThrowIfNull(question);
        return string.Join(' ', question.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
    }

    /// <summary>
    /// The evidence <paramref name="line"/> builds on: every entry in the chains of its ids (<see cref="FeedFocus.ChainOf"/>),
    /// without the line's own entries, oldest first. Same-time entries are ordered by their text, not by arrival, so a live
    /// run (no cross-process ordering on the bus) asks the same prompt as the kernel.
    /// </summary>
    public static IReadOnlyList<FeedEntry> EvidenceOf(IReadOnlyList<FeedEntry> entries, ActivityLine line)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(line);
        var ids = line.Ids.SelectMany(id => FeedFocus.ChainOf(entries, id)).Except(line.Ids, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        return
        [
            .. entries.Where(e => ids.Contains(e.Id))
                .GroupBy(e => e.Id, StringComparer.Ordinal).Select(g => g.Last())
                .OrderBy(e => e.SimTimeMs).ThenBy(Line, StringComparer.Ordinal),
        ];
    }

    /// <summary>The request for <paramref name="question"/> about <paramref name="line"/>, from the feed's <paramref name="entries"/>.</summary>
    public static AskRequest Build(IReadOnlyList<FeedEntry> entries, ActivityLine line, string question)
    {
        ArgumentNullException.ThrowIfNull(question);
        var evidence = EvidenceOf(entries, line);
        var asked = question.Trim();
        var output = Output(line);
        var rationale = line.Entry.Rationale?.Text ?? SafetyRuleOf(line) ?? "none";
        var effect = EffectOf(line.Entry) ?? (line.Entry.Subject == Decision
            ? "this output is itself a person's decision"
            : "nothing: this output is not for a person to decide");
        var chain = evidence.Count == 0 ? "- none" : string.Join('\n', evidence.Select(e => "- " + Line(e)));

        var prompt = Prompt.Render(
        [
            new("question", asked),
            new("output", output),
            new("rationale", rationale),
            new("effect", effect),
            new("evidence", chain),
        ]);
        var facts = $"output: {output}\nrationale: {rationale}\neffect: {effect}\nevidence:\n{chain}";
        var inputHash = Hashing.Sha256(Normalise(asked) + "\n" + facts);
        return new AskRequest(asked, line, evidence, new RationaleRequest(inputHash, prompt.Text, TemplateAnswer(line, evidence), prompt.PromptVersion, facts));
    }

    /// <summary>The answer without a model: the output and its evidence chain in plain words, the control room's own texts.</summary>
    public static string TemplateAnswer(ActivityLine line, IReadOnlyList<FeedEntry> evidence)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(evidence);
        var text = new StringBuilder(Sentence(Output(line)));
        text.Append(evidence.Count == 0
            ? " It names no evidence."
            : " It builds on: " + string.Join("; ", evidence.Select(Line)) + ".");
        if (EffectOf(line.Entry) is { } effect)
        {
            text.Append(' ').Append(effect);
        }

        return text.ToString();
    }

    /// <summary>
    /// Every preset request the activity column offers for a run's feed <paramref name="entries"/> (all lines, not only the
    /// newest the column shows), in column order. The cache check and the pre-generation derive the answers' keys from it.
    /// </summary>
    public static IReadOnlyList<AskRequest> Presets(IReadOnlyList<FeedEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return [.. ActivityStream.Lines(entries, int.MaxValue).SelectMany(line => PresetsFor(line).Select(q => Build(entries, line, q)))];
    }

    /// <summary>What a person's decision on the entry does, in plain words; null for an output nobody decides on.</summary>
    public static string? EffectOf(FeedEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Subject switch
        {
            var s when s == RiskRecommendation =>
                "If a person approves, every crew in the zone walks to its muster zone; if they reject, it is logged and Safety Risk does not recommend it again for this zone at this level.",
            var s when s == FleetRecommendation =>
                "If a person approves, the truck waits for a person to dispatch it by hand; if they reject, the truck stays where Fleet Dispatch stopped it.",
            var s when s == MaintenanceWindow && !entry.NeedsDecision =>
                "Nobody needs to approve it: the agent books it once the safety layer has checked it. A person can cancel the booking; the fan is then not serviced at the shift change, and Maintenance books nothing more for it.",
            var s when s == MaintenanceWindow => "Approving or rejecting it is only logged: the demo does not schedule maintenance.",
            var s when s == Roster => "Approving or rejecting it is only logged: the crew is not reassigned, and the flags stay on record.",
            _ => null,
        };
    }

    // A lock, halt or release of the safety layer has no rationale and names no evidence on the bus: its explanation is the
    // fixed rule behind it, in plain words, and its own record ("HALT autonomous vehicles in section-4 (seismic event M1.8,
    // threshold M1.5)"), which holds no ids.
    private static string? SafetyRuleOf(ActivityLine line) =>
        line.Entry.Provenance == Provenance.SafetyLayer && line.Verdict is null && line.Entry.Rule is { } rule && RuleText.Of(rule) is { } text
            ? $"a fixed safety-layer rule, no agent and no model: {text}; its record reads \"{line.Entry.Text}\""
            : null;

    // "Safety Risk, T+00:12:00: section-4 is orange: blast, fan and seismic event together"; a world event without its source.
    private static string Line(FeedEntry entry)
    {
        var who = entry.Provenance == Provenance.World ? "" : entry.By + ", ";
        var comment = entry.Comment is { Length: > 0 } c ? $" (comment: \"{c.Trim()}\")" : "";
        return $"{who}{SimClock.Format(entry.SimTimeMs)}: {entry.Plain}{comment}";
    }

    private static string Output(ActivityLine line)
    {
        var entry = line.Entry;
        var comment = entry.Comment is { Length: > 0 } c ? $" (comment: \"{c.Trim()}\")" : "";
        return $"{entry.By}, {SimClock.Format(entry.SimTimeMs)}: {line.Text}{comment}";
    }

    private static string Sentence(string text) => text.EndsWith('.') || text.EndsWith('"') ? text : text + ".";
}
