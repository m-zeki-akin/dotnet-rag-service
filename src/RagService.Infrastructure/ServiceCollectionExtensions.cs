using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OllamaSharp;
using OllamaSharp.Models;
using RagService.Core.Agent;
using RagService.Core.Answering;
using RagService.Core.Chunking;
using RagService.Core.Documents;
using RagService.Core.Embeddings;
using RagService.Core.Ingestion;
using RagService.Core.Retrieval;
using RagService.Core.Storage;
using RagService.Core.Storage.Postgres;

namespace RagService.Infrastructure;

public sealed class ChatModelOptions
{
    public const string SectionName = "Chat";

    /// <summary>"Ollama" (local model server). Other providers plug in behind the same <c>IChatClient</c>.</summary>
    public string Provider { get; set; } = "Ollama";

    public string Model { get; set; } = "qwen2.5:14b";

    public string Endpoint { get; set; } = "http://localhost:11434";

    /// <summary>
    /// Ollama's context window (num_ctx). Set explicitly: when a prompt is longer than the window Ollama silently drops
    /// its beginning, which is where the system prompt is.
    /// </summary>
    public int ContextWindow { get; set; } = 8192;

    /// <summary>Generation is much slower than embedding, and the first call also loads the model into GPU memory.</summary>
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromMinutes(5);
}

public static class ServiceCollectionExtensions
{
    private const string OllamaEmbeddingHttpClient = "ollama-embeddings";
    private const string OllamaChatHttpClient = "ollama-chat";

    /// <summary>Registers ingestion, retrieval and answering. Shared by the API and the eval runner.</summary>
    public static IServiceCollection AddRagServices(this IServiceCollection services, IConfiguration configuration, string contentRootPath)
    {
        // Relative document paths are resolved against the host's content root, not the shell's current directory.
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
        services.AddOptions<RetrievalOptions>()
            .Bind(configuration.GetSection(RetrievalOptions.SectionName))
            .Validate(o => o.TopK is > 0 and <= 50, "Retrieval:TopK must be between 1 and 50.")
            .ValidateOnStart();
        services.AddOptions<AnswerOptions>().Bind(configuration.GetSection(AnswerOptions.SectionName));
        services.AddOptions<ChatModelOptions>().Bind(configuration.GetSection(ChatModelOptions.SectionName));

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IDocumentLoader, FileSystemDocumentLoader>();
        AddEmbeddings(services);
        AddChat(services);
        AddStorage(services, configuration);

        services.AddOptions<AgentOptions>().Bind(configuration.GetSection(AgentOptions.SectionName));
        services.AddSingleton<ITripRepository, FakeTripRepository>();

        services.AddScoped<IngestionPipeline>();
        services.AddScoped<AskService>();
        services.AddScoped<AgentService>();
        return services;
    }

    /// <summary>
    /// Interim schema bootstrap for local development (Storage:EnsureCreated=true). EnsureCreated does not alter an
    /// existing schema; after a schema change, drop the database volume (not the Ollama one) and re-ingest.
    /// </summary>
    public static async Task EnsureStorageCreatedAsync(this IServiceProvider services, IConfiguration configuration, CancellationToken cancellationToken)
    {
        if (!configuration.GetValue<bool>("Storage:EnsureCreated"))
            return;
        var db = services.GetService<RagDbContext>();
        if (db is not null)
            await db.Database.EnsureCreatedAsync(cancellationToken);
    }

    private static void AddEmbeddings(IServiceCollection services)
    {
        services.AddHttpClient(OllamaEmbeddingHttpClient, (sp, http) =>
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
                    sp.GetRequiredService<IHttpClientFactory>().CreateClient(OllamaEmbeddingHttpClient),
                    options.Model!), options.Model!),
                "Hashing" => (new HashingEmbeddingGenerator(options.Dimensions), HashingEmbeddingGenerator.ModelId),
                _ => throw new InvalidOperationException(
                    $"Unknown Embeddings:Provider '{options.Provider}'. Supported: Ollama, Hashing."),
            };
            return new ValidatingEmbeddingGenerator(inner, options.Provider.ToLowerInvariant(), model, options.Dimensions);
        });
    }

    private static void AddChat(IServiceCollection services)
    {
        services.AddHttpClient(OllamaChatHttpClient, (sp, http) =>
        {
            var options = sp.GetRequiredService<IOptions<ChatModelOptions>>().Value;
            http.BaseAddress = new Uri(options.Endpoint);
            http.Timeout = options.RequestTimeout;
        });
        services.AddSingleton<IChatClient>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<ChatModelOptions>>().Value;
            if (options.Provider != "Ollama")
                throw new InvalidOperationException($"Unknown Chat:Provider '{options.Provider}'. Supported: Ollama.");

            IChatClient ollama = new OllamaApiClient(
                sp.GetRequiredService<IHttpClientFactory>().CreateClient(OllamaChatHttpClient), options.Model);
            return new ChatClientBuilder(ollama)
                .ConfigureOptions(o => o.AddOllamaOption(OllamaOption.NumCtx, options.ContextWindow))
                .Build(sp);
        });
    }

    private static void AddStorage(IServiceCollection services, IConfiguration configuration)
    {
        var storage = configuration["Storage:Provider"] ?? "Postgres";
        switch (storage)
        {
            case "InMemory":
                services.AddSingleton<InMemoryChunkStore>();
                services.AddSingleton<IChunkStore>(sp => sp.GetRequiredService<InMemoryChunkStore>());
                services.AddSingleton<IChunkRetriever>(sp => sp.GetRequiredService<InMemoryChunkStore>());
                break;
            case "Postgres":
                var connectionString = configuration.GetConnectionString("Rag")
                    ?? throw new InvalidOperationException("ConnectionStrings:Rag is required when Storage:Provider is Postgres.");
                services.AddDbContext<RagDbContext>(o => o.UseNpgsql(connectionString, npgsql => npgsql.UseVector()));
                services.AddScoped<IChunkStore, PgVectorChunkStore>();
                services.AddScoped<IChunkRetriever, PgVectorChunkRetriever>();
                break;
            default:
                throw new InvalidOperationException($"Unknown Storage:Provider '{storage}'. Supported: Postgres, InMemory.");
        }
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
