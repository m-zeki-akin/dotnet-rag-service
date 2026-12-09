namespace RagService.Core.Documents;

/// <param name="SourceId">Stable identifier used for citations and idempotent re-ingestion (e.g. relative file path).</param>
public sealed record SourceDocument(string SourceId, string Title, string Content);

public interface IDocumentLoader
{
    IAsyncEnumerable<SourceDocument> LoadAsync(CancellationToken cancellationToken = default);
}
