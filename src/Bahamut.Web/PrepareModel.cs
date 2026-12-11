using Bahamut.Llm;

namespace Bahamut.Web;

/// <summary>
/// <c>Bahamut.Web --prepare-model [--check-only]</c> (decision 0023): gets the configured model ready before a show. For
/// Foundry Local it downloads the model unless it is cached, loads it and asks it one question; with <c>--check-only</c>
/// it only reports whether the model is downloaded. Ollama needs nothing here (<c>ollama pull</c>). Reads the same
/// <c>Llm</c> settings as the agent hosts. Exit code 0: ready; 2: not ready; 1: error.
/// </summary>
public static class PrepareModel
{
    public static async Task<int> RunAsync(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true)
            .AddEnvironmentVariables()
            .Build();
        var llm = LlmOptions.FromConfiguration(configuration);

        if (!llm.Provider.Equals(ChatClientFactory.FoundryLocal, StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine($"Provider {llm.Provider}: nothing to prepare here (for Ollama: ollama pull {llm.Model}).");
            return 0;
        }

        try
        {
            return await FoundryLocalModel.PrepareAsync(llm, Console.Out, args.Contains("--check-only"), CancellationToken.None);
        }
        catch (Exception ex) when (ex is InvalidOperationException or OperationCanceledException)
        {
            Console.Error.WriteLine($"Foundry Local model {llm.Model} is not ready: {ex.Message}");
            return 1;
        }
    }
}
