using System.Globalization;
using Bahamut.Agents.Core;
using Bahamut.Llm;
using Bahamut.Presentation;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace Bahamut.Web;

/// <summary>
/// "Ask with the model" in the web host's own process (increment 27): a person's question about one output, answered by
/// the local model from that output's evidence chain only. Nothing goes on the bus and nothing decides. The chain is the
/// rationale pipeline's (decision 0001): the answer cache (<see cref="CachedRationaleProvider"/>, prompt <c>ask/v1</c>), the
/// Agent Framework provider from <see cref="ChatClientFactory"/> with a timeout of a few seconds (the person waits; no decision
/// does, so this is not <see cref="BackgroundRationaleProvider"/>), and the grounding check before an answer is shown or
/// cached. Without a model (<c>--no-llm</c>), on a failure or a timeout, the template answer.
/// </summary>
public sealed class AskService : IDisposable
{
    /// <summary>Default for <c>Ask:TimeoutSeconds</c>.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(8);

    private readonly IChatClient? chatClient;
    private readonly IRationaleProvider? model;
    private readonly LocalEvaluator evaluator = AnswerEvaluation.CreateEvaluator(Ask.KnownNames);
    private readonly TemplateRationaleProvider template = new();
    private readonly ILogger logger;

    /// <summary>For tests: any provider in place of the Agent Framework one (null for <c>--no-llm</c>).</summary>
    public AskService(IRationaleProvider? model, string modelTag, string cacheDirectory, TimeSpan timeout, ILogger logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelTag);
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDirectory);
        ArgumentNullException.ThrowIfNull(logger);
        this.model = model;
        ModelTag = modelTag;
        CacheDirectory = cacheDirectory;
        Timeout = timeout;
        this.logger = logger;
    }

    private AskService(IChatClient chatClient, LlmOptions llm, string cacheDirectory, TimeSpan timeout, ILogger logger)
        : this(new AgentFrameworkRationaleProvider(chatClient, llm.Model, llm.Seed), llm.Model, cacheDirectory, timeout, logger) =>
        this.chatClient = chatClient;

    /// <summary>
    /// From configuration: the <c>Llm</c> section (as the agent hosts read it), <c>Ask:TimeoutSeconds</c> and
    /// <c>BAHAMUT_RATIONALE_CACHE</c> (default <c>rationale-cache</c>); <paramref name="noLlm"/> answers with the template only.
    /// </summary>
    public static AskService Create(IConfiguration configuration, bool noLlm, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var llm = LlmOptions.FromConfiguration(configuration);
        var cacheDirectory = configuration["BAHAMUT_RATIONALE_CACHE"] is { Length: > 0 } dir ? dir : "rationale-cache";
        var timeout = configuration["Ask:TimeoutSeconds"] is { Length: > 0 } seconds
            ? TimeSpan.FromSeconds(double.Parse(seconds, CultureInfo.InvariantCulture))
            : DefaultTimeout;
        return noLlm
            ? new AskService(null, llm.Model, cacheDirectory, timeout, logger)
            : new AskService(ChatClientFactory.Create(llm), llm, cacheDirectory, timeout, logger);
    }

    public string ModelTag { get; }

    public string CacheDirectory { get; }

    public TimeSpan Timeout { get; }

    public bool UsesModel => model is not null;

    public string Description => UsesModel
        ? $"model {ModelTag}, answer cache {CacheDirectory}, timeout {Timeout.TotalSeconds:0} s"
        : "template answers only (--no-llm)";

    /// <summary>The answer is already in the cache (a preset answer filled beforehand, or a question asked before).</summary>
    public async Task<bool> IsCachedAsync(AskRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return UsesModel && await Cache(template).TryReadAsync(request.Rationale, cancellationToken) is not null;
    }

    public Task<AskAnswer> AskAsync(AskRequest request, CancellationToken cancellationToken) => AskAsync(request, Timeout, cancellationToken);

    /// <summary>Answers <paramref name="request"/>; <paramref name="timeout"/> limits the model call (pre-generation allows longer).</summary>
    public async Task<AskAnswer> AskAsync(AskRequest request, TimeSpan timeout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var count = request.Evidence.Count;
        if (model is null)
        {
            return new AskAnswer(request.Question, request.Rationale.FallbackText, AnswerSource.Template, count);
        }

        var grounded = new GroundedAnswerProvider(model, evaluator, Ask.KnownNames, timeout);
        var answer = await Cache(grounded).GetAsync(request.Rationale, cancellationToken);
        var source = grounded.Rejection is not null ? AnswerSource.NotGrounded
            : ModelText.IsTemplate(answer) ? AnswerSource.Template
            : AnswerSource.Model;
        switch (source)
        {
            case AnswerSource.NotGrounded:
                logger.LogWarning("Ask '{Question}': the model's answer did not match the evidence ({Reason}); template answer, nothing cached", request.Question, grounded.Rejection);
                break;
            case AnswerSource.Template:
                logger.LogWarning("Ask '{Question}': model {Model} unavailable or too slow; template answer, nothing cached", request.Question, ModelTag);
                break;
            default:
                logger.LogInformation("Ask '{Question}' answered by {Model} ({Key})", request.Question, ModelTag, request.Rationale.InputHash);
                break;
        }

        return new AskAnswer(request.Question, answer.Text, source, count, source == AnswerSource.Model ? answer.Model : null);
    }

    private CachedRationaleProvider Cache(IRationaleProvider inner) => new(CacheDirectory, ModelTag, inner, template);

    public void Dispose() => chatClient?.Dispose();
}
