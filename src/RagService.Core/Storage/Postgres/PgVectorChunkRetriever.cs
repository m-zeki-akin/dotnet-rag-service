using Microsoft.EntityFrameworkCore;
using Pgvector;
using Pgvector.EntityFrameworkCore;
using RagService.Core.Retrieval;

namespace RagService.Core.Storage.Postgres;

/// <summary>
/// Nearest-neighbour search with pgvector's cosine distance operator (<c>&lt;=&gt;</c>), served by the HNSW index.
/// Similarity is reported as <c>1 - distance</c>.
/// </summary>
public sealed class PgVectorChunkRetriever(RagDbContext db) : IChunkRetriever
{
    public async Task<IReadOnlyList<RetrievedChunk>> SearchAsync(ReadOnlyMemory<float> queryEmbedding, int topK, CancellationToken cancellationToken = default)
    {
        var rows = await BuildQuery(new Vector(queryEmbedding), topK).ToListAsync(cancellationToken);
        return rows.Select(r => new RetrievedChunk(
                RetrievedChunk.MakeId(r.SourceId, r.ChunkIndex),
                r.SourceId, r.Title, r.ChunkIndex, r.Text, r.StartOffset, r.EndOffset, 1 - r.Distance))
            .ToArray();
    }

    internal IQueryable<Row> BuildQuery(Vector query, int topK) =>
        db.Chunks.AsNoTracking()
            .OrderBy(c => c.Embedding.CosineDistance(query))
            .Take(topK)
            .Select(c => new Row(
                c.Document.SourceId,
                c.Document.Title,
                c.ChunkIndex,
                c.Text,
                c.StartOffset,
                c.EndOffset,
                c.Embedding.CosineDistance(query)));

    internal sealed record Row(string SourceId, string Title, int ChunkIndex, string Text, int StartOffset, int EndOffset, double Distance);
}
