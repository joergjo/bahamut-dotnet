using Bahamut.Llm;
using Microsoft.AI.Foundry.Local;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using AiChatMessage = Microsoft.Extensions.AI.ChatMessage;
using Variant = Bahamut.Llm.FoundryLocalMapping.Variant;

namespace Bahamut.Tests;

/// <summary>
/// The Foundry Local adapter's pure mapping (decision 0023). Nothing here loads the native runtime; the live path is
/// <c>Bahamut.Web --prepare-model</c> and <c>LiveRationaleEvaluationTests</c> with <c>Llm__Provider=foundry-local</c>.
/// </summary>
public class FoundryLocalTests
{
    [Fact]
    public void Options_read_the_foundry_local_provider_and_model_cache_directory()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Llm:Provider"] = "foundry-local",
                ["Llm:Model"] = "gpt-oss-20b",
                ["Llm:ModelCacheDir"] = "/models",
            })
            .Build();

        var options = LlmOptions.FromConfiguration(configuration);

        Assert.Equal(ChatClientFactory.FoundryLocal, options.Provider);
        Assert.Equal("gpt-oss-20b", options.Model);
        Assert.Equal("/models", options.ModelCacheDir);
        Assert.Null(new LlmOptions().ModelCacheDir);
    }

    [Fact]
    public void Instructions_come_first_as_a_system_message_then_the_conversation()
    {
        var messages = FoundryLocalMapping.ToMessages(
            [new AiChatMessage(ChatRole.User, "Explain section-4.")],
            new ChatOptions { Instructions = "You write short explanations." });

        Assert.Equal(
            [(MessageRole.System, "You write short explanations."), (MessageRole.User, "Explain section-4.")],
            messages);
    }

    [Fact]
    public void System_user_and_assistant_text_map_to_their_roles()
    {
        var messages = FoundryLocalMapping.ToMessages(
            [new AiChatMessage(ChatRole.System, "s"), new AiChatMessage(ChatRole.User, "u"), new AiChatMessage(ChatRole.Assistant, "a")],
            options: null);

        Assert.Equal([MessageRole.System, MessageRole.User, MessageRole.Assistant], messages.Select(m => m.Role));
    }

    [Fact]
    public void Tools_and_non_text_content_are_rejected()
    {
        Assert.Throws<NotSupportedException>(() => FoundryLocalMapping.ToMessages([new AiChatMessage(ChatRole.Tool, "result")], null));
        Assert.Throws<NotSupportedException>(() => FoundryLocalMapping.ToMessages(
            [new AiChatMessage(ChatRole.Assistant, [new FunctionCallContent("call-1", "lookup")])], null));
    }

    [Fact]
    public void Temperature_zero_is_greedy_with_the_seed_and_output_limit()
    {
        var search = FoundryLocalMapping.ToSearchOptions(new ChatOptions { Temperature = 0f, Seed = 42, MaxOutputTokens = 400 });

        Assert.Equal(0f, search.Temperature);
        Assert.Equal(42, search.Seed);
        Assert.Equal(400, search.MaxOutputTokens);
        Assert.False(search.DoSample);
        Assert.Null(FoundryLocalMapping.ToSearchOptions(new ChatOptions { Temperature = 0.7f }).DoSample);
    }

    [Fact]
    public void Reasoning_off_asks_a_reasoning_model_for_its_lowest_effort()
    {
        var off = FoundryLocalMapping.ToAdditionalOptions(new ChatOptions { Reasoning = new ReasoningOptions { Effort = ReasoningEffort.None } });

        Assert.Equal("low", off?["reasoning_effort"]);
        Assert.Null(FoundryLocalMapping.ToAdditionalOptions(new ChatOptions()));
    }

    [Fact]
    public void Finish_reasons_map_so_a_truncated_answer_is_recognised()
    {
        Assert.Equal(ChatFinishReason.Length, FoundryLocalMapping.ToFinishReason(FinishReason.Length));
        Assert.Equal(ChatFinishReason.Stop, FoundryLocalMapping.ToFinishReason(FinishReason.Stop));
        Assert.Null(FoundryLocalMapping.ToFinishReason(FinishReason.None));
    }

    private static readonly Variant[] GptOss =
    [
        new("gpt-oss-20b-cuda-gpu:1", "CUDAExecutionProvider", Cached: false),
        new("gpt-oss-20b-generic-gpu:1", "WebGPUExecutionProvider", Cached: false),
        new("gpt-oss-20b-generic-cpu:1", "CPUExecutionProvider", Cached: false),
    ];

    [Fact]
    public void Off_windows_the_webgpu_variant_is_chosen_over_device_specific_ones()
    {
        Assert.Equal("gpt-oss-20b-generic-gpu:1", FoundryLocalMapping.ChooseVariant(GptOss, isWindows: false));
        Assert.Equal("gpt-oss-20b-generic-cpu:1", FoundryLocalMapping.ChooseVariant(GptOss.Where(v => !v.Id.Contains("generic-gpu", StringComparison.Ordinal)), isWindows: false));
        Assert.Null(FoundryLocalMapping.ChooseVariant([GptOss[0]], isWindows: false));
    }

    [Fact]
    public void A_downloaded_variant_wins_and_windows_otherwise_keeps_the_sdk_choice()
    {
        var cpuCached = GptOss.Select(v => v.Id.EndsWith("cpu:1", StringComparison.Ordinal) ? v with { Cached = true } : v).ToList();

        Assert.Equal("gpt-oss-20b-generic-cpu:1", FoundryLocalMapping.ChooseVariant(cpuCached, isWindows: false));
        Assert.Equal("gpt-oss-20b-generic-cpu:1", FoundryLocalMapping.ChooseVariant(cpuCached, isWindows: true));
        Assert.Null(FoundryLocalMapping.ChooseVariant(GptOss, isWindows: true));
    }
}
