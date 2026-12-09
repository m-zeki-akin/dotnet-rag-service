using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Pgvector;
using RagService.Core.Embeddings;

namespace RagService.Core.Storage.Postgres;

public sealed class DocumentEntity
{
    public long Id { get; set; }
    public required string SourceId { get; set; }
    public required string Title { get; set; }
    public required string Fingerprint { get; set; }
    public required string EmbeddingModel { get; set; }
    public DateTimeOffset IngestedAt { get; set; }
    public List<ChunkEntity> Chunks { get; set; } = [];
}

public sealed class ChunkEntity
{
    public long Id { get; set; }
    public long DocumentId { get; set; }
    public DocumentEntity Document { get; set; } = null!;
    public int ChunkIndex { get; set; }
    public required string Text { get; set; }
    public int StartOffset { get; set; }
    public int EndOffset { get; set; }
    public required Vector Embedding { get; set; }
}

public sealed class RagDbContext(DbContextOptions<RagDbContext> options, IOptions<EmbeddingOptions> embeddingOptions)
    : DbContext(options)
{
    public DbSet<DocumentEntity> Documents => Set<DocumentEntity>();
    public DbSet<ChunkEntity> Chunks => Set<ChunkEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("vector");

        modelBuilder.Entity<DocumentEntity>(e =>
        {
            e.ToTable("documents");
            e.HasIndex(d => d.SourceId).IsUnique();
            e.Property(d => d.Fingerprint).HasMaxLength(64);
            e.HasMany(d => d.Chunks).WithOne(c => c.Document).HasForeignKey(c => c.DocumentId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ChunkEntity>(e =>
        {
            e.ToTable("chunks");
            e.HasIndex(c => new { c.DocumentId, c.ChunkIndex }).IsUnique();
            // Dimension comes from config: it must equal the embedding model's output size.
            e.Property(c => c.Embedding).HasColumnType($"vector({embeddingOptions.Value.Dimensions})");
            // HNSW = approximate nearest-neighbour index; cosine distance matches how embeddings are compared.
            e.HasIndex(c => c.Embedding).HasMethod("hnsw").HasOperators("vector_cosine_ops");
        });
    }
}
