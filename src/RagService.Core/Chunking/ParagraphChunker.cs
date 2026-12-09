using System.Text.RegularExpressions;

namespace RagService.Core.Chunking;

/// <summary>
/// Splits on blank lines and greedily packs consecutive paragraphs into chunks of at most <c>chunkSize</c>
/// characters, so a chunk usually holds complete thoughts. A paragraph longer than <c>chunkSize</c> is split
/// with <see cref="FixedSizeChunker"/> windows (with overlap). Packed paragraphs do not overlap.
/// </summary>
public sealed partial class ParagraphChunker : ITextChunker
{
    private readonly int _chunkSize;
    private readonly int _overlap;

    public ParagraphChunker(int chunkSize, int overlap)
    {
        new ChunkingOptions { ChunkSize = chunkSize, ChunkOverlap = overlap }.Validate();
        _chunkSize = chunkSize;
        _overlap = overlap;
    }

    public IReadOnlyList<TextChunk> Chunk(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var chunks = new List<TextChunk>();

        int? groupStart = null;
        var groupEnd = 0;

        void Emit(int start, int end) => chunks.Add(new TextChunk(chunks.Count, text[start..end], start, end));

        foreach (var (start, end) in Paragraphs(text))
        {
            if (groupStart is { } gs && end - gs <= _chunkSize)
            {
                groupEnd = end;
                continue;
            }

            if (groupStart is { } flushStart)
            {
                Emit(flushStart, groupEnd);
                groupStart = null;
            }

            if (end - start > _chunkSize)
            {
                foreach (var (ws, we) in FixedSizeChunker.Windows(text, start, end, _chunkSize, _overlap))
                    Emit(ws, we);
            }
            else
            {
                groupStart = start;
                groupEnd = end;
            }
        }

        if (groupStart is { } last)
            Emit(last, groupEnd);

        return chunks;
    }

    /// <summary>Trimmed, non-empty paragraph spans separated by one or more blank lines.</summary>
    private static IEnumerable<(int Start, int End)> Paragraphs(string text)
    {
        var pos = 0;
        foreach (Match separator in BlankLines().Matches(text))
        {
            if (Trimmed(text, pos, separator.Index) is { } span)
                yield return span;
            pos = separator.Index + separator.Length;
        }
        if (Trimmed(text, pos, text.Length) is { } tail)
            yield return tail;
    }

    private static (int, int)? Trimmed(string text, int start, int end)
    {
        while (start < end && char.IsWhiteSpace(text[start])) start++;
        while (end > start && char.IsWhiteSpace(text[end - 1])) end--;
        return end > start ? (start, end) : null;
    }

    [GeneratedRegex(@"\r?\n[ \t]*(?:\r?\n[ \t]*)+")]
    private static partial Regex BlankLines();
}
