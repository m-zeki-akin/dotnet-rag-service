using Microsoft.Extensions.AI;

namespace RagService.Core.Embeddings;

/// <summary>
/// Wraps any provider's embedding generator to (1) fail fast when the model returns vectors of a different length
/// than configured — otherwise the mismatch only surfaces as a database error, or worse, a silently wrong index —
/// and (2) report provider/model/dimensions from configuration, so ingestion fingerprints are identical whatever
/// metadata the underlying client exposes.
/// </summary>
public sealed class ValidatingEmbeddingGenerator(
    IEmbeddingGenerator<string, Embedding<float>> inner,
    string providerName,
    string modelId,
    int dimensions)
    : DelegatingEmbeddingGenerator<string, Embedding<float>>(inner)
{
    private readonly EmbeddingGeneratorMetadata _metadata = new(providerName, providerUri: null, modelId, dimensions);

    public override async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var inputs = values as IReadOnlyCollection<string> ?? values.ToList();
        var result = await base.GenerateAsync(inputs, options, cancellationToken);

        if (result.Count != inputs.Count)
            throw new InvalidOperationException(
                $"Embedding model '{modelId}' returned {result.Count} vectors for {inputs.Count} inputs.");

        foreach (var embedding in result)
        {
            if (embedding.Vector.Length != dimensions)
                throw new InvalidOperationException(
                    $"Embedding model '{modelId}' returned {embedding.Vector.Length}-dimensional vectors but " +
                    $"Embeddings:Dimensions is {dimensions}. Set Embeddings:Dimensions to the model's output size " +
                    "(this changes the vector column, so the schema must be recreated and documents re-ingested).");
        }

        return result;
    }

    public override object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType == typeof(EmbeddingGeneratorMetadata)
            ? _metadata
            : base.GetService(serviceType, serviceKey);
}
