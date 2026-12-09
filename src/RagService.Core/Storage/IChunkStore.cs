using RagService.Core.Chunking;

namespace RagService.Core.Storage;

/// <param name="Fingerprint">Hash of content + chunking config + embedding model; unchanged means "skip".</param>
public sealed record DocumentRecord(string SourceId, string Title, string Fingerprint, string EmbeddingModel);

public sealed record EmbeddedChunk(TextChunk Chunk, ReadOnlyMemory<float> Embedding);

public interface IChunkStore
{
    /// <summary>Fingerprint of the stored version of a document, or null if it was never ingested.</summary>
    Task<string?> GetFingerprintAsync(string sourceId, CancellationToken cancellationToken = default);

    /// <summary>Atomically replaces a document and all of its chunks.</summary>
    Task ReplaceDocumentAsync(DocumentRecord document, IReadOnlyList<EmbeddedChunk> chunks, CancellationToken cancellationToken = default);
}
