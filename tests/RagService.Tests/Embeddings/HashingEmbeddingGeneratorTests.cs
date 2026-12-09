using Microsoft.Extensions.AI;
using RagService.Core.Embeddings;

namespace RagService.Tests.Embeddings;

public class HashingEmbeddingGeneratorTests
{
    private readonly HashingEmbeddingGenerator _generator = new(256);

    [Fact]
    public async Task Same_text_gives_identical_unit_length_vectors()
    {
        var a = await _generator.GenerateVectorAsync("Bilet iadesi nasıl yapılır?");
        var b = await new HashingEmbeddingGenerator(256).GenerateVectorAsync("Bilet iadesi nasıl yapılır?");

        Assert.Equal(256, a.Length);
        Assert.True(a.Span.SequenceEqual(b.Span));
        Assert.Equal(1f, Norm(a), precision: 4);
    }

    [Fact]
    public async Task Lexically_related_text_is_closer_than_unrelated_text()
    {
        var query = await _generator.GenerateVectorAsync("biletimi iade etmek istiyorum");
        var related = await _generator.GenerateVectorAsync("Bilet iadesi kalkıştan önce yapılabilir.");
        var unrelated = await _generator.GenerateVectorAsync("Evcil hayvanlar taşıma çantasında seyahat eder.");

        Assert.True(Cosine(query, related) > Cosine(query, unrelated));
    }

    [Fact]
    public async Task Empty_text_gives_zero_vector_instead_of_nan()
    {
        var v = await _generator.GenerateVectorAsync("  ?! ");

        Assert.All(v.ToArray(), x => Assert.Equal(0f, x));
    }

    [Fact]
    public void Exposes_metadata_for_fingerprinting()
    {
        var metadata = _generator.GetService<EmbeddingGeneratorMetadata>();

        Assert.NotNull(metadata);
        Assert.Equal(HashingEmbeddingGenerator.ModelId, metadata.DefaultModelId);
        Assert.Equal(256, metadata.DefaultModelDimensions);
    }

    private static float Norm(ReadOnlyMemory<float> v) => MathF.Sqrt(v.ToArray().Sum(x => x * x));

    private static float Cosine(ReadOnlyMemory<float> a, ReadOnlyMemory<float> b) =>
        a.ToArray().Zip(b.ToArray(), (x, y) => x * y).Sum(); // inputs are unit length
}
