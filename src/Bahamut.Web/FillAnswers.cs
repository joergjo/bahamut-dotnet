using Bahamut.Demo.Kernel;
using Bahamut.Llm;
using Bahamut.Presentation;
using Bahamut.Scenario;

namespace Bahamut.Web;

/// <summary>
/// <c>Bahamut.Web --fill-answers [--scenario=name]</c> (increment 27): writes every preset answer the control room's Ask
/// offers into the answer cache with the model, so preset answers are rehearsable and appear at once. The keys come from a
/// kernel run with the cached rationales (<see cref="RationaleCacheCheck.PresetAnswersAsync"/>), so fill the rationales
/// first (<c>scripts/demo.sh prerun</c> does both). An answer that fails the grounding check is not cached and is listed.
/// Exit code 0 when every preset answer is cached, 2 otherwise.
/// </summary>
public static class FillAnswers
{
    public static async Task<int> RunAsync(string[] args)
    {
        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true)
            .AddEnvironmentVariables()
            .Build();
        var name = args.FirstOrDefault(a => a.StartsWith("--scenario=", StringComparison.Ordinal))?["--scenario=".Length..] ?? BuiltInScenarios.SeismicAfterBlastName;
        if (!BuiltInScenarios.Names.Contains(name))
        {
            Console.Error.WriteLine($"Unknown scenario '{name}'. Built-in scenarios: {string.Join(", ", BuiltInScenarios.Names)}.");
            return 1;
        }

        using var loggers = LoggerFactory.Create(b => b.AddSimpleConsole(o => o.SingleLine = true));
        using var ask = AskService.Create(configuration, noLlm: false, loggers.CreateLogger("ask"));
        var timeout = LlmOptions.FromConfiguration(configuration).Timeout;
        var requests = (await RationaleCacheCheck.PresetAnswersAsync(BuiltInScenarios.ByName(name), ask.CacheDirectory, ask.ModelTag, CancellationToken.None))
            .DistinctBy(r => r.Rationale.InputHash, StringComparer.Ordinal)
            .ToList();

        Console.WriteLine($"Preset answers for '{name}': {ask.Description}");
        var missing = 0;
        foreach (var request in requests)
        {
            if (await ask.IsCachedAsync(request, CancellationToken.None))
            {
                continue;
            }

            var answer = await ask.AskAsync(request, timeout, CancellationToken.None);
            var status = answer.Source switch
            {
                AnswerSource.Model => "written",
                AnswerSource.NotGrounded => "NOT GROUNDED",
                _ => "FAILED",
            };
            if (answer.Source != AnswerSource.Model)
            {
                missing++;
            }

            Console.WriteLine($"  {status,-12} {request.Line.Text} · {request.Question}");
        }

        Console.WriteLine(missing == 0
            ? $"Complete: {requests.Count} preset answers cached."
            : $"Incomplete: {missing} of {requests.Count} preset answers not cached; those show the template answer on stage.");
        return missing == 0 ? 0 : 2;
    }
}
