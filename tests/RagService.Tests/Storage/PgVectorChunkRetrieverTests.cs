using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Pgvector;
using RagService.Core.Embeddings;
using RagService.Core.Storage.Postgres;

namespace RagService.Tests.Storage;

/// <summary>Translates the search query to SQL without a database, to catch EF/pgvector translation problems early.</summary>
public class PgVectorChunkRetrieverTests
{
    [Fact]
    public void Search_translates_to_cosine_distance_ordering_with_a_limit()
    {
        var options = new DbContextOptionsBuilder<RagDbContext>()
            .UseNpgsql("Host=localhost;Database=unused", npgsql => npgsql.UseVector())
            .Options;
        using var db = new RagDbContext(options, Options.Create(new EmbeddingOptions { Dimensions = 4 }));

        var sql = new PgVectorChunkRetriever(db).BuildQuery(new Vector(new float[] { 1, 0, 0, 0 }), 5).ToQueryString();

        Assert.Contains("<=>", sql);
        Assert.Contains("ORDER BY", sql);
        Assert.Contains("LIMIT", sql);
        Assert.Contains("JOIN documents", sql);
    }
}
