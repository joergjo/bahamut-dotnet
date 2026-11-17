using Bahamut.Agents.SafetyRisk;
using Bahamut.Llm;
using Microsoft.Extensions.Configuration;

namespace Bahamut.Tests;

/// <summary>
/// Opt-in: runs the evaluation set against the real model and checks the rubric.
/// Enable with <c>BAHAMUT_LIVE_LLM=1</c>; LLM settings come from <c>Llm__*</c> environment variables
/// (defaults: Ollama, gemma4:26b). No cache is used, so the current prompt is always exercised.
/// </summary>
public class LiveRationaleEvaluationTests
{
    [Fact]
    public async Task Live_model_rationales_meet_the_rubric()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("BAHAMUT_LIVE_LLM") == "1", "Set BAHAMUT_LIVE_LLM=1 to run against the configured model.");

        var options = LlmOptions.FromConfiguration(new ConfigurationBuilder().AddEnvironmentVariables().Build());
        using var chatClient = ChatClientFactory.Create(options);
        var provider = new AgentFrameworkRationaleProvider(chatClient, options.Model, options.Seed);
        var output = TestContext.Current.TestOutputHelper;

        var items = new List<Microsoft.Agents.AI.EvalItem>();
        foreach (var evalCase in RationaleEvaluationSet.Cases())
        {
            var rationale = await provider.GetAsync(evalCase.Request, TestContext.Current.CancellationToken);
            items.Add(RationaleEvaluation.ToEvalItem(evalCase.Request, rationale.Text));

            output?.WriteLine($"## {evalCase.Name} ({rationale.Model}, {rationale.PromptVersion})");
            output?.WriteLine(rationale.Text);
            foreach (var result in Bahamut.Agents.Core.RationaleRubric.Evaluate(rationale.Text, evalCase.Request.Facts, SafetyRiskAgent.RationaleSignals))
            {
                output?.WriteLine($"  [{(result.Passed ? "pass" : "FAIL")}] {result.Check}: {result.Reason}");
            }
        }

        var results = await RationaleEvaluation.CreateEvaluator(SafetyRiskAgent.RationaleSignals)
            .EvaluateAsync(items, "safety-risk-rationale-live", TestContext.Current.CancellationToken);

        Assert.True(results.AllPassed, $"{results.Failed} of {results.Total} live rationales failed the rubric; see test output.");
    }
}
