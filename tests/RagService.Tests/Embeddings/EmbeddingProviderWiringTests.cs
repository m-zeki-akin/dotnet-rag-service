using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OllamaSharp;
using RagService.Infrastructure;
using RagService.Core.Embeddings;

namespace RagService.Tests.Embeddings;

/// <summary>
/// Checks provider selection and the Ollama wire format without a running Ollama: the HTTP layer is stubbed,
/// so these tests pin down what we send (model, inputs) and how the response is parsed.
/// </summary>
public class EmbeddingProviderWiringTests
{
    [Theory]
    [InlineData("Ollama", "ollama", "bge-m3", 1024)]
    [InlineData("Hashing", "hashing", HashingEmbeddingGenerator.ModelId, 1024)]
    public void Configured_provider_is_resolved_behind_the_dimension_check(string provider, string expectedProvider, string expectedModel, int dims)
    {
        using var services = BuildServices(new() { ["Embeddings:Provider"] = provider });

        var generator = services.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>();
        var metadata = generator.GetService<EmbeddingGeneratorMetadata>()!;

        Assert.IsType<ValidatingEmbeddingGenerator>(generator);
        Assert.Equal(expectedProvider, metadata.ProviderName);
        Assert.Equal(expectedModel, metadata.DefaultModelId);
        Assert.Equal(dims, metadata.DefaultModelDimensions);
    }

    [Fact]
    public void Unknown_provider_is_rejected_with_the_supported_list()
    {
        using var services = BuildServices(new() { ["Embeddings:Provider"] = "Foo" });

        var ex = Assert.Throws<InvalidOperationException>(() =>
            services.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>());
        Assert.Contains("Supported: Ollama, Hashing", ex.Message);
    }

    [Fact]
    public async Task Ollama_client_sends_model_and_batch_and_parses_vectors()
    {
        var handler = new StubOllamaHandler(dimensions: 1024);
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:11434") };
        using var generator = new ValidatingEmbeddingGenerator(new OllamaApiClient(http, "bge-m3"), "ollama", "bge-m3", 1024);

        var result = await generator.GenerateAsync(["bilet iadesi", "bagaj hakkı"]);

        Assert.Equal(2, result.Count);
        Assert.All(result, e => Assert.Equal(1024, e.Vector.Length));
        Assert.Equal("/api/embed", handler.LastPath);
        Assert.Equal("bge-m3", handler.LastRequest!["model"]!.GetValue<string>());
        Assert.Equal(["bilet iadesi", "bagaj hakkı"], handler.LastRequest["input"]!.AsArray().Select(n => n!.GetValue<string>()));
    }

    [Fact]
    public async Task Ollama_model_with_unexpected_dimension_fails_before_storage()
    {
        using var http = new HttpClient(new StubOllamaHandler(dimensions: 768)) { BaseAddress = new Uri("http://localhost:11434") };
        using var generator = new ValidatingEmbeddingGenerator(new OllamaApiClient(http, "bge-m3"), "ollama", "bge-m3", 1024);

        await Assert.ThrowsAsync<InvalidOperationException>(() => generator.GenerateAsync(["metin"]));
    }

    private static ServiceProvider BuildServices(Dictionary<string, string?> settings)
    {
        settings.TryAdd("Storage:Provider", "InMemory");
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();
        return new ServiceCollection()
            .AddLogging()
            .AddRagServices(configuration, AppContext.BaseDirectory)
            .BuildServiceProvider();
    }

    private sealed class StubOllamaHandler(int dimensions) : HttpMessageHandler
    {
        public string? LastPath { get; private set; }
        public JsonObject? LastRequest { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastPath = request.RequestUri!.AbsolutePath;
            LastRequest = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsObject();

            var inputs = LastRequest["input"] is JsonArray array ? array.Count : 1;
            var body = JsonSerializer.Serialize(new
            {
                model = LastRequest["model"]!.GetValue<string>(),
                embeddings = Enumerable.Range(0, inputs).Select(i => Enumerable.Repeat(0.01f * (i + 1), dimensions)),
                total_duration = 1000,
                load_duration = 10,
                prompt_eval_count = 4,
            });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
}
