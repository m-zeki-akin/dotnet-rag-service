namespace RagService.Core.Chunking;

public enum ChunkingStrategy
{
    /// <summary>Fixed-size character windows with overlap, breaking on whitespace where possible.</summary>
    FixedSize,

    /// <summary>Packs whole paragraphs up to <see cref="ChunkingOptions.ChunkSize"/>; oversize paragraphs fall back to fixed-size.</summary>
    Paragraph,
}

/// <summary>
/// Chunking configuration. Sizes are in characters (not tokens) for now: simple, deterministic and
/// provider-independent. Switching to token-based sizing is a candidate experiment for docs/experiments.md.
/// </summary>
public sealed class ChunkingOptions
{
    public const string SectionName = "Chunking";

    public ChunkingStrategy Strategy { get; set; } = ChunkingStrategy.Paragraph;

    /// <summary>Maximum chunk length in characters.</summary>
    public int ChunkSize { get; set; } = 800;

    /// <summary>Characters shared between consecutive fixed-size windows. Ignored between packed paragraphs.</summary>
    public int ChunkOverlap { get; set; } = 100;

    public void Validate()
    {
        if (ChunkSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(ChunkSize), ChunkSize, "ChunkSize must be positive.");
        if (ChunkOverlap < 0 || ChunkOverlap >= ChunkSize)
            throw new ArgumentOutOfRangeException(nameof(ChunkOverlap), ChunkOverlap, "ChunkOverlap must be in [0, ChunkSize).");
    }

    /// <summary>Stable textual form, used in ingestion fingerprints so a config change triggers re-ingestion.</summary>
    public override string ToString() => $"{Strategy}:{ChunkSize}:{ChunkOverlap}";
}
