using Bahamut.Agents.Core;
using Bahamut.Contracts;
using Bahamut.Presentation;
using Bahamut.Scenario;

namespace Bahamut.Demo.Kernel;

/// <summary>One rationale (or preset answer, prompt <c>ask/v1</c>) a scenario needs, and whether the cache holds it.</summary>
public sealed record RationaleCacheEntry(string PromptVersion, string InputHash, string File, bool Present)
{
    /// <summary>A preset answer of "Ask with the model" (increment 27), not an agent's rationale.</summary>
    public bool IsAnswer => PromptVersion == Ask.Prompt.Id;
}

/// <summary>Result of <see cref="RationaleCacheCheck"/>: every rationale the scenario needs, in kernel order.</summary>
public sealed record RationaleCacheReport(string ModelTag, string CacheDirectory, IReadOnlyList<RationaleCacheEntry> Entries)
{
    public IReadOnlyList<RationaleCacheEntry> Missing => [.. Entries.Where(e => !e.Present)];

    public bool Complete => Missing.Count == 0;
}

/// <summary>
/// Checks before a show that the rationale cache holds a text for every rationale a scenario needs
/// (decision 0007). The expected cache keys come from a kernel run, not from a hand-written list,
/// so a changed scenario or prompt version is covered automatically. Live runs ask for the same keys
/// because agents publish without waiting for the model.
/// <para>
/// Since increment 27 it also lists every preset answer the control room's Ask offers at the end of the run. An answer's
/// key depends on the rationale texts in its evidence, so the kernel runs with the texts the cache holds (template text
/// where it holds none), as a live run would show them: fill the rationales first, then the answers.
/// </para>
/// </summary>
public static class RationaleCacheCheck
{
    public static async Task<RationaleCacheReport> RunAsync(ScenarioDefinition scenario, string cacheDirectory, string modelTag, CancellationToken cancellationToken)
    {
        var template = new TemplateRationaleProvider();
        var cache = new CachedRationaleProvider(cacheDirectory, modelTag, template, template);
        var recorder = new RecordingRationaleProvider(new CacheReadingRationaleProvider(cache, template));
        var events = await new DemoKernel(DemoComponents.Create(recorder)).RunAsync(ScenarioCompiler.Schedule(scenario), cancellationToken);

        var entries = new List<RationaleCacheEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var request in recorder.Requests.Concat(PresetAnswers(events).Select(a => a.Rationale)))
        {
            var file = cache.CacheFile(request);
            if (seen.Add(file))
            {
                var present = await cache.TryReadAsync(request, cancellationToken) is not null;
                entries.Add(new RationaleCacheEntry(request.PromptVersion, request.InputHash, file, present));
            }
        }

        return new RationaleCacheReport(modelTag, cacheDirectory, entries);
    }

    /// <summary>
    /// The preset answers the control room's Ask offers after a run with the cached rationales (increment 27); the web host's
    /// <c>--fill-answers</c> writes them with the model.
    /// </summary>
    public static async Task<IReadOnlyList<AskRequest>> PresetAnswersAsync(ScenarioDefinition scenario, string cacheDirectory, string modelTag, CancellationToken cancellationToken)
    {
        var template = new TemplateRationaleProvider();
        var cache = new CachedRationaleProvider(cacheDirectory, modelTag, template, template);
        var events = await new DemoKernel(DemoComponents.Create(new CacheReadingRationaleProvider(cache, template))).RunAsync(ScenarioCompiler.Schedule(scenario), cancellationToken);
        return PresetAnswers(events);
    }

    private static IReadOnlyList<AskRequest> PresetAnswers(IReadOnlyList<BusEvent> events)
    {
        var feed = new Feed();
        foreach (var evt in events)
        {
            feed.Add(evt);
        }

        return Ask.Presets(feed.Snapshot.Entries);
    }

    /// <summary>Passes every request on, and records them in the order the agents made them.</summary>
    private sealed class RecordingRationaleProvider(IRationaleProvider inner) : IRationaleProvider
    {
        public List<RationaleRequest> Requests { get; } = [];

        public Task<Rationale> GetAsync(RationaleRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return inner.GetAsync(request, cancellationToken);
        }
    }
}
