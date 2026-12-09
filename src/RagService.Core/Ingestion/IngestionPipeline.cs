using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RagService.Core.Chunking;
using RagService.Core.Documents;
using RagService.Core.Storage;

namespace RagService.Core.Ingestion;

public sealed class IngestionOptions
{
    public const string SectionName = "Ingestion";

    /// <summary>Chunks sent per embedding request. Providers cap batch size and payload, so keep this modest.</summary>
    public int EmbeddingBatchSize { get; set; } = 32;
}

[JsonConverter(typeof(JsonStringEnumConverter<DocumentIngestionStatus>))]
public enum DocumentIngestionStatus { Ingested, Unchanged }

public sealed record DocumentIngestionResult(string SourceId, DocumentIngestionStatus Status, int ChunkCount);

public sealed record IngestionReport(
    string EmbeddingModel,
    string Chunking,
    IReadOnlyList<DocumentIngestionResult> Documents,
    TimeSpan Elapsed)
{
    public int DocumentsIngested => Documents.Count(d => d.Status == DocumentIngestionStatus.Ingested);
    public int DocumentsUnchanged => Documents.Count(d => d.Status == DocumentIngestionStatus.Unchanged);
    public int ChunksWritten => Documents.Where(d => d.Status == DocumentIngestionStatus.Ingested).Sum(d => d.ChunkCount);
}

/// <summary>
/// load → chunk → embed → store. Idempotent: a document is re-processed only when its fingerprint
/// (content + chunking config + embedding model) differs from the stored one.
/// </summary>
public sealed class IngestionPipeline(
    IDocumentLoader loader,
    IEmbeddingGenerator<string, Embedding<float>> embedder,
    IChunkStore store,
    IOptions<ChunkingOptions> chunkingOptions,
    IOptions<IngestionOptions> ingestionOptions,
    ILogger<IngestionPipeline> logger)
{
    public async Task<IngestionReport> RunAsync(CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        var chunking = chunkingOptions.Value;
        var chunker = ChunkerFactory.Create(chunking);
        var batchSize = Math.Max(1, ingestionOptions.Value.EmbeddingBatchSize);
        var model = DescribeModel(embedder);
        var results = new List<DocumentIngestionResult>();

        await foreach (var document in loader.LoadAsync(cancellationToken))
        {
            var fingerprint = Fingerprint(document.Content, chunking.ToString(), model);
            if (await store.GetFingerprintAsync(document.SourceId, cancellationToken) == fingerprint)
            {
                logger.LogDebug("Skipping unchanged document {SourceId}", document.SourceId);
                results.Add(new DocumentIngestionResult(document.SourceId, DocumentIngestionStatus.Unchanged, 0));
                continue;
            }

            var chunks = chunker.Chunk(document.Content);
            var embedded = new List<EmbeddedChunk>(chunks.Count);
            foreach (var batch in chunks.Chunk(batchSize))
            {
                var embeddings = await embedder.GenerateAsync(batch.Select(c => c.Text), cancellationToken: cancellationToken);
                if (embeddings.Count != batch.Length)
                    throw new InvalidOperationException(
                        $"Embedding provider returned {embeddings.Count} vectors for {batch.Length} inputs ({document.SourceId}).");
                embedded.AddRange(batch.Zip(embeddings, (chunk, e) => new EmbeddedChunk(chunk, e.Vector)));
            }

            await store.ReplaceDocumentAsync(
                new DocumentRecord(document.SourceId, document.Title, fingerprint, model), embedded, cancellationToken);

            logger.LogInformation("Ingested {SourceId}: {ChunkCount} chunks", document.SourceId, embedded.Count);
            results.Add(new DocumentIngestionResult(document.SourceId, DocumentIngestionStatus.Ingested, embedded.Count));
        }

        var report = new IngestionReport(model, chunking.ToString(), results, stopwatch.Elapsed);
        logger.LogInformation(
            "Ingestion finished in {ElapsedMs} ms: {Ingested} ingested, {Unchanged} unchanged, {Chunks} chunks (model {Model}, chunking {Chunking})",
            (long)report.Elapsed.TotalMilliseconds, report.DocumentsIngested, report.DocumentsUnchanged,
            report.ChunksWritten, model, report.Chunking);
        return report;
    }

    private static string DescribeModel(IEmbeddingGenerator<string, Embedding<float>> generator)
    {
        var metadata = generator.GetService<EmbeddingGeneratorMetadata>();
        return $"{metadata?.ProviderName ?? "unknown"}/{metadata?.DefaultModelId ?? "unknown"}:{metadata?.DefaultModelDimensions?.ToString() ?? "?"}";
    }

    internal static string Fingerprint(string content, string chunking, string model)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{model}\n{chunking}\n{content}"));
        return Convert.ToHexStringLower(bytes);
    }
}
