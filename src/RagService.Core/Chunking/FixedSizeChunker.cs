namespace RagService.Core.Chunking;

/// <summary>
/// Splits text into windows of at most <c>chunkSize</c> characters. A window prefers to end on whitespace
/// (searched in its second half) so words are not cut, and the next window starts <c>overlap</c> characters
/// earlier, snapped forward to a word start. Chunk text is trimmed; offsets always point at the trimmed span.
/// </summary>
public sealed class FixedSizeChunker : ITextChunker
{
    private readonly int _chunkSize;
    private readonly int _overlap;

    public FixedSizeChunker(int chunkSize, int overlap)
    {
        new ChunkingOptions { ChunkSize = chunkSize, ChunkOverlap = overlap }.Validate();
        _chunkSize = chunkSize;
        _overlap = overlap;
    }

    public IReadOnlyList<TextChunk> Chunk(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var chunks = new List<TextChunk>();
        foreach (var (start, end) in Windows(text, 0, text.Length, _chunkSize, _overlap))
            chunks.Add(new TextChunk(chunks.Count, text[start..end], start, end));
        return chunks;
    }

    /// <summary>Yields trimmed, non-empty spans within <c>[start, end)</c> of <paramref name="text"/>.</summary>
    internal static IEnumerable<(int Start, int End)> Windows(string text, int start, int end, int chunkSize, int overlap)
    {
        var pos = SkipWhitespace(text, start, end);
        while (pos < end)
        {
            var windowEnd = Math.Min(pos + chunkSize, end);
            if (windowEnd < end)
            {
                var breakAt = LastWhitespace(text, from: windowEnd, downTo: pos + chunkSize / 2);
                if (breakAt > pos)
                    windowEnd = breakAt;
            }

            var (s, e) = Trim(text, pos, windowEnd);
            if (e > s)
                yield return (s, e);

            if (windowEnd >= end)
                yield break;

            var next = windowEnd - overlap;
            if (overlap > 0)
                next = SnapToWordStart(text, next, windowEnd);
            if (next <= pos)
                next = windowEnd; // guarantee progress; drops overlap for this step only

            pos = SkipWhitespace(text, next, end);
        }
    }

    private static int LastWhitespace(string text, int from, int downTo)
    {
        for (var i = from; i >= downTo; i--)
        {
            if (char.IsWhiteSpace(text[i]))
                return i;
        }
        return -1;
    }

    private static int SnapToWordStart(string text, int index, int limit)
    {
        if (index <= 0 || char.IsWhiteSpace(text[index - 1]))
            return index;
        for (var i = index; i < limit; i++)
        {
            if (char.IsWhiteSpace(text[i]))
                return i + 1;
        }
        return index; // no word boundary inside the overlap: start mid-word rather than lose the overlap
    }

    private static int SkipWhitespace(string text, int index, int end)
    {
        while (index < end && char.IsWhiteSpace(text[index]))
            index++;
        return index;
    }

    private static (int Start, int End) Trim(string text, int start, int end)
    {
        start = SkipWhitespace(text, start, end);
        while (end > start && char.IsWhiteSpace(text[end - 1]))
            end--;
        return (start, end);
    }
}
