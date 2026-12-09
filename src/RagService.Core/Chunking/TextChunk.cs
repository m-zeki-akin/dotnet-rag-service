namespace RagService.Core.Chunking;

/// <summary>
/// A slice of a source document. <see cref="StartOffset"/>/<see cref="EndOffset"/> index into the original
/// document text (end exclusive), so citations can point back to the exact source span.
/// </summary>
public sealed record TextChunk(int Index, string Text, int StartOffset, int EndOffset);
