using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RagService.Core.Embeddings;
using RagService.Core.Storage.Postgres;

namespace RagService.Tests.Storage;

/// <summary>
/// Builds the EF model and DDL without a database connection, so the pgvector mapping (EF plugin, column type,
/// HNSW index) is checked even when Docker is not running.
/// </summary>
public class RagDbContextModelTests
{
    [Fact]
    public void Create_script_maps_embeddings_to_pgvector_with_configured_dimension_and_hnsw_index()
    {
        var options = new DbContextOptionsBuilder<RagDbContext>()
            .UseNpgsql("Host=localhost;Database=unused", npgsql => npgsql.UseVector())
            .Options;
        using var db = new RagDbContext(options, Options.Create(new EmbeddingOptions { Dimensions = 384 }));

        var script = db.Database.GenerateCreateScript();

        Assert.Contains("CREATE EXTENSION IF NOT EXISTS vector", script);
        Assert.Contains("vector(384)", script);
        Assert.Contains("USING hnsw", script);
        Assert.Contains("vector_cosine_ops", script);
        Assert.Contains("CREATE UNIQUE INDEX \"IX_documents_SourceId\"", script);
    }
}
