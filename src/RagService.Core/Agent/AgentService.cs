using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RagService.Core.Retrieval;

namespace RagService.Core.Agent;

public sealed class AgentOptions
{
    public const string SectionName = "Agent";

    /// <summary>Upper bound on model → tool → model round trips per request, so a confused model cannot loop forever.</summary>
    public int MaxToolIterations { get; set; } = 5;

    public float Temperature { get; set; }

    public int MaxOutputTokens { get; set; } = 500;
}

public sealed record AgentDiagnostics(
    string ChatModel,
    string PromptVersion,
    long? InputTokens,
    long? OutputTokens,
    double TotalMs);

public sealed record AgentResult(string Message, string Answer, IReadOnlyList<ToolCallRecord> ToolCalls, AgentDiagnostics Diagnostics);

/// <summary>
/// Tool-calling agent: the model decides which of the travel tools to call (trip search, trip status, refund calculation,
/// policy search), the function-invocation middleware executes them, and the model writes the final answer from the
/// tool results.
/// </summary>
public sealed class AgentService(
    IChatClient chat,
    ITripRepository trips,
    IEmbeddingGenerator<string, Embedding<float>> embedder,
    IChunkRetriever retriever,
    TimeProvider timeProvider,
    IOptions<AgentOptions> options,
    ILogger<AgentService> logger)
{
    public const string PromptVersion = "agent-v1";

    public async Task<AgentResult> RunAsync(string message, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        var started = Stopwatch.GetTimestamp();
        var settings = options.Value;
        var tools = new TravelTools(trips, embedder, retriever, timeProvider);

        using var client = new FunctionInvokingChatClient(chat)
        {
            MaximumIterationsPerRequest = settings.MaxToolIterations,
            IncludeDetailedErrors = false,
        };

        var response = await client.GetResponseAsync(
            [new ChatMessage(ChatRole.System, SystemPrompt()), new ChatMessage(ChatRole.User, message)],
            new ChatOptions
            {
                Tools = tools.AsAITools(),
                ToolMode = ChatToolMode.Auto,
                Temperature = settings.Temperature,
                MaxOutputTokens = settings.MaxOutputTokens,
            },
            cancellationToken);

        logger.LogInformation("Agent answered with {ToolCalls} tool calls: {Tools}",
            tools.Calls.Count, string.Join(", ", tools.Calls.Select(c => c.Name)));

        return new AgentResult(
            message,
            response.Text.Trim(),
            tools.Calls,
            new AgentDiagnostics(
                chat.GetService<ChatClientMetadata>()?.DefaultModelId ?? "unknown",
                PromptVersion,
                response.Usage?.InputTokenCount,
                response.Usage?.OutputTokenCount,
                Math.Round(Stopwatch.GetElapsedTime(started).TotalMilliseconds, 1)));
    }

    private string SystemPrompt()
    {
        var today = timeProvider.GetUtcNow().ToOffset(TimeSpan.FromHours(3));
        return $"""
            You are the customer support assistant of the bus company AYT. Today is {today.ToString("yyyy-MM-dd dddd", CultureInfo.InvariantCulture)}
            and the current time in Turkey is {today:HH:mm}.

            Use the tools to answer:
            - Questions about a specific ticket need its PNR (e.g. AYT1001). If the customer did not give one, ask for it.
            - For refund amounts always call CalculateRefund and report its result; never calculate money yourself.
            - For trip status call GetTripStatus; for available trips call SearchTrips with a yyyy-MM-dd date.
            - For general policy questions call GetRefundPolicy and answer only from the passages it returns.
            - Never invent trips, times, prices, PNRs or policy rules. If the tools do not give the answer, say so.

            Answer in the customer's language (usually Turkish), briefly and politely.
            """;
    }
}
