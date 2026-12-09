using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RagService.Core.Chunking;
using RagService.Core.Documents;
using RagService.Core.Embeddings;
using RagService.Core.Ingestion;
using RagService.Core.Storage;

namespace RagService.Tests.Ingestion;

public sealed class IngestionPipelineTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rag-ingest-").FullName;
    private readonly InMemoryChunkStore _store = new();
    private readonly CountingEmbeddingGenerator _embedder = new(new HashingEmbeddingGenerator(64));
    private readonly ChunkingOptions _chunking = new() { Strategy = ChunkingStrategy.Paragraph, ChunkSize = 200, ChunkOverlap = 20 };

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task Ingests_every_document_with_one_embedding_per_chunk()
    {
        Write("iade.md", "# İade Politikası\n\n" + Paragraphs(6));
        Write("alt/sss.txt", "Sık sorulan sorular.\n\n" + Paragraphs(3));

        var report = await Pipeline(batchSize: 4).RunAsync();

        Assert.Equal(2, report.DocumentsIngested);
        Assert.Equal(["alt/sss.txt", "iade.md"], _store.Documents.Select(d => d.SourceId).Order());
        Assert.Equal("İade Politikası", _store.Documents.Single(d => d.SourceId == "iade.md").Title);
        Assert.Equal("sss", _store.Documents.Single(d => d.SourceId == "alt/sss.txt").Title);

        var chunks = _store.ChunksOf("iade.md");
        Assert.True(chunks.Count > 1);
        Assert.All(chunks, c => Assert.Equal(64, c.Embedding.Length));
        Assert.Equal(Enumerable.Range(0, chunks.Count), chunks.Select(c => c.Chunk.Index));
        Assert.Equal(report.ChunksWritten, _embedder.Inputs);
        Assert.All(_embedder.BatchSizes, size => Assert.InRange(size, 1, 4));
    }

    [Fact]
    public async Task Second_run_skips_unchanged_documents_without_calling_the_embedder()
    {
        Write("iade.md", "# İade\n\n" + Paragraphs(4));
        await Pipeline().RunAsync();
        var callsAfterFirstRun = _embedder.Inputs;

        var report = await Pipeline().RunAsync();

        Assert.Equal(0, report.DocumentsIngested);
        Assert.Equal(1, report.DocumentsUnchanged);
        Assert.Equal(callsAfterFirstRun, _embedder.Inputs);
    }

    [Fact]
    public async Task Changed_content_or_chunking_config_triggers_reingestion()
    {
        Write("iade.md", "# İade\n\n" + Paragraphs(4));
        await Pipeline().RunAsync();

        Write("iade.md", "# İade\n\n" + Paragraphs(5));
        Assert.Equal(1, (await Pipeline().RunAsync()).DocumentsIngested);

        _chunking.ChunkSize = 120;
        var report = await Pipeline().RunAsync();
        Assert.Equal(1, report.DocumentsIngested);
        Assert.All(_store.ChunksOf("iade.md"), c => Assert.True(c.Chunk.Text.Length <= 120));
    }

    [Fact]
    public async Task Report_identifies_model_and_chunking_for_the_experiments_log()
    {
        Write("a.md", "Tek paragraf.");

        var report = await Pipeline().RunAsync();

        Assert.Equal("hashing/hashing-v1:64", report.EmbeddingModel);
        Assert.Equal("Paragraph:200:20", report.Chunking);
    }

    [Fact]
    public async Task Missing_document_folder_fails_loudly()
    {
        var loader = new FileSystemDocumentLoader(Options.Create(new DocumentSourceOptions { Path = Path.Combine(_folder, "yok") }));

        await Assert.ThrowsAsync<DirectoryNotFoundException>(async () =>
        {
            await foreach (var _ in loader.LoadAsync()) { }
        });
    }

    private IngestionPipeline Pipeline(int batchSize = 32) => new(
        new FileSystemDocumentLoader(Options.Create(new DocumentSourceOptions { Path = _folder })),
        _embedder,
        _store,
        Options.Create(_chunking),
        Options.Create(new IngestionOptions { EmbeddingBatchSize = batchSize }),
        NullLogger<IngestionPipeline>.Instance);

    private void Write(string relativePath, string content)
    {
        var path = Path.Combine(_folder, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static string Paragraphs(int count) => string.Join("\n\n",
        Enumerable.Range(0, count).Select(i => $"Madde {i}: bilet iadesi kalkıştan önce yapılır ve ücretin bir kısmı kesilebilir, ayrıntı {i}."));

    private sealed class CountingEmbeddingGenerator(IEmbeddingGenerator<string, Embedding<float>> inner)
        : DelegatingEmbeddingGenerator<string, Embedding<float>>(inner)
    {
        public int Inputs { get; private set; }
        public List<int> BatchSizes { get; } = [];

        public override Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
        {
            var list = values.ToList();
            Inputs += list.Count;
            BatchSizes.Add(list.Count);
            return base.GenerateAsync(list, options, cancellationToken);
        }
    }
}
