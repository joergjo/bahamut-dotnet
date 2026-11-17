using Bahamut.Agents.Core;
using Microsoft.Agents.AI;

namespace Bahamut.Llm;

/// <summary>
/// Runs the deterministic <see cref="RationaleRubric"/> through Agent Framework's local evaluation
/// (<see cref="LocalEvaluator"/>): one check per rubric item, no model calls.
/// </summary>
public static class RationaleEvaluation
{
    /// <summary>Creates an evaluator whose checks read the rationale from <see cref="EvalItem.Response"/> and the facts from <see cref="EvalItem.Context"/>.</summary>
    public static LocalEvaluator CreateEvaluator(IReadOnlyList<SignalTerms> signals)
    {
        ArgumentNullException.ThrowIfNull(signals);
        return new LocalEvaluator(
        [
            .. RationaleRubric.Checks.Select(check => FunctionEvaluator.Create(check, (EvalItem item) =>
            {
                var result = RationaleRubric.Evaluate(item.Response, item.Context ?? "", signals).Single(r => r.Check == check);
                return new EvalCheckResult(result.Passed, result.Reason, check);
            })),
        ]);
    }

    /// <summary>One evaluation item: the rendered prompt as query, the rationale as response, the facts as context.</summary>
    public static EvalItem ToEvalItem(RationaleRequest request, string rationale)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new EvalItem(request.Prompt, rationale) { Context = request.Facts };
    }
}
