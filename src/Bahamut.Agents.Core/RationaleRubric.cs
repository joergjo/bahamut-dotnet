using System.Globalization;
using System.Text.RegularExpressions;

namespace Bahamut.Agents.Core;

/// <summary>Words that identify one kind of signal in a rationale, e.g. seismic: seismic, tremor, magnitude.</summary>
public sealed record SignalTerms(string Name, IReadOnlyList<string> Terms);

public sealed record RubricResult(string Check, bool Passed, string Reason);

/// <summary>
/// Deterministic quality rubric for rationale text, checked against the facts the prompt was filled
/// with (<see cref="RationaleRequest.Facts"/>). It runs in CI on reference texts and, opt-in, on live
/// model output. Checks:
/// <list type="bullet">
/// <item><c>length</c>: non-empty, at most <see cref="MaxSentences"/> sentences and <see cref="MaxWords"/> words.</item>
/// <item><c>no-new-facts</c>: every number, simulated time and identifier also appears in the facts.</item>
/// <item><c>no-new-actions</c>: safety actions (evacuate, inspect, ...) only if the facts mention them.</item>
/// <item><c>no-decision-language</c>: no "should", "must" or "I recommend"; a person decides.</item>
/// <item><c>explains-combination</c>: names at least two of the signals in the facts and links them with an interaction cue.</item>
/// </list>
/// </summary>
public static partial class RationaleRubric
{
    public const int MaxSentences = 3;
    public const int MaxWords = 90;

    public const string Length = "length";
    public const string NoNewFacts = "no-new-facts";
    public const string NoNewActions = "no-new-actions";
    public const string NoDecisionLanguage = "no-decision-language";
    public const string ExplainsCombination = "explains-combination";

    public static IReadOnlyList<string> Checks { get; } = [Length, NoNewFacts, NoNewActions, NoDecisionLanguage, ExplainsCombination];

    private static readonly Dictionary<string, int> SpelledNumbers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5, ["six"] = 6, ["seven"] = 7, ["eight"] = 8,
        ["nine"] = 9, ["ten"] = 10, ["eleven"] = 11, ["twelve"] = 12, ["dozen"] = 12, ["twenty"] = 20,
    };

    public static IReadOnlyList<RubricResult> Evaluate(string rationale, string facts, IReadOnlyList<SignalTerms> signals) =>
    [
        CheckLength(rationale),
        CheckNoNewFacts(rationale, facts),
        CheckNoNewActions(rationale, facts),
        CheckNoDecisionLanguage(rationale),
        CheckExplainsCombination(rationale, facts, signals),
    ];

    public static RubricResult CheckLength(string rationale)
    {
        var text = rationale.Trim();
        if (text.Length == 0)
        {
            return new(Length, false, "empty");
        }

        var sentences = SentenceBreak().Split(text).Count(s => s.Trim().Length > 0);
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        var passed = sentences <= MaxSentences && words <= MaxWords;
        return new(Length, passed, Inv($"{sentences} sentence(s), {words} word(s); limit {MaxSentences} and {MaxWords}"));
    }

    public static RubricResult CheckNoNewFacts(string rationale, string facts)
    {
        var unknown = new List<string>();

        var factTimes = SimTime().Matches(facts).Select(m => m.Value).ToHashSet(StringComparer.Ordinal);
        unknown.AddRange(SimTime().Matches(rationale).Select(m => m.Value).Where(t => !factTimes.Contains(t)));

        var factIds = Identifier().Matches(facts).Select(m => m.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        unknown.AddRange(Identifier().Matches(rationale).Select(m => m.Value)
            .Where(id => id.Any(char.IsDigit) && !factIds.Contains(id)));

        var factNumbers = Numbers(Strip(facts)).ToHashSet();
        foreach (Match m in Number().Matches(Strip(rationale)))
        {
            if (!factNumbers.Contains(decimal.Parse(m.Value, CultureInfo.InvariantCulture)))
            {
                unknown.Add(m.Value);
            }
        }

        foreach (Match m in SpelledHeadcount().Matches(rationale))
        {
            if (!factNumbers.Contains(SpelledNumbers[m.Groups[1].Value]))
            {
                unknown.Add(m.Value);
            }
        }

        return unknown.Count == 0
            ? new(NoNewFacts, true, "all numbers, times and identifiers come from the facts")
            : new(NoNewFacts, false, "not in the facts: " + string.Join(", ", unknown.Distinct(StringComparer.Ordinal)));
    }

    public static RubricResult CheckNoNewActions(string rationale, string facts)
    {
        var added = Action().Matches(rationale)
            .Select(m => m.Groups[1].Value.ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .Where(stem => !Action().Matches(facts).Any(f => f.Groups[1].Value.Equals(stem, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        return added.Count == 0
            ? new(NoNewActions, true, "no actions beyond the facts")
            : new(NoNewActions, false, "actions not in the facts: " + string.Join(", ", added));
    }

    public static RubricResult CheckNoDecisionLanguage(string rationale)
    {
        var hits = DecisionLanguage().Matches(rationale).Select(m => m.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return hits.Count == 0
            ? new(NoDecisionLanguage, true, "describes, does not direct")
            : new(NoDecisionLanguage, false, "directive wording: " + string.Join(", ", hits));
    }

    public static RubricResult CheckExplainsCombination(string rationale, string facts, IReadOnlyList<SignalTerms> signals)
    {
        var inFacts = signals.Where(s => Mentions(facts, s)).ToList();
        var inText = inFacts.Where(s => Mentions(rationale, s)).Select(s => s.Name).ToList();
        var required = Math.Min(2, inFacts.Count);
        var cue = InteractionCue().Match(rationale);

        var passed = inText.Count >= required && (required < 2 || cue.Success);
        var reason = $"signals named: [{string.Join(", ", inText)}] of [{string.Join(", ", inFacts.Select(s => s.Name))}]; " +
            (cue.Success ? $"interaction cue '{cue.Value}'" : "no interaction cue");
        return new(ExplainsCombination, passed, reason);
    }

    private static bool Mentions(string text, SignalTerms signal) =>
        signal.Terms.Any(t => Regex.IsMatch(text, $@"\b{Regex.Escape(t)}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));

    /// <summary>Removes times and identifiers so their digits are not read as separate numbers.</summary>
    private static string Strip(string text) => Identifier().Replace(SimTime().Replace(text, " "), " ");

    private static IEnumerable<decimal> Numbers(string text) =>
        Number().Matches(text).Select(m => decimal.Parse(m.Value, CultureInfo.InvariantCulture));

    private static string Inv(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    [GeneratedRegex(@"(?<=[.!?])\s+")]
    private static partial Regex SentenceBreak();

    [GeneratedRegex(@"T[+-]\d{2}:\d{2}(?::\d{2})?")]
    private static partial Regex SimTime();

    [GeneratedRegex(@"\b[A-Za-z]+(?:-[A-Za-z0-9]+)+\b")]
    private static partial Regex Identifier();

    [GeneratedRegex(@"\d+(?:\.\d+)?")]
    private static partial Regex Number();

    [GeneratedRegex(@"\b(two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|dozen|twenty)\s+(?:people|persons|workers|miners|crew members)\b", RegexOptions.IgnoreCase)]
    private static partial Regex SpelledHeadcount();

    [GeneratedRegex(@"\b(evacuat|withdr[ae]w|stop|halt|clos(?=ed\b|ure\b|ing\b)|shut|inspect|barricad|suspend|isolat|rerout|notif)\w*", RegexOptions.IgnoreCase)]
    private static partial Regex Action();

    [GeneratedRegex(@"\b(should|must|ought to|needs? to|ha(?:ve|s) to|I recommend|we recommend|recommend that)\b", RegexOptions.IgnoreCase)]
    private static partial Regex DecisionLanguage();

    [GeneratedRegex(@"\b(together|combin\w*|compound\w*|on top of|adds? to|added to|amplif\w*|reinforc\w*|coincid\w*|at the same time|while|increas\w*|rais(?:e|es|ing)|heighten\w*|worsen\w*|exacerbat\w*|more likely|more dangerous|greater|both|alongside|coupled|because|so that|therefore|means? that|which makes|makes?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex InteractionCue();
}
