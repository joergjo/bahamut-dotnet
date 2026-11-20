using System.Globalization;
using System.Text.RegularExpressions;
using Bahamut.Contracts;

namespace Bahamut.Agents.Core;

/// <summary>
/// Deterministic check of a model's answer to a person's question (increment 27, "Ask with the model"), run before the
/// answer is shown or cached, like the rationale rubric of increment 1b. The answer is checked against the evidence the
/// prompt carried (<see cref="RationaleRequest.Facts"/>), never against the question. Checks:
/// <list type="bullet">
/// <item><c>length</c>: non-empty, at most <see cref="MaxSentences"/> sentences and <see cref="MaxWords"/> words.</item>
/// <item><c>grounded</c>: every number, simulated time and name (zone, node, truck, crew, fan, agent) also appears in the
/// evidence. Times count in either form ("T+12:00", "T+00:12:00"), and their hours and minutes count as numbers.</item>
/// <item><c>does-not-decide</c>: no directive wording ("should", "must", "I recommend") and no imperative such as
/// "Approve the repair."; a person decides.</item>
/// <item><c>plain-language</c>: no codes the control room never shows (increment 18f): rule ids ("E3"), event or
/// recommendation ids ("maint-fan-4b-sim-0006"), TARP ids or scores ("0.90"), even when the evidence has them.</item>
/// </list>
/// </summary>
public static partial class AnswerGrounding
{
    public const int MaxSentences = 4;
    public const int MaxWords = 110;

    public const string Length = "length";
    public const string Grounded = "grounded";
    public const string DoesNotDecide = "does-not-decide";
    public const string PlainLanguage = "plain-language";

    public static IReadOnlyList<string> Checks { get; } = [Length, Grounded, DoesNotDecide, PlainLanguage];

    private static readonly Dictionary<string, int> SpelledNumbers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5, ["six"] = 6, ["seven"] = 7, ["eight"] = 8,
        ["nine"] = 9, ["ten"] = 10, ["eleven"] = 11, ["twelve"] = 12, ["twenty"] = 20, ["thirty"] = 30,
    };

    /// <param name="answer">The model's answer.</param>
    /// <param name="evidence">Everything the prompt gave the model to answer from (not the question).</param>
    /// <param name="names">Names the demo knows (zones, nodes, agent names), so a known name not in the evidence is caught even without a digit.</param>
    public static IReadOnlyList<RubricResult> Evaluate(string answer, string evidence, IReadOnlyCollection<string> names) =>
    [
        CheckLength(answer),
        CheckGrounded(answer, evidence, names),
        CheckDoesNotDecide(answer),
        CheckPlainLanguage(answer),
    ];

    public static bool Passes(string answer, string evidence, IReadOnlyCollection<string> names) =>
        Evaluate(answer, evidence, names).All(r => r.Passed);

    public static RubricResult CheckLength(string answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        var text = answer.Trim();
        if (text.Length == 0)
        {
            return new(Length, false, "empty");
        }

        var sentences = SentenceBreak().Split(text).Count(s => s.Trim().Length > 0);
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        return new(Length, sentences <= MaxSentences && words <= MaxWords,
            Inv($"{sentences} sentence(s), {words} word(s); limit {MaxSentences} and {MaxWords}"));
    }

    public static RubricResult CheckGrounded(string answer, string evidence, IReadOnlyCollection<string> names)
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(names);
        var unknown = new List<string>();

        // Times, in either form.
        var evidenceTimes = SimTime().Matches(evidence).Select(m => SimClock.Parse(m.Value)).ToHashSet();
        unknown.AddRange(SimTime().Matches(answer).Where(m => !evidenceTimes.Contains(SimClock.Parse(m.Value))).Select(m => m.Value));

        // Names: identifiers such as section-4, truck-a, crew-b, fan-4b, and every known name.
        var evidenceIds = Identifier().Matches(evidence).Select(m => m.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        unknown.AddRange(Identifier().Matches(answer).Select(m => m.Value).Where(id => !evidenceIds.Contains(id)));
        unknown.AddRange(names.Where(n => Mentions(answer, n) && !Mentions(evidence, n)));

        // Numbers, outside times and names; a time's hours, minutes and seconds count as numbers of the evidence.
        var evidenceNumbers = Numbers(Strip(evidence))
            .Concat(SimTime().Matches(evidence).SelectMany(m => m.Value[2..].Split(':')).Select(p => decimal.Parse(p, CultureInfo.InvariantCulture)))
            .ToHashSet();
        unknown.AddRange(Number().Matches(Strip(answer)).Select(m => m.Value)
            .Where(n => !evidenceNumbers.Contains(decimal.Parse(n, CultureInfo.InvariantCulture))));
        unknown.AddRange(SpelledCount().Matches(answer).Where(m => !evidenceNumbers.Contains(SpelledNumbers[m.Groups[1].Value])).Select(m => m.Value));

        return unknown.Count == 0
            ? new(Grounded, true, "every number, time and name comes from the evidence")
            : new(Grounded, false, "not in the evidence: " + string.Join(", ", unknown.Distinct(StringComparer.OrdinalIgnoreCase)));
    }

    public static RubricResult CheckDoesNotDecide(string answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        var hits = RationaleRubric.CheckNoDecisionLanguage(answer) is { Passed: false } directive ? [directive.Reason] : new List<string>();
        hits.AddRange(Imperative().Matches(answer).Select(m => m.Value.Trim()));
        hits.AddRange(Advice().Matches(answer).Select(m => m.Value));
        return hits.Count == 0
            ? new(DoesNotDecide, true, "answers, does not direct")
            : new(DoesNotDecide, false, "tells the person what to do: " + string.Join(", ", hits));
    }

    public static RubricResult CheckPlainLanguage(string answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        var codes = Code().Matches(answer).Select(m => m.Value).Distinct(StringComparer.Ordinal).ToList();
        return codes.Count == 0
            ? new(PlainLanguage, true, "no codes, ids or scores")
            : new(PlainLanguage, false, "codes the control room does not show: " + string.Join(", ", codes));
    }

    private static bool Mentions(string text, string name) =>
        Regex.IsMatch(text, $@"(?<![\w-]){Regex.Escape(name)}(?![\w-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Removes times and identifiers so their digits are not read as separate numbers.</summary>
    private static string Strip(string text) => Identifier().Replace(SimTime().Replace(text, " "), " ");

    private static IEnumerable<decimal> Numbers(string text) =>
        Number().Matches(text).Select(m => decimal.Parse(m.Value, CultureInfo.InvariantCulture));

    private static string Inv(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"(?<=[.!?])\s+")]
    private static partial Regex SentenceBreak();

    [GeneratedRegex(@"T[+-]\d{2}:\d{2}(?::\d{2})?")]
    private static partial Regex SimTime();

    /// <summary>The demo's identifiers: a kind of thing, a hyphen and a letter or number (section-4, truck-a, section-5-ramp).</summary>
    [GeneratedRegex(@"\b(?:section|truck|crew|fan|rec|maint|roster)(?:-[a-z0-9]+)+\b", RegexOptions.IgnoreCase)]
    private static partial Regex Identifier();

    [GeneratedRegex(@"\d+(?:\.\d+)?")]
    private static partial Regex Number();

    /// <summary>Rule ids, ids ending in a four-digit sequence, scores, TARP ids (the pattern of the plain-language tests).</summary>
    [GeneratedRegex(@"\b[EX]\d\b|\S*-\d{4}\b|\b\d\.\d\d\b|TARP-\S*")]
    private static partial Regex Code();

    [GeneratedRegex(@"\b(two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|twenty|thirty)\s+(?:people|persons|workers|miners|crew members|minutes|hours|routes|proposals|trucks)\b", RegexOptions.IgnoreCase)]
    private static partial Regex SpelledCount();

    /// <summary>A sentence that starts with an order: "Approve the repair."</summary>
    [GeneratedRegex(@"(?:^|[.!?]\s+)(?:approve|reject|dispatch|evacuate|withdraw|send|stop|resume|switch|keep|do not|don't)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Imperative();

    [GeneratedRegex(@"\b(?:I|we) (?:would|suggest|advise)\b|\byou (?:could|can|may) (?:approve|reject|dispatch)\b|\bit is (?:safe|best|better) to\b", RegexOptions.IgnoreCase)]
    private static partial Regex Advice();
}
