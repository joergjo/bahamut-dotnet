using Bahamut.Agents.Core;
using Bahamut.Agents.SafetyRisk;
using Bahamut.Contracts;
using Bahamut.Llm;

namespace Bahamut.Tests;

public class RationaleQualityTests
{
    /// <summary>
    /// Hash of each released prompt text. If the text changes without a new version, this fails:
    /// bump the version in Prompts/safety-risk.prompt.txt and add the new hash here.
    /// </summary>
    private static readonly Dictionary<string, string> PinnedPromptHashes = new()
    {
        ["safety-risk/v2"] = "sha256:f92668838a9d0c29186bdb01b310de3bc39577bb38e957cac0cdfd218de71270",
        ["fleet-dispatch/v1"] = "sha256:1cb48227089a21571d862f0e1dcb606a8591c76282c3b0b9573f4a7480f60225",
        ["fleet-advice/v1"] = "sha256:b2cd5aca813775f96528c9b711e06d78f635963a17742653180d974ff739c5e9",
        ["maintenance/v4"] = "sha256:8dd72129ea8e57a5f112b42662e398a06e1048b194a590846f1c5568efbd9e08",
        ["shift-planning/v1"] = "sha256:7292a6d77a3103666d8e4f981dfd7e8731cf538d0c8bff36f22a22149ead941f",
        ["ask/v1"] = "sha256:3c7ab1feb4ad51207163cf969c7cc1cd8e1e365d6d94dd68b062283b8d60ca63",
    };

    /// <summary>
    /// Reference rationales: gemma4:26b output for prompt safety-risk/v2 (Ollama, temperature 0, seed 42),
    /// recorded from the opt-in live evaluation. They keep the rubric honest in CI without a model.
    /// </summary>
    private static readonly Dictionary<string, string> ReferenceRationales = new()
    {
        [RationaleEvaluationSet.MainScenario] =
            "The combination of a previous blast in section-3 and a subsequent 1.8 magnitude seismic event increases the overall instability of the area. " +
            "These seismic signals are compounded by rising vibrations on ventilation fan fan-4b, which indicates worsening conditions in section-4. " +
            "Together, these interacting signals justify the TARP level orange status for the section.",
        [RationaleEvaluationSet.SeismicOnly] =
            "The seismic event of magnitude 2.6 combined with the presence of 3 people from crew-c in section-2 results in a TARP level orange score of 0.80. " +
            "The occurrence of a seismic event while personnel are present increases the overall risk level for the area. " +
            "These signals together trigger the recommendation to withdraw all 3 people from section-2 and keep re-entry closed until an inspection occurs.",
        [RationaleEvaluationSet.AllSignalsRed] =
            "The combination of a blast in section-3 followed by a magnitude 2.6 seismic event and rising vibrations on ventilation fan fan-4b indicates escalating instability. " +
            "These cumulative signals, occurring while 6 people from crew-a are present, result in section-4 reaching TARP level red.",
    };

    /// <summary>gemma4:26b output for the old inline prompt (v1): lists the signals, explains nothing.</summary>
    private const string ListOnlyRationale =
        "A seismic event of magnitude 1.8 occurred at T+00:12:00 and a blast took place in section-3 at T+00:00:00. " +
        "There is rising vibration on ventilation fan fan-4b. Six people from crew-a are present in section-4.";

    private static RationaleCase Main => RationaleEvaluationSet.Cases().Single(c => c.Name == RationaleEvaluationSet.MainScenario);

    // ---- Prompt templates ------------------------------------------------------------------------

    [Fact]
    public void Safety_risk_prompt_is_a_versioned_template_whose_text_is_pinned()
    {
        var template = SafetyRiskAgent.RationalePrompt;

        Assert.Equal("safety-risk", template.Name);
        Assert.True(
            PinnedPromptHashes.TryGetValue(template.Id, out var pinned),
            $"Prompt version {template.Id} has no pinned hash; add it to {nameof(PinnedPromptHashes)}.");
        Assert.True(
            pinned == Hashing.Sha256(template.Text),
            $"The text of {template.Id} changed. Bump the version in Prompts/safety-risk.prompt.txt and pin the new hash.");
        Assert.Equal(["zone", "level", "tarpId", "score", "signals", "recommendation"], template.Placeholders);
    }

    [Fact]
    public void Ask_prompt_is_a_versioned_template_whose_text_is_pinned()
    {
        var template = Bahamut.Presentation.Ask.Prompt;

        Assert.Equal("ask", template.Name);
        Assert.True(PinnedPromptHashes.TryGetValue(template.Id, out var pinned), $"Prompt version {template.Id} has no pinned hash.");
        Assert.True(
            pinned == Hashing.Sha256(template.Text),
            $"The text of {template.Id} changed (now {Hashing.Sha256(template.Text)}). Bump the version in Prompts/ask.prompt.txt and pin the new hash.");
        Assert.Equal(["question", "output", "rationale", "effect", "evidence"], template.Placeholders);
    }

    [Fact]
    public void Fleet_dispatch_prompt_is_a_versioned_template_whose_text_is_pinned()
    {
        var template = Bahamut.Agents.FleetDispatch.FleetDispatchAgent.RationalePrompt;

        Assert.Equal("fleet-dispatch", template.Name);
        Assert.True(PinnedPromptHashes.TryGetValue(template.Id, out var pinned), $"Prompt version {template.Id} has no pinned hash.");
        Assert.True(
            pinned == Hashing.Sha256(template.Text),
            $"The text of {template.Id} changed. Bump the version in Prompts/fleet-dispatch.prompt.txt and pin the new hash.");
        Assert.Equal(["truck", "node", "trigger", "step", "previous"], template.Placeholders);
    }

    [Fact]
    public void Fleet_advice_prompt_is_a_versioned_template_whose_text_is_pinned()
    {
        var template = Bahamut.Agents.FleetDispatch.FleetDispatchAgent.AdvicePrompt;

        Assert.Equal("fleet-advice", template.Name);
        Assert.True(PinnedPromptHashes.TryGetValue(template.Id, out var pinned), $"Prompt version {template.Id} has no pinned hash.");
        Assert.True(
            pinned == Hashing.Sha256(template.Text),
            $"The text of {template.Id} changed. Bump the version in Prompts/fleet-advice.prompt.txt and pin the new hash.");
        Assert.Equal(["truck", "node", "trigger", "step"], template.Placeholders);
    }

    [Fact]
    public void Maintenance_prompt_is_a_versioned_template_whose_text_is_pinned()
    {
        var template = Bahamut.Agents.Maintenance.MaintenanceAgent.RationalePrompt;

        Assert.Equal("maintenance", template.Name);
        Assert.True(PinnedPromptHashes.TryGetValue(template.Id, out var pinned), $"Prompt version {template.Id} has no pinned hash.");
        Assert.True(
            pinned == Hashing.Sha256(template.Text),
            $"The text of {template.Id} changed (now {Hashing.Sha256(template.Text)}). Bump the version in Prompts/maintenance.prompt.txt and pin the new hash.");
        Assert.Equal(["fan", "zone", "window", "qualification", "situation", "decision"], template.Placeholders);
    }

    [Fact]
    public void Shift_planning_prompt_is_a_versioned_template_whose_text_is_pinned()
    {
        var template = Bahamut.Agents.ShiftPlanning.ShiftPlanningAgent.RationalePrompt;

        Assert.Equal("shift-planning", template.Name);
        Assert.True(PinnedPromptHashes.TryGetValue(template.Id, out var pinned), $"Prompt version {template.Id} has no pinned hash.");
        Assert.True(
            pinned == Hashing.Sha256(template.Text),
            $"The text of {template.Id} changed. Bump the version in Prompts/shift-planning.prompt.txt and pin the new hash.");
        Assert.Equal(["crew", "to", "from", "until", "violations"], template.Placeholders);
    }

    [Fact]
    public void Template_parsing_reads_the_header_and_ignores_comments()
    {
        var template = PromptTemplate.Parse("# note\r\nname: demo\r\nversion: 3\r\n---\r\nHello {{who}}.\r\n");

        Assert.Equal(new PromptTemplate("demo", 3, "Hello {{who}}."), template);
        Assert.Equal("demo/v3", template.Id);
        Assert.Throws<FormatException>(() => PromptTemplate.Parse("name: demo\nversion: 1\nno separator"));
        Assert.Throws<FormatException>(() => PromptTemplate.Parse("version: 1\n---\ntext"));
        Assert.Throws<FormatException>(() => PromptTemplate.Parse("name: demo\nversion: zero\n---\ntext"));
    }

    [Fact]
    public void Rendering_requires_exactly_the_placeholders_of_the_template()
    {
        var template = new PromptTemplate("demo", 1, "{{zone}} is {{level}}.");

        var rendered = template.Render([new("zone", "section-4"), new("level", "orange")]);

        Assert.Equal(new RenderedPrompt("section-4 is orange.", "demo/v1", "zone: section-4\nlevel: orange"), rendered);
        Assert.Throws<ArgumentException>(() => template.Render([new("zone", "section-4")]));
        Assert.Throws<ArgumentException>(() => template.Render([new("zone", "section-4"), new("level", "orange"), new("extra", "x")]));
    }

    // ---- Evaluation set --------------------------------------------------------------------------

    [Fact]
    public void Evaluation_set_holds_the_main_scenario_and_two_variants_with_the_current_prompt()
    {
        var cases = RationaleEvaluationSet.Cases();

        Assert.Equal(
            [
                (RationaleEvaluationSet.MainScenario, "section-4", TarpLevel.Orange),
                (RationaleEvaluationSet.SeismicOnly, "section-2", TarpLevel.Orange),
                (RationaleEvaluationSet.AllSignalsRed, "section-4", TarpLevel.Red),
            ],
            cases.Select(c => (c.Name, c.Recommendation.Zone, c.Recommendation.Tarp.Level)));
        Assert.All(cases, c =>
        {
            Assert.Equal(SafetyRiskAgent.RationalePrompt.Id, c.Request.PromptVersion);
            Assert.DoesNotContain("{{", c.Request.Prompt, StringComparison.Ordinal);
            Assert.Contains("recommendation: " + c.Recommendation.Recommendation, c.Request.Facts, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Reference_rationales_pass_the_rubric_in_agent_framework_local_evaluation()
    {
        var items = RationaleEvaluationSet.Cases()
            .Select(c => RationaleEvaluation.ToEvalItem(c.Request, ReferenceRationales[c.Name]))
            .ToList();

        var results = await RationaleEvaluation.CreateEvaluator(SafetyRiskAgent.RationaleSignals)
            .EvaluateAsync(items, "safety-risk-rationale-reference", TestContext.Current.CancellationToken);

        Assert.Equal(3, results.Total);
        Assert.True(results.AllPassed, Describe(RationaleEvaluationSet.Cases()));
    }

    [Fact]
    public async Task Local_evaluation_rejects_a_rationale_that_only_lists_the_signals()
    {
        var results = await RationaleEvaluation.CreateEvaluator(SafetyRiskAgent.RationaleSignals)
            .EvaluateAsync([RationaleEvaluation.ToEvalItem(Main.Request, ListOnlyRationale)], "list-only", TestContext.Current.CancellationToken);

        Assert.False(results.AllPassed);
    }

    // ---- Rubric checks ---------------------------------------------------------------------------

    [Fact]
    public void A_rationale_that_only_lists_the_signals_fails_only_the_combination_check()
    {
        var failed = Failed(ListOnlyRationale, Main);

        Assert.Equal([RationaleRubric.ExplainsCombination], failed);
    }

    [Theory]
    [InlineData("Together the blast and the M2.1 seismic event raise the risk for the crew.", "2.1")]
    [InlineData("Together the blast and the seismic event raise the risk for the 8 people present.", "8")]
    [InlineData("Together the blast and the seismic event raise the risk for the seven people present.", "seven people")]
    [InlineData("Together the blast in section-5 and the seismic event raise the risk for the crew.", "section-5")]
    [InlineData("Together the blast and the seismic event at T+00:14:00 raise the risk for the crew.", "T+00:14:00")]
    public void Numbers_times_and_identifiers_not_in_the_facts_fail(string rationale, string invented)
    {
        var result = RationaleRubric.CheckNoNewFacts(rationale, Main.Request.Facts);

        Assert.False(result.Passed);
        Assert.Contains(invented, result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Facts_from_the_prompt_may_be_repeated_in_any_numeric_form()
    {
        const string rationale =
            "Six people from crew-a in section-4 are exposed because the 1.8 magnitude event at T+00:12:00 followed the blast in section-3, giving a score of 0.9.";

        Assert.True(RationaleRubric.CheckNoNewFacts(rationale, Main.Request.Facts).Passed);
    }

    [Theory]
    [InlineData("Together the blast and the seismic event mean section-4 needs to be evacuated.", RationaleRubric.NoNewActions)]
    [InlineData("Together the blast and the seismic event raise the risk; the area should be barricaded.", RationaleRubric.NoNewActions)]
    [InlineData("Together the blast and the seismic event raise the risk, so the crew must leave.", RationaleRubric.NoDecisionLanguage)]
    [InlineData("I recommend that the crew leaves because the blast and seismic event together raise the risk.", RationaleRubric.NoDecisionLanguage)]
    public void Added_actions_and_directive_wording_fail(string rationale, string check)
    {
        Assert.Contains(check, Failed(rationale, Main));
    }

    [Fact]
    public void Actions_already_in_the_recommendation_may_be_explained()
    {
        const string rationale = "The blast and the seismic event together explain why the crew is withdrawn and re-entry stays closed until the area is inspected.";

        Assert.Empty(Failed(rationale, Main));
    }

    [Theory]
    [InlineData("")]
    [InlineData("The blast raised the risk. The seismic event raised it further. The fan vibrates. People are present.")]
    public void Empty_or_overlong_rationales_fail_the_length_check(string rationale)
    {
        Assert.False(RationaleRubric.CheckLength(rationale).Passed);
    }

    [Fact]
    public void Decimal_points_and_times_do_not_split_sentences()
    {
        var result = RationaleRubric.CheckLength("The M1.8 event at T+00:12:00 followed the blast. Together they raise the risk.");

        Assert.True(result.Passed);
        Assert.StartsWith("2 sentence(s)", result.Reason, StringComparison.Ordinal);
    }

    // ---- Cache and fallback ----------------------------------------------------------------------

    [Fact]
    public async Task Changing_the_prompt_version_invalidates_cached_rationales()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bahamut-prompt-cache-" + Guid.NewGuid().ToString("N"));
        try
        {
            var model = new CountingRationaleProvider();
            var cache = new CachedRationaleProvider(dir, "gemma4:26b", model, new TemplateRationaleProvider());
            var v2 = Main.Request;
            var v3 = v2 with { PromptVersion = "safety-risk/v3" };

            var first = await cache.GetAsync(v2, TestContext.Current.CancellationToken);
            var again = await cache.GetAsync(v2, TestContext.Current.CancellationToken);
            var afterBump = await cache.GetAsync(v3, TestContext.Current.CancellationToken);

            Assert.Equal(first, again);
            Assert.Equal(2, model.Calls);
            Assert.Equal("text for safety-risk/v2", first.Text);
            Assert.Equal("text for safety-risk/v3", afterBump.Text);
            Assert.NotEqual(cache.CacheFile(v2), cache.CacheFile(v3));
            Assert.Contains("safety-risk_v2", Path.GetFileName(cache.CacheFile(v2)), StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Without_a_model_the_template_text_is_used_and_tagged_with_the_prompt_version()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bahamut-prompt-cache-" + Guid.NewGuid().ToString("N"));
        var request = Main.Request;
        var cache = new CachedRationaleProvider(dir, "gemma4:26b", new UnavailableModel(), new TemplateRationaleProvider());

        var rationale = await cache.GetAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal("template", rationale.Model);
        Assert.Equal("safety-risk/v2", rationale.PromptVersion);
        Assert.Equal(request.FallbackText, rationale.Text);
        Assert.Contains("section-4", rationale.Text, StringComparison.OrdinalIgnoreCase);
        Assert.False(Directory.Exists(dir));
    }

    private static List<string> Failed(string rationale, RationaleCase evalCase) =>
        RationaleRubric.Evaluate(rationale, evalCase.Request.Facts, SafetyRiskAgent.RationaleSignals)
            .Where(r => !r.Passed)
            .Select(r => r.Check)
            .ToList();

    private static string Describe(IEnumerable<RationaleCase> cases) =>
        string.Join('\n', cases.SelectMany(c =>
            RationaleRubric.Evaluate(ReferenceRationales[c.Name], c.Request.Facts, SafetyRiskAgent.RationaleSignals)
                .Where(r => !r.Passed)
                .Select(r => $"{c.Name}: {r.Check} - {r.Reason}")));

    private sealed class UnavailableModel : IRationaleProvider
    {
        public Task<Rationale> GetAsync(RationaleRequest request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("connection refused");
    }

    private sealed class CountingRationaleProvider : IRationaleProvider
    {
        public int Calls { get; private set; }

        public Task<Rationale> GetAsync(RationaleRequest request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new Rationale($"text for {request.PromptVersion}", "gemma4:26b", Hashing.Sha256(request.Prompt), request.PromptVersion));
        }
    }
}
