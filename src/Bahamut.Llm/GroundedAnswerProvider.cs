using Bahamut.Agents.Core;
using Bahamut.Contracts;
using Microsoft.Agents.AI;

namespace Bahamut.Llm;

/// <summary>
/// Runs the deterministic <see cref="AnswerGrounding"/> checks through Agent Framework's local evaluation
/// (<see cref="LocalEvaluator"/>), one check per item, no model calls (increment 27).
/// </summary>
public static class AnswerEvaluation
{
    /// <summary>An evaluator whose checks read the answer from <see cref="EvalItem.Response"/> and the evidence from <see cref="EvalItem.Context"/>.</summary>
    public static LocalEvaluator CreateEvaluator(IReadOnlyCollection<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return new LocalEvaluator(
        [
            .. AnswerGrounding.Checks.Select(check => FunctionEvaluator.Create(check, (EvalItem item) =>
            {
                var result = AnswerGrounding.Evaluate(item.Response, item.Context ?? "", names).Single(r => r.Check == check);
                return new EvalCheckResult(result.Passed, result.Reason, check);
            })),
        ]);
    }

    /// <summary>One evaluation item: the prompt as query, the answer as response, the evidence as context.</summary>
    public static EvalItem ToEvalItem(RationaleRequest request, string answer)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new EvalItem(request.Prompt, answer) { Context = request.Facts };
    }
}

/// <summary>The model's answer did not pass <see cref="AnswerGrounding"/>: it is neither shown nor cached.</summary>
public sealed class AnswerNotGroundedException(string reason) : Exception($"The model's answer did not match the evidence: {reason}")
{
    public string Reason { get; } = reason;
}

/// <summary>
/// One question's model call for "Ask with the model" (increment 27): the model provider (an
/// <see cref="AgentFrameworkRationaleProvider"/>, stateless, no tools, temperature 0, fixed seed, reasoning off) with a
/// timeout, then the grounding check. Put it behind <see cref="CachedRationaleProvider"/>: a timeout, a model failure or
/// an answer that fails the check throws, so the cache serves the template answer and writes nothing. Create one per
/// question; <see cref="Rejection"/> then says whether the check rejected the answer.
/// </summary>
public sealed class GroundedAnswerProvider(IRationaleProvider model, LocalEvaluator evaluator, IReadOnlyCollection<string> names, TimeSpan timeout) : IRationaleProvider
{
    /// <summary>Why the check rejected the model's answer, or null if it did not (or the model never answered).</summary>
    public string? Rejection { get; private set; }

    public async Task<Rationale> GetAsync(RationaleRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        Rationale answer;
        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            // The person waits for the answer, so it gets a few seconds; past that the template answer is shown. The
            // caller's token stays uncancelled, so the cache treats the timeout as a failure, not as the caller giving up.
            deadline.CancelAfter(timeout);
            answer = await model.GetAsync(request, deadline.Token);
        }

        var results = await evaluator.EvaluateAsync([AnswerEvaluation.ToEvalItem(request, answer.Text)], "ask-grounding", cancellationToken);
        if (!results.AllPassed)
        {
            Rejection = string.Join("; ", AnswerGrounding.Evaluate(answer.Text, request.Facts, names).Where(r => !r.Passed).Select(r => $"{r.Check}: {r.Reason}"));
            throw new AnswerNotGroundedException(Rejection);
        }

        return answer;
    }
}
