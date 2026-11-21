using System.Text.Json;
using System.Text.RegularExpressions;
using Bahamut.Agents.Core;
using Bahamut.Contracts;
using Bahamut.Contracts.Messaging;
using Bahamut.Demo.Kernel;
using Bahamut.Presentation;
using Bahamut.Scenario;
using Bahamut.Web;
using Microsoft.Extensions.Logging.Abstractions;

namespace Bahamut.Tests;

/// <summary>
/// Increment 27, "Ask with the model" (<c>docs/storyboard.md</c> Q&amp;A "Where is the AI?"): preset questions, a prompt over
/// one output's evidence chain only, the grounding check, the template answer on any failure, preset keys for the cache
/// check, and that asking changes nothing.
/// </summary>
public partial class AskTests
{
    private const string Seismic = "seismic-after-blast";
    private const string Methane = "methane-section-2";

    private static IReadOnlyList<BusEvent> Load(string scenario) =>
        [.. File.ReadAllLines(Path.Combine(TestPaths.RepositoryRoot(), "tests", "golden", $"{scenario}.jsonl"))
            .Where(l => l.Length > 0)
            .Select(l => JsonSerializer.Deserialize<BusEvent>(l, BahamutJson.Options)!)];

    private static IReadOnlyList<FeedEntry> EntriesOf(IEnumerable<BusEvent> events)
    {
        var feed = new Feed();
        foreach (var evt in events)
        {
            feed.Add(evt);
        }

        return feed.Snapshot.Entries;
    }

    private static readonly IReadOnlyList<FeedEntry> Main = EntriesOf(Load(Seismic));

    private static ActivityLine LineOf(IReadOnlyList<FeedEntry> entries, string text) =>
        ActivityStream.Lines(entries, int.MaxValue).Single(l => l.Text == text);

    private const string Orange = "section-4 is orange: blast, fan and seismic event together";
    private const string Withdraw = "Withdraw everyone from section-4";
    private const string Repair = "Repair fan-4b now, needs a fitter";
    private const string RejectedRepair = "Rejected the maintenance work";

    // ---- Presets ---------------------------------------------------------------------------------------------

    [Fact]
    public void Every_agent_safety_layer_and_decision_line_offers_two_or_three_presets()
    {
        var lines = ActivityStream.Lines(Main, int.MaxValue);

        Assert.All(lines.Where(l => l.Entry.Provenance is Provenance.Agent or Provenance.SafetyLayer || l.Entry.Subject == "human.decision"), line =>
            Assert.InRange(Ask.PresetsFor(line).Count, 2, 3));
        Assert.Equal([Ask.WhyWasThisNeeded, Ask.WhatIsThisBasedOn, Ask.WhatIfApproved], Ask.PresetsFor(LineOf(Main, Repair)));
        Assert.Equal(["Why this level?", Ask.WhatIsThisBasedOn], Ask.PresetsFor(LineOf(Main, Orange)));
        Assert.Equal("Why was this rejected?", Ask.PresetsFor(LineOf(Main, "Route via the ramp: rejected, runs next to orange section-4"))[0]);
        Assert.Empty(Ask.PresetsFor(LineOf(Main, "Survey report: section-3 cleared for re-entry")));
    }

    // ---- Prompt and evidence ---------------------------------------------------------------------------------

    [Fact]
    public void The_prompt_holds_only_the_entrys_evidence_chain()
    {
        var line = LineOf(Main, Withdraw);
        var request = Ask.Build(Main, line, "Why was this needed?");

        var chain = FeedFocus.ChainOf(Main, line.Entry.Id);
        Assert.Equal(chain.Order(StringComparer.Ordinal), request.Evidence.Select(e => e.Id).Order(StringComparer.Ordinal));
        Assert.Equal(
            ["crew-a (6 people) in section-4", "Blast in section-3", "fan-4b vibration rising in section-4", "Seismic event, magnitude 1.8, near section-4"],
            request.Evidence.Select(e => e.Plain));
        Assert.Equal(Ask.Prompt.Id, request.Rationale.PromptVersion);
        Assert.Contains("Question: Why was this needed?", request.Rationale.Prompt, StringComparison.Ordinal);
        Assert.Contains(line.Entry.Rationale!.Text, request.Rationale.Prompt, StringComparison.Ordinal);
        Assert.Contains("every crew in the zone walks to its muster zone", request.Rationale.Prompt, StringComparison.Ordinal);

        // Nothing outside the chain: later acts, other trucks, the survey report, ids.
        Assert.All(new[] { "truck-c", "Survey report", "Route via", "fitter", "rec-section", "sim-00" }, outside =>
            Assert.DoesNotContain(outside, request.Rationale.Prompt, StringComparison.Ordinal));
        Assert.DoesNotContain("Why was this needed", request.Rationale.Facts, StringComparison.Ordinal);
    }

    [Fact]
    public void A_decision_builds_on_the_item_it_decided_and_carries_the_comment()
    {
        var line = LineOf(Main, RejectedRepair);
        var request = Ask.Build(Main, line, "What was decided, and why?");

        Assert.Contains(request.Evidence, e => e.Plain == Repair);
        Assert.Contains(FeedFocus.ChainOf(Main, line.Entry.Id), id => Main.Single(e => e.Plain == Repair).Id == id);
        Assert.Contains("the fitter would exceed the 10-hour limit", request.Rationale.Facts, StringComparison.Ordinal);
    }

    [Fact]
    public void A_proposal_line_asks_about_the_route_and_the_envelopes_verdict()
    {
        var line = LineOf(Main, "Route via the ramp: rejected, runs next to orange section-4");
        var request = Ask.Build(Main, line, "Why was this rejected?");

        Assert.Contains("Output: Fleet Dispatch, T+00:12:00: Route via the ramp: rejected, runs next to orange section-4", request.Rationale.Prompt, StringComparison.Ordinal);
        Assert.Contains(request.Evidence, e => e.Plain == Orange);
        Assert.DoesNotContain(request.Evidence, e => line.Ids.Contains(e.Id));
    }

    [Fact]
    public void The_key_ignores_case_and_spaces_in_the_question_and_arrival_order_of_same_time_events()
    {
        var events = Load(Seismic);
        var line = LineOf(Main, Withdraw);
        var key = Ask.Build(Main, line, "Why was this needed?").Rationale.InputHash;

        Assert.Equal(key, Ask.Build(Main, line, "  why WAS this   needed? ").Rationale.InputHash);
        Assert.NotEqual(key, Ask.Build(Main, line, "What is this based on?").Rationale.InputHash);

        // Live, the bus gives no order across processes (decision 0002): events of one moment may arrive in another order.
        var reordered = events.GroupBy(e => e.SimTimeMs).SelectMany(g => g.Reverse()).ToList();
        Assert.NotEqual(events.Select(e => e.Id), reordered.Select(e => e.Id));
        var entries = EntriesOf(reordered);
        Assert.Equal(key, Ask.Build(entries, LineOf(entries, Withdraw), "Why was this needed?").Rationale.InputHash);
    }

    [Theory]
    [InlineData(Seismic)]
    [InlineData(Methane)]
    public void Template_answers_are_plain_language(string scenario)
    {
        var presets = Ask.Presets(EntriesOf(Load(scenario)));

        Assert.NotEmpty(presets);
        Assert.All(presets, p =>
        {
            Assert.DoesNotMatch(Code(), p.Rationale.FallbackText);
            Assert.Contains(p.Line.Text, p.Rationale.FallbackText, StringComparison.Ordinal);
        });
    }

    /// <summary>The control room's code pattern (<see cref="PlainLanguageTests"/>): rule ids, event ids, scores.</summary>
    [GeneratedRegex(@"\b[EX]\d\b|-\d{4}\b|\b\d\.\d\d\b|TARP-|\bcmd\b|\[|\]")]
    private static partial Regex Code();

    // ---- Preset keys for the cache check ---------------------------------------------------------------------

    [Fact]
    public async Task Preset_keys_are_stable_across_two_kernel_runs_and_the_cache_check_lists_them()
    {
        var cache = Directory.CreateTempSubdirectory("bahamut-ask-").FullName;
        try
        {
            var scenario = BuiltInScenarios.ByName(Seismic);
            var first = await RationaleCacheCheck.PresetAnswersAsync(scenario, cache, "test-model", TestContext.Current.CancellationToken);
            var second = await RationaleCacheCheck.PresetAnswersAsync(scenario, cache, "test-model", TestContext.Current.CancellationToken);

            Assert.Equal(first.Select(r => r.Rationale.InputHash), second.Select(r => r.Rationale.InputHash));
            Assert.Contains(first, r => r.Line.Text == Repair && r.Question == Ask.WhyWasThisNeeded);
            Assert.Contains(first, r => r.Line.Text == Orange);

            var report = await RationaleCacheCheck.RunAsync(scenario, cache, "test-model", TestContext.Current.CancellationToken);
            var answers = report.Entries.Where(e => e.IsAnswer).ToList();
            Assert.Equal(first.Select(r => r.Rationale.InputHash).Distinct(StringComparer.Ordinal).Count(), answers.Count);
            Assert.All(answers, a => Assert.False(a.Present));
            Assert.Equal(19, report.Entries.Count(e => !e.IsAnswer)); // the agents' rationales (with act 6's routes and truck-d's second advice, increment 37)
        }
        finally
        {
            Directory.Delete(cache, recursive: true);
        }
    }

    [Fact]
    public async Task Preset_keys_follow_the_cached_rationale_texts_a_live_run_shows()
    {
        var cache = Directory.CreateTempSubdirectory("bahamut-ask-").FullName;
        try
        {
            var scenario = BuiltInScenarios.ByName(Seismic);
            var before = await RationaleCacheCheck.PresetAnswersAsync(scenario, cache, "test-model", TestContext.Current.CancellationToken);

            // Cache Safety Risk's rationale as model text: the recommendation's answers now ask about that text.
            var withdraw = before.First(r => r.Line.Text == Withdraw);
            var rationale = withdraw.Line.Entry.Rationale!;
            var report = await RationaleCacheCheck.RunAsync(scenario, cache, "test-model", TestContext.Current.CancellationToken);
            var entry = report.Entries.Single(e => e.PromptVersion == rationale.PromptVersion);
            await File.WriteAllTextAsync(entry.File, JsonSerializer.Serialize(rationale with { Text = "Model text for the withdrawal.", Model = "test-model" }, BahamutJson.Options), TestContext.Current.CancellationToken);

            var after = await RationaleCacheCheck.PresetAnswersAsync(scenario, cache, "test-model", TestContext.Current.CancellationToken);
            var asked = after.First(r => r.Line.Text == Withdraw);
            Assert.NotEqual(withdraw.Rationale.InputHash, asked.Rationale.InputHash);
            Assert.Contains("Model text for the withdrawal.", asked.Rationale.Prompt, StringComparison.Ordinal);
            Assert.Equal(before.First(r => r.Line.Text == Orange).Rationale.InputHash, after.First(r => r.Line.Text == Orange).Rationale.InputHash);
        }
        finally
        {
            Directory.Delete(cache, recursive: true);
        }
    }

    // ---- Grounding check -------------------------------------------------------------------------------------

    private static AskRequest RepairQuestion => Ask.Build(Main, LineOf(Main, Repair), Ask.WhyWasThisNeeded);

    private const string GoodAnswer =
        "Maintenance proposed repairing fan-4b now because its vibration is rising and section-4 is empty after crew-a moved to section-1 at T+15:00. " +
        "Section-4 is orange after the blast and the magnitude 1.8 seismic event, and the job needs a fitter.";

    [Fact]
    public void A_grounded_answer_passes()
    {
        var results = AnswerGrounding.Evaluate(GoodAnswer, RepairQuestion.Rationale.Facts, Ask.KnownNames);

        Assert.All(results, r => Assert.True(r.Passed, $"{r.Check}: {r.Reason}"));
    }

    [Theory]
    [InlineData("The fan has been vibrating for 45 minutes, so Maintenance proposed the repair.", "45")]
    [InlineData("The repair is needed because section-6 is also affected.", "section-6")]
    [InlineData("The repair is needed because truck-c is waiting at the crusher.", "truck-c")]
    [InlineData("The repair was proposed at T+00:18:00 because the fan vibrates.", "T+00:18:00")]
    [InlineData("Fleet Dispatch asked for the repair because the fan vibrates.", "Fleet Dispatch")]
    public void An_answer_with_an_invented_number_time_or_name_fails(string answer, string invented)
    {
        var result = AnswerGrounding.CheckGrounded(answer, RepairQuestion.Rationale.Facts, Ask.KnownNames);

        Assert.False(result.Passed);
        Assert.Contains(invented, result.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("The fan vibrates, so you should approve the repair.")]
    [InlineData("The fan vibrates. Approve the repair now.")]
    [InlineData("The fan vibrates and I would approve it.")]
    public void An_answer_that_tells_the_person_what_to_decide_fails(string answer) =>
        Assert.False(AnswerGrounding.CheckDoesNotDecide(answer).Passed);

    [Theory]
    [InlineData("This window replaces maint-fan-4b-sim-0006 and needs a fitter.", "maint-fan-4b-sim-0006")]
    [InlineData("The route breaks rule E3 next to section-4.", "E3")]
    [InlineData("Section-4 scores 0.90 under TARP-SEIS-002.", "0.90")]
    public void An_answer_with_codes_fails_even_when_the_evidence_has_them(string answer, string code)
    {
        var result = AnswerGrounding.CheckPlainLanguage(answer);

        Assert.False(result.Passed);
        Assert.Contains(code, result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Times_count_in_either_form()
    {
        var facts = RepairQuestion.Rationale.Facts;

        Assert.True(AnswerGrounding.CheckGrounded("Crew-a moved to section-1 at T+15:00.", facts, Ask.KnownNames).Passed);
        Assert.True(AnswerGrounding.CheckGrounded("Crew-a moved to section-1 at T+00:15:00, 15 minutes after the blast.", facts, Ask.KnownNames).Passed);
        Assert.False(AnswerGrounding.CheckLength("").Passed);
    }

    // ---- The service: model, cache, template, nothing on the bus ---------------------------------------------

    private static AskService Service(IRationaleProvider? model, string cache, TimeSpan? timeout = null) =>
        new(model, "test-model", cache, timeout ?? TimeSpan.FromSeconds(5), NullLogger.Instance);

    private static async Task WithCacheAsync(Func<string, Task> test)
    {
        var cache = Directory.CreateTempSubdirectory("bahamut-ask-").FullName;
        try
        {
            await test(cache);
        }
        finally
        {
            Directory.Delete(cache, recursive: true);
        }
    }

    [Fact]
    public Task A_grounded_model_answer_is_shown_as_model_text_and_cached() => WithCacheAsync(async cache =>
    {
        var model = new FixedProvider(GoodAnswer);
        using var ask = Service(model, cache);

        var answer = await ask.AskAsync(RepairQuestion, TestContext.Current.CancellationToken);
        var again = await ask.AskAsync(RepairQuestion, TestContext.Current.CancellationToken);

        Assert.Equal((AnswerSource.Model, GoodAnswer), (answer.Source, answer.Text));
        Assert.Equal($"model text · test-model · from {RepairQuestion.Evidence.Count} pieces of evidence", answer.Label);
        Assert.Equal(AnswerSource.Model, again.Source);
        Assert.Equal(1, model.Calls); // the second answer came from the cache
        Assert.True(await ask.IsCachedAsync(RepairQuestion, TestContext.Current.CancellationToken));
    });

    [Fact]
    public Task An_answer_that_fails_the_check_shows_the_template_labelled_and_is_not_cached() => WithCacheAsync(async cache =>
    {
        using var ask = Service(new FixedProvider("The fan vibrates, so you should approve the repair."), cache);

        var answer = await ask.AskAsync(RepairQuestion, TestContext.Current.CancellationToken);

        Assert.Equal(AnswerSource.NotGrounded, answer.Source);
        Assert.Equal(RepairQuestion.Rationale.FallbackText, answer.Text);
        Assert.Equal("template · the model's answer did not match the evidence", answer.Label);
        Assert.Empty(Directory.GetFiles(cache));
    });

    [Fact]
    public Task A_model_failure_gives_the_template_answer_and_caches_nothing() => WithCacheAsync(async cache =>
    {
        using var ask = Service(new FailingProvider(), cache);

        var answer = await ask.AskAsync(RepairQuestion, TestContext.Current.CancellationToken);

        Assert.Equal((AnswerSource.Template, RepairQuestion.Rationale.FallbackText), (answer.Source, answer.Text));
        Assert.StartsWith("template · from ", answer.Label, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(cache));
    });

    [Fact]
    public Task A_model_that_takes_too_long_gives_the_template_answer_and_caches_nothing() => WithCacheAsync(async cache =>
    {
        using var ask = Service(new SlowProvider(), cache, TimeSpan.FromMilliseconds(100));

        var answer = await ask.AskAsync(RepairQuestion, TestContext.Current.CancellationToken);

        Assert.Equal(AnswerSource.Template, answer.Source);
        Assert.Empty(Directory.GetFiles(cache));
    });

    [Fact]
    public async Task Without_a_model_the_template_answer_comes_at_once()
    {
        using var ask = Service(null, "unused-cache");

        var answer = await ask.AskAsync(RepairQuestion, TestContext.Current.CancellationToken);

        Assert.False(ask.UsesModel);
        Assert.Equal((AnswerSource.Template, RepairQuestion.Rationale.FallbackText), (answer.Source, answer.Text));
        Assert.False(Directory.Exists("unused-cache"));
    }

    [Fact]
    public Task Asking_publishes_nothing() => WithCacheAsync(async cache =>
    {
        await using var bus = new InMemoryEventBus();
        using var ask = Service(new FixedProvider(GoodAnswer), cache);

        foreach (var request in Ask.Presets(Main).Take(5))
        {
            await ask.AskAsync(request, TestContext.Current.CancellationToken);
        }

        Assert.Empty(bus.Log);

        // The service has no way to the bus at all.
        Assert.DoesNotContain(typeof(AskService).GetConstructors().SelectMany(c => c.GetParameters()),
            p => typeof(IEventBus).IsAssignableFrom(p.ParameterType) || p.ParameterType == typeof(BusPublisher));
    });

    [Fact]
    public void Ask_is_a_QandA_control() =>
        Assert.Equal((false, true), (ModeControls.For(ControlRoomMode.Show).Ask, ModeControls.For(ControlRoomMode.QandA).Ask));

    private sealed class FixedProvider(string text) : IRationaleProvider
    {
        public int Calls { get; private set; }

        public Task<Rationale> GetAsync(RationaleRequest request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new Rationale(text, "test-model", Hashing.Sha256(request.Prompt), request.PromptVersion));
        }
    }

    private sealed class FailingProvider : IRationaleProvider
    {
        public Task<Rationale> GetAsync(RationaleRequest request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("connection refused");
    }

    private sealed class SlowProvider : IRationaleProvider
    {
        public async Task<Rationale> GetAsync(RationaleRequest request, CancellationToken cancellationToken)
        {
            await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
            return new Rationale("too late", "test-model", "", request.PromptVersion);
        }
    }
}
