namespace RagService.Core.Chunking;

public interface ITextChunker
{
    IReadOnlyList<TextChunk> Chunk(string text);
}
