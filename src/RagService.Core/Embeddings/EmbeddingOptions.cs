namespace RagService.Core.Embeddings;

public sealed class EmbeddingOptions
{
    public const string SectionName = "Embeddings";

    /// <summary>
    /// Which embedding backend to use: "Ollama" (local model server) or "Hashing", a deterministic offline
    /// stand-in (no model, no key) for development and tests. Every provider sits behind the same
    /// <c>IEmbeddingGenerator</c> seam.
    /// </summary>
    public string Provider { get; set; } = "Ollama";

    /// <summary>Model name as the provider knows it, e.g. "bge-m3" for Ollama. Ignored by Hashing.</summary>
    public string? Model { get; set; } = "bge-m3";

    /// <summary>Provider base address. Ollama listens on http://localhost:11434 by default.</summary>
    public string? Endpoint { get; set; } = "http://localhost:11434";

    /// <summary>
    /// Vector length. Must match the model's output (bge-m3: 1024) and fixes the pgvector column type
    /// (<c>vector(N)</c>), so changing it requires a schema change and a full re-ingest.
    /// </summary>
    public int Dimensions { get; set; } = 1024;

    /// <summary>Per-request timeout. The first call after start-up also loads the model into memory, so keep it generous.</summary>
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromMinutes(2);
}
