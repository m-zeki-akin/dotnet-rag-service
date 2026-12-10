using System.Diagnostics;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RagService.Core.Retrieval;

namespace RagService.Core.Answering;

public sealed class AnswerOptions
{
    public const string SectionName = "Answer";

    /// <summary>0 = deterministic-as-possible decoding, which also makes eval runs repeatable.</summary>
    public float Temperature { get; set; }

    public int MaxOutputTokens { get; set; } = 400;

    /// <summary>Model calls per question: the first answer plus retries when the reply fails validation.</summary>
    public int MaxAttempts { get; set; } = 2;
}

public static class RefusalReasons
{
    /// <summary>No retrieved chunk reached <see cref="RetrievalOptions.MinScore"/>; the model was not called.</summary>
    public const string NoRelevantContext = "no_relevant_context";

    /// <summary>The model reported that the sources do not support an answer.</summary>
    public const string NotSupported = "not_supported_by_context";

    /// <summary>The model never produced a reply that passed validation.</summary>
    public const string InvalidModelOutput = "invalid_model_output";
}

public sealed record Citation(int Number, string ChunkId, string SourceId, string Title, int StartOffset, int EndOffset, string Text);

public sealed record RetrievedSource(string ChunkId, string SourceId, double Score);

public sealed record AskDiagnostics(
    string ChatModel,
    string EmbeddingModel,
    string PromptVersion,
    int TopK,
    double MinScore,
    int ModelCalls,
    long? InputTokens,
    long? OutputTokens,
    double RetrievalMs,
    double GenerationMs,
    double TotalMs);

public sealed record AskResult(
    string Question,
    string Answer,
    bool Refused,
    string? RefusalReason,
    IReadOnlyList<Citation> Citations,
    IReadOnlyList<RetrievedSource> Retrieved,
    AskDiagnostics Diagnostics);

/// <summary>
/// Retrieval-augmented answering: embed the question, fetch the nearest chunks, ask the model for a JSON answer grounded
/// in those chunks, validate it, and map citation numbers back to source spans. Refuses instead of guessing when retrieval
/// finds nothing relevant, the model says the sources do not cover the question, or the model output stays invalid.
/// </summary>
public sealed class AskService(
    IEmbeddingGenerator<string, Embedding<float>> embedder,
    IChunkRetriever retriever,
    IChatClient chat,
    IOptions<RetrievalOptions> retrievalOptions,
    IOptions<AnswerOptions> answerOptions,
    ILogger<AskService> logger)
{
    public async Task<AskResult> AskAsync(string question, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        var retrieval = retrievalOptions.Value;
        var options = answerOptions.Value;
        var started = Stopwatch.GetTimestamp();

        var queryVector = await embedder.GenerateVectorAsync(question, cancellationToken: cancellationToken);
        var retrieved = await retriever.SearchAsync(queryVector, retrieval.TopK, cancellationToken);
        var sources = retrieved.Where(c => c.Score >= retrieval.MinScore).ToArray();
        var retrievalMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        var retrievedSources = retrieved.Select(c => new RetrievedSource(c.ChunkId, c.SourceId, Math.Round(c.Score, 4))).ToArray();
        var generationStarted = Stopwatch.GetTimestamp();
        long? inputTokens = null, outputTokens = null;
        var calls = 0;

        AskResult Result(string answer, bool refused, string? reason, IReadOnlyList<Citation> citations) => new(
            question, answer, refused, reason, citations, retrievedSources,
            new AskDiagnostics(
                ChatModel(), EmbeddingModel(), AnswerPrompt.Version, retrieval.TopK, retrieval.MinScore, calls,
                inputTokens, outputTokens, Math.Round(retrievalMs, 1),
                Math.Round(calls == 0 ? 0 : Stopwatch.GetElapsedTime(generationStarted).TotalMilliseconds, 1),
                Math.Round(Stopwatch.GetElapsedTime(started).TotalMilliseconds, 1)));

        if (sources.Length == 0)
            return Result(AnswerPrompt.RefusalText, true, RefusalReasons.NoRelevantContext, []);

        var messages = AnswerPrompt.Build(question, sources);
        var chatOptions = new ChatOptions
        {
            Temperature = options.Temperature,
            MaxOutputTokens = options.MaxOutputTokens,
            ResponseFormat = ChatResponseFormat.Json,
        };

        for (var attempt = 1; attempt <= Math.Max(1, options.MaxAttempts); attempt++)
        {
            var response = await chat.GetResponseAsync(messages, chatOptions, cancellationToken);
            calls++;
            inputTokens = Add(inputTokens, response.Usage?.InputTokenCount);
            outputTokens = Add(outputTokens, response.Usage?.OutputTokenCount);

            if (ModelAnswer.TryParse(response.Text, sources.Length, out var answer, out var error))
            {
                if (!answer.Supported)
                    return Result(AnswerPrompt.RefusalText, true, RefusalReasons.NotSupported, []);

                var citations = answer.Citations.Select(n =>
                {
                    var s = sources[n - 1];
                    return new Citation(n, s.ChunkId, s.SourceId, s.Title, s.StartOffset, s.EndOffset, s.Text);
                }).ToArray();
                return Result(answer.Answer, false, null, citations);
            }

            logger.LogWarning("Model reply failed validation (attempt {Attempt}): {Error}", attempt, error);
            messages.Add(new ChatMessage(ChatRole.Assistant, response.Text));
            messages.Add(AnswerPrompt.CorrectionFor(error));
        }

        return Result(AnswerPrompt.RefusalText, true, RefusalReasons.InvalidModelOutput, []);
    }

    private string ChatModel() => chat.GetService<ChatClientMetadata>()?.DefaultModelId ?? "unknown";

    private string EmbeddingModel()
    {
        var m = embedder.GetService<EmbeddingGeneratorMetadata>();
        return $"{m?.ProviderName ?? "unknown"}/{m?.DefaultModelId ?? "unknown"}";
    }

    private static long? Add(long? total, long? value) => value is null ? total : (total ?? 0) + value;
}
