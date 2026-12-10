using Microsoft.Extensions.AI;

namespace RagService.Tests.TestDoubles;

/// <summary>Returns queued replies in order and records every request, so tests can assert on prompts.</summary>
public sealed class ScriptedChatClient(params string[] replies) : IChatClient
{
    private readonly Queue<string> _replies = new(replies);
    private readonly ChatClientMetadata _metadata = new("scripted", null, "scripted-model");

    public List<IReadOnlyList<ChatMessage>> Requests { get; } = [];
    public List<ChatOptions?> Options { get; } = [];

    /// <summary>Optional hook to produce tool calls or dynamic replies; takes precedence over the queue.</summary>
    public Func<IReadOnlyList<ChatMessage>, ChatOptions?, ChatResponse>? Responder { get; init; }

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var list = messages.ToList();
        Requests.Add(list);
        Options.Add(options);
        if (Responder is not null)
            return Task.FromResult(Responder(list, options));

        if (_replies.Count == 0)
            throw new InvalidOperationException("ScriptedChatClient ran out of replies.");
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, _replies.Dequeue()))
        {
            Usage = new UsageDetails { InputTokenCount = 100, OutputTokenCount = 20, TotalTokenCount = 120 },
            ModelId = "scripted-model",
        });
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType == typeof(ChatClientMetadata) ? _metadata
        : serviceKey is null && serviceType.IsInstanceOfType(this) ? this
        : null;

    public void Dispose() { }
}
