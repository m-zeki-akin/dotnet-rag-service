using System.Collections.Concurrent;
using System.Numerics.Tensors;
using RagService.Core.Retrieval;

namespace RagService.Core.Storage;

/// <summary>Non-persistent store with brute-force cosine search, for tests and running without a database.</summary>
public sealed class InMemoryChunkStore : IChunkStore, IChunkRetriever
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

    public Task<IReadOnlyList<RetrievedChunk>> SearchAsync(ReadOnlyMemory<float> queryEmbedding, int topK, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<RetrievedChunk> results = _documents.Values
            .SelectMany(entry => entry.Chunks.Select(c => new RetrievedChunk(
                RetrievedChunk.MakeId(entry.Document.SourceId, c.Chunk.Index),
                entry.Document.SourceId,
                entry.Document.Title,
                c.Chunk.Index,
                c.Chunk.Text,
                c.Chunk.StartOffset,
                c.Chunk.EndOffset,
                Cosine(queryEmbedding.Span, c.Embedding.Span))))
            .OrderByDescending(r => r.Score)
            .ThenBy(r => r.ChunkId, StringComparer.Ordinal)
            .Take(topK)
            .ToArray();
        return Task.FromResult(results);
    }

    private static double Cosine(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var similarity = TensorPrimitives.CosineSimilarity(a, b);
        return float.IsNaN(similarity) ? 0 : similarity; // zero vectors
    }
}
