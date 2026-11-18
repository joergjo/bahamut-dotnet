using Bahamut.Agents.Core;
using Bahamut.Contracts;
using Bahamut.Scenario;

namespace Bahamut.Demo.Kernel;

/// <summary>One rationale a scenario needs, and whether the cache holds it.</summary>
public sealed record RationaleCacheEntry(string PromptVersion, string InputHash, string File, bool Present);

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
/// </summary>
public static class RationaleCacheCheck
{
    public static async Task<RationaleCacheReport> RunAsync(ScenarioDefinition scenario, string cacheDirectory, string modelTag, CancellationToken cancellationToken)
    {
        var recorder = new RecordingRationaleProvider();
        await new DemoKernel(DemoComponents.Create(recorder)).RunAsync(ScenarioCompiler.Schedule(scenario), cancellationToken);

        var template = new TemplateRationaleProvider();
        var cache = new CachedRationaleProvider(cacheDirectory, modelTag, template, template);
        var entries = new List<RationaleCacheEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var request in recorder.Requests)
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

    /// <summary>Template text, plus a record of every request in the order the agents made them.</summary>
    private sealed class RecordingRationaleProvider : IRationaleProvider
    {
        private readonly TemplateRationaleProvider template = new();

        public List<RationaleRequest> Requests { get; } = [];

        public Task<Rationale> GetAsync(RationaleRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return template.GetAsync(request, cancellationToken);
        }
    }
}
