using System.Diagnostics;
using System.Globalization;
using Microsoft.AI.Foundry.Local;
using Microsoft.Extensions.AI;

namespace Bahamut.Llm;

/// <summary>
/// Gets the Foundry Local model ready before a show (decision 0023): the only place that downloads it. Run by
/// <c>Bahamut.Web --prepare-model</c>, which <c>scripts/demo.sh prerun --provider=foundry-local</c> calls.
/// </summary>
public static class FoundryLocalModel
{
    /// <summary>Exit code: the model is not downloaded (<c>--check-only</c>) or did not answer usably.</summary>
    public const int NotReady = 2;

    /// <summary>
    /// Downloads the model (the variant <see cref="FoundryLocalMapping.ChooseVariant"/> picks) unless it is cached, loads it
    /// and asks it one question the way a rationale call does. With <paramref name="checkOnly"/> it only reports whether
    /// the model is downloaded. Returns 0 when the model is ready, <see cref="NotReady"/> otherwise.
    /// </summary>
    public static async Task<int> PrepareAsync(LlmOptions options, TextWriter output, bool checkOnly, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(output);
        try
        {
            return await PrepareCoreAsync(options, output, checkOnly, cancellationToken);
        }
        catch (FoundryLocalException ex)
        {
            // Callers outside this project never see Foundry Local types (decision 0001).
            throw new InvalidOperationException($"Foundry Local: {ex.Message}", ex);
        }
    }

    private static async Task<int> PrepareCoreAsync(LlmOptions options, TextWriter output, bool checkOnly, CancellationToken cancellationToken)
    {

        var manager = await FoundryLocalRuntime.AcquireAsync(options, cancellationToken);
        try
        {
            var model = await FoundryLocalRuntime.FindModelAsync(manager, options.Model, cancellationToken);
            var cached = await model.IsCachedAsync(cancellationToken);
            output.WriteLine($"Foundry Local model {options.Model}: variant {model.Id}, {(cached ? "downloaded" : "not downloaded")}");
            if (checkOnly)
            {
                return cached ? 0 : NotReady;
            }

            if (!cached)
            {
                var reported = -1;
                await model.DownloadAsync(
                    progress =>
                    {
                        var step = (int)progress / 5 * 5;
                        if (step > reported)
                        {
                            reported = step;
                            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  download {step} %"));
                        }
                    },
                    cancellationToken);
            }
        }
        finally
        {
            FoundryLocalRuntime.Release();
        }

        // One call through the same client and options as a rationale (temperature 0, seed, output limit, no reasoning).
        using var client = new FoundryLocalChatClient(options);
        var watch = Stopwatch.StartNew();
        var response = await client.GetResponseAsync(
            [
                new Microsoft.Extensions.AI.ChatMessage(ChatRole.System, AgentFrameworkRationaleProvider.Instructions),
                new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "In two sentences: why does a mine evacuate a section after a large seismic event?"),
            ],
            new ChatOptions
            {
                Temperature = 0f,
                Seed = options.Seed,
                MaxOutputTokens = AgentFrameworkRationaleProvider.MaxOutputTokens,
                Reasoning = new ReasoningOptions { Effort = ReasoningEffort.None },
            },
            cancellationToken);
        watch.Stop();

        var text = response.Text.Trim();
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"  answer in {watch.Elapsed.TotalSeconds:0.0} s (including loading), finish {response.FinishReason?.Value ?? "none"}, tokens in {response.Usage?.InputTokenCount} out {response.Usage?.OutputTokenCount}"));
        output.WriteLine($"  {text}");
        if (text.Length == 0 || response.FinishReason == ChatFinishReason.Length)
        {
            output.WriteLine($"  NOT READY: the model gave {(text.Length == 0 ? "no answer" : "a truncated answer")} within {AgentFrameworkRationaleProvider.MaxOutputTokens} output tokens.");
            return NotReady;
        }

        return 0;
    }
}
