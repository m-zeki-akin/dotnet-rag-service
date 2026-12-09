using System.Collections.Concurrent;

namespace RagService.Core.Storage;

/// <summary>Non-persistent store for tests and running without a database.</summary>
public sealed class InMemoryChunkStore : IChunkStore
{
    private readonly ConcurrentDictionary<string, (DocumentRecord Document, IReadOnlyList<EmbeddedChunk> Chunks)> _documents = new();

    public IReadOnlyCollection<DocumentRecord> Documents => _documents.Values.Select(v => v.Document).ToArray();

    public IReadOnlyList<EmbeddedChunk> ChunksOf(string sourceId) =>
        _documents.TryGetValue(sourceId, out var entry) ? entry.Chunks : [];

    public Task<string?> GetFingerprintAsync(string sourceId, CancellationToken cancellationToken = default) =>
        Task.FromResult(_documents.TryGetValue(sourceId, out var entry) ? entry.Document.Fingerprint : null);

    public Task ReplaceDocumentAsync(DocumentRecord document, IReadOnlyList<EmbeddedChunk> chunks, CancellationToken cancellationToken = default)
    {
        _documents[document.SourceId] = (document, chunks.ToArray());
        return Task.CompletedTask;
    }
}
