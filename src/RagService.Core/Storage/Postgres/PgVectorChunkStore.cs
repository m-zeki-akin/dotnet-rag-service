using Microsoft.EntityFrameworkCore;
using Pgvector;

namespace RagService.Core.Storage.Postgres;

public sealed class PgVectorChunkStore(RagDbContext db, TimeProvider timeProvider) : IChunkStore
{
    public Task<string?> GetFingerprintAsync(string sourceId, CancellationToken cancellationToken = default) =>
        db.Documents.AsNoTracking()
            .Where(d => d.SourceId == sourceId)
            .Select(d => d.Fingerprint)
            .SingleOrDefaultAsync(cancellationToken);

    public async Task ReplaceDocumentAsync(DocumentRecord document, IReadOnlyList<EmbeddedChunk> chunks, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var entity = await db.Documents.SingleOrDefaultAsync(d => d.SourceId == document.SourceId, cancellationToken);
        if (entity is null)
        {
            entity = new DocumentEntity
            {
                SourceId = document.SourceId,
                Title = document.Title,
                Fingerprint = document.Fingerprint,
                EmbeddingModel = document.EmbeddingModel,
            };
            db.Documents.Add(entity);
        }
        else
        {
            await db.Chunks.Where(c => c.DocumentId == entity.Id).ExecuteDeleteAsync(cancellationToken);
            entity.Title = document.Title;
            entity.Fingerprint = document.Fingerprint;
            entity.EmbeddingModel = document.EmbeddingModel;
        }

        entity.IngestedAt = timeProvider.GetUtcNow();
        entity.Chunks.AddRange(chunks.Select(c => new ChunkEntity
        {
            ChunkIndex = c.Chunk.Index,
            Text = c.Chunk.Text,
            StartOffset = c.Chunk.StartOffset,
            EndOffset = c.Chunk.EndOffset,
            Embedding = new Vector(c.Embedding),
        }));

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        db.ChangeTracker.Clear();
    }
}
