using System.Globalization;
using System.Text;
using Microsoft.Extensions.AI;

namespace RagService.Core.Embeddings;

/// <summary>
/// Deterministic, offline "embedding" based on the hashing trick: each word (and its 4-character prefix, a crude
/// stem for Turkish suffixes) is hashed into one of <c>dimensions</c> buckets and the vector is L2-normalised.
/// It captures lexical overlap only, not meaning, so it is a stand-in for development and tests, never a
/// quality baseline for the eval suite.
/// </summary>
public sealed class HashingEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    public const string ModelId = "hashing-v1";
    private const int PrefixLength = 4;
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    private readonly int _dimensions;
    private readonly EmbeddingGeneratorMetadata _metadata;

    public HashingEmbeddingGenerator(int dimensions)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(dimensions, 8);
        _dimensions = dimensions;
        _metadata = new EmbeddingGeneratorMetadata("hashing", providerUri: null, ModelId, dimensions);
    }

    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(values);
        var result = new GeneratedEmbeddings<Embedding<float>>();
        foreach (var value in values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            result.Add(new Embedding<float>(Embed(value)) { ModelId = ModelId, CreatedAt = DateTimeOffset.UtcNow });
        }
        return Task.FromResult(result);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(_metadata) ? _metadata
        : serviceKey is null && serviceType.IsInstanceOfType(this) ? this
        : null;

    public void Dispose() { }

    private float[] Embed(string text)
    {
        var vector = new float[_dimensions];
        foreach (var token in Tokens(text))
        {
            Add(vector, token);
            if (token.Length >= PrefixLength)
                Add(vector, "prefix:" + token[..PrefixLength]); // namespaced so "iade" the word != "iade" the prefix
        }

        var norm = MathF.Sqrt(vector.Sum(v => v * v));
        if (norm > 0)
        {
            for (var i = 0; i < vector.Length; i++)
                vector[i] /= norm;
        }
        return vector;
    }

    private void Add(float[] vector, string token)
    {
        var hash = Fnv1a64(token);
        var bucket = (int)(hash % (ulong)_dimensions);
        vector[bucket] += (hash >> 63) == 0 ? 1f : -1f;
    }

    private static IEnumerable<string> Tokens(string text)
    {
        var sb = new StringBuilder();
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(char.ToLower(ch, Turkish));
            }
            else if (sb.Length > 0)
            {
                yield return sb.ToString();
                sb.Clear();
            }
        }
        if (sb.Length > 0)
            yield return sb.ToString();
    }

    /// <summary>Stable across processes, unlike <see cref="string.GetHashCode()"/>.</summary>
    private static ulong Fnv1a64(string s)
    {
        var hash = 14695981039346656037UL;
        foreach (var b in Encoding.UTF8.GetBytes(s))
        {
            hash ^= b;
            hash *= 1099511628211UL;
        }
        return hash;
    }
}
