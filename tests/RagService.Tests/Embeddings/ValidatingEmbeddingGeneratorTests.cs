using Microsoft.Extensions.AI;
using RagService.Core.Embeddings;

namespace RagService.Tests.Embeddings;

public class ValidatingEmbeddingGeneratorTests
{
    [Fact]
    public async Task Passes_through_vectors_of_the_configured_dimension()
    {
        using var generator = new ValidatingEmbeddingGenerator(new HashingEmbeddingGenerator(64), "hashing", "hashing-v1", 64);

        var result = await generator.GenerateAsync(["bir", "iki"]);

        Assert.Equal(2, result.Count);
        Assert.All(result, e => Assert.Equal(64, e.Vector.Length));
    }

    [Fact]
    public async Task Fails_fast_when_the_model_returns_a_different_dimension()
    {
        using var generator = new ValidatingEmbeddingGenerator(new HashingEmbeddingGenerator(768), "ollama", "bge-m3", 1024);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => generator.GenerateAsync(["metin"]));

        Assert.Contains("768-dimensional", ex.Message);
        Assert.Contains("Embeddings:Dimensions is 1024", ex.Message);
    }

    [Fact]
    public void Reports_configured_metadata_instead_of_the_inner_clients()
    {
        using var generator = new ValidatingEmbeddingGenerator(new HashingEmbeddingGenerator(32), "ollama", "bge-m3", 32);

        var metadata = generator.GetService<EmbeddingGeneratorMetadata>();

        Assert.NotNull(metadata);
        Assert.Equal("ollama", metadata.ProviderName);
        Assert.Equal("bge-m3", metadata.DefaultModelId);
        Assert.Equal(32, metadata.DefaultModelDimensions);
    }
}
