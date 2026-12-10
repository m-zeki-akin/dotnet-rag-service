namespace RagService.Core.Retrieval;

/// <summary>
/// A chunk returned by vector search. <see cref="ChunkId"/> is "sourceId#chunkIndex": stable across re-ingestion with the
/// same chunking config and readable in logs and eval results. <see cref="Score"/> is cosine similarity (1 = identical).
/// </summary>
public sealed record RetrievedChunk(
    string ChunkId,
    string SourceId,
    string Title,
    int ChunkIndex,
    string Text,
    int StartOffset,
    int EndOffset,
    double Score)
{
    public static string MakeId(string sourceId, int chunkIndex) => $"{sourceId}#{chunkIndex}";
}

public interface IChunkRetriever
{
    /// <summary>Nearest chunks to <paramref name="queryEmbedding"/> by cosine similarity, best first.</summary>
    Task<IReadOnlyList<RetrievedChunk>> SearchAsync(ReadOnlyMemory<float> queryEmbedding, int topK, CancellationToken cancellationToken = default);
}

public sealed class RetrievalOptions
{
    public const string SectionName = "Retrieval";

    /// <summary>Number of chunks given to the model as context.</summary>
    public int TopK { get; set; } = 5;

    /// <summary>
    /// Chunks below this cosine similarity are dropped; if none remain the question is refused without calling the model.
    /// 0 disables the filter. Tune it from eval score distributions, not by eye.
    /// </summary>
    public double MinScore { get; set; }
}
