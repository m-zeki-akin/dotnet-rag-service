namespace RagService.Core.Chunking;

public static class ChunkerFactory
{
    public static ITextChunker Create(ChunkingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        return options.Strategy switch
        {
            ChunkingStrategy.FixedSize => new FixedSizeChunker(options.ChunkSize, options.ChunkOverlap),
            ChunkingStrategy.Paragraph => new ParagraphChunker(options.ChunkSize, options.ChunkOverlap),
            _ => throw new ArgumentOutOfRangeException(nameof(options), options.Strategy, "Unknown chunking strategy."),
        };
    }
}
