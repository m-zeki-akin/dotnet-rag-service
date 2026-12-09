using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OllamaSharp;
using RagService.Core.Chunking;
using RagService.Core.Documents;
using RagService.Core.Embeddings;
using RagService.Core.Ingestion;
using RagService.Core.Storage;
using RagService.Core.Storage.Postgres;

namespace RagService.Api;

public static class ServiceCollectionExtensions
{
    private const string OllamaHttpClient = "ollama";

    public static IServiceCollection AddRagIngestion(this IServiceCollection services, IConfiguration configuration, string contentRootPath)
    {
        // Relative document paths are resolved against the API's content root, not the shell's current directory.
        services.PostConfigure<DocumentSourceOptions>(o => o.Path = Path.GetFullPath(o.Path, contentRootPath));

        services.AddOptions<ChunkingOptions>()
            .Bind(configuration.GetSection(ChunkingOptions.SectionName))
            .Validate(IsValid, "Invalid Chunking options: need ChunkSize > 0 and 0 <= ChunkOverlap < ChunkSize.")
            .ValidateOnStart();
        services.AddOptions<DocumentSourceOptions>().Bind(configuration.GetSection(DocumentSourceOptions.SectionName));
        services.AddOptions<IngestionOptions>().Bind(configuration.GetSection(IngestionOptions.SectionName));
        services.AddOptions<EmbeddingOptions>()
            .Bind(configuration.GetSection(EmbeddingOptions.SectionName))
            .Validate(o => o.Dimensions > 0, "Embeddings:Dimensions must be positive.")
            .Validate(o => o.Provider != "Ollama" || !string.IsNullOrWhiteSpace(o.Model), "Embeddings:Model is required for Ollama (e.g. bge-m3).")
            .ValidateOnStart();

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IDocumentLoader, FileSystemDocumentLoader>();
        services.AddHttpClient(OllamaHttpClient, (sp, http) =>
        {
            var options = sp.GetRequiredService<IOptions<EmbeddingOptions>>().Value;
            http.BaseAddress = new Uri(options.Endpoint ?? throw new InvalidOperationException("Embeddings:Endpoint is required for Ollama."));
            http.Timeout = options.RequestTimeout;
        });
        services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<EmbeddingOptions>>().Value;
            var (inner, model) = options.Provider switch
            {
                "Ollama" => ((IEmbeddingGenerator<string, Embedding<float>>)new OllamaApiClient(
                    sp.GetRequiredService<IHttpClientFactory>().CreateClient(OllamaHttpClient),
                    options.Model!), options.Model!),
                "Hashing" => (new HashingEmbeddingGenerator(options.Dimensions), HashingEmbeddingGenerator.ModelId),
                _ => throw new InvalidOperationException(
                    $"Unknown Embeddings:Provider '{options.Provider}'. Supported: Ollama, Hashing."),
            };
            return new ValidatingEmbeddingGenerator(inner, options.Provider.ToLowerInvariant(), model, options.Dimensions);
        });

        var storage = configuration["Storage:Provider"] ?? "Postgres";
        switch (storage)
        {
            case "InMemory":
                services.AddSingleton<IChunkStore, InMemoryChunkStore>();
                break;
            case "Postgres":
                var connectionString = configuration.GetConnectionString("Rag")
                    ?? throw new InvalidOperationException("ConnectionStrings:Rag is required when Storage:Provider is Postgres.");
                services.AddDbContext<RagDbContext>(o => o.UseNpgsql(connectionString, npgsql => npgsql.UseVector()));
                services.AddScoped<IChunkStore, PgVectorChunkStore>();
                break;
            default:
                throw new InvalidOperationException($"Unknown Storage:Provider '{storage}'. Supported: Postgres, InMemory.");
        }

        services.AddScoped<IngestionPipeline>();
        return services;
    }

    /// <summary>
    /// Interim schema bootstrap for local development (Storage:EnsureCreated=true). EnsureCreated does not alter an
    /// existing schema, so it will be replaced by EF migrations once the embedding model/dimension is settled.
    /// </summary>
    public static async Task EnsureStorageCreatedAsync(this IServiceProvider services, IConfiguration configuration, CancellationToken cancellationToken)
    {
        if (!configuration.GetValue<bool>("Storage:EnsureCreated"))
            return;
        var db = services.GetService<RagDbContext>();
        if (db is not null)
            await db.Database.EnsureCreatedAsync(cancellationToken);
    }

    private static bool IsValid(ChunkingOptions options)
    {
        try
        {
            options.Validate();
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }
}
