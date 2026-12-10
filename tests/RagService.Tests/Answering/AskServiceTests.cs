using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RagService.Core.Answering;
using RagService.Core.Chunking;
using RagService.Core.Embeddings;
using RagService.Core.Retrieval;
using RagService.Core.Storage;
using RagService.Tests.TestDoubles;

namespace RagService.Tests.Answering;

public class AskServiceTests
{
    private readonly HashingEmbeddingGenerator _embedder = new(256);
    private readonly InMemoryChunkStore _store = new();

    private async Task SeedAsync()
    {
        await AddDocumentAsync("iade.md", "İade Politikası",
            "Kalkışa 3 saatten az kala bilet iadesi yapılamaz.",
            "Kalkışa 12 saatten fazla kala yapılan iadelerde bilet bedelinin tamamı iade edilir.");
        await AddDocumentAsync("bagaj.md", "Bagaj Politikası",
            "Her yolcu bagaj bölümünde en fazla 30 kg valiz taşıyabilir.");
    }

    [Fact]
    public async Task Grounded_answer_maps_citation_numbers_back_to_source_chunks()
    {
        await SeedAsync();
        var chat = new ScriptedChatClient("""{"supported": true, "answer": "Hayır, 3 saatten az kala iade yapılamaz.", "citations": [1]}""");

        var result = await Service(chat).AskAsync("Kalkışa 2 saat kala bilet iadesi yapılabilir mi?");

        Assert.False(result.Refused);
        Assert.Equal("Hayır, 3 saatten az kala iade yapılamaz.", result.Answer);
        var citation = Assert.Single(result.Citations);
        Assert.Equal(result.Retrieved[0].ChunkId, citation.ChunkId);
        Assert.Equal("iade.md", citation.SourceId);
        Assert.Equal(1, result.Diagnostics.ModelCalls);
        Assert.Equal(100, result.Diagnostics.InputTokens);
        Assert.Equal(AnswerPrompt.Version, result.Diagnostics.PromptVersion);

        var prompt = chat.Requests[0][^1].Text;
        Assert.Contains("<source number=\"1\"", prompt);
        Assert.Contains("Question: Kalkışa 2 saat kala", prompt);
        Assert.Equal(ChatResponseFormat.Json, chat.Options[0]!.ResponseFormat);
    }

    [Fact]
    public async Task Model_saying_unsupported_becomes_a_refusal_without_citations()
    {
        await SeedAsync();
        var chat = new ScriptedChatClient("""{"supported": false, "answer": "Bilmiyorum", "citations": []}""");

        var result = await Service(chat).AskAsync("Otobüste köpek maması satılıyor mu?");

        Assert.True(result.Refused);
        Assert.Equal(RefusalReasons.NotSupported, result.RefusalReason);
        Assert.Equal(AnswerPrompt.RefusalText, result.Answer);
        Assert.Empty(result.Citations);
    }

    [Fact]
    public async Task Invalid_reply_is_retried_with_the_validation_error()
    {
        await SeedAsync();
        var chat = new ScriptedChatClient(
            """{"supported": true, "answer": "30 kg", "citations": [9]}""",
            """{"supported": true, "answer": "En fazla 30 kg.", "citations": [1]}""");

        var result = await Service(chat).AskAsync("Bagaj sınırı kaç kilo?");

        Assert.False(result.Refused);
        Assert.Equal(2, result.Diagnostics.ModelCalls);
        Assert.Equal(200, result.Diagnostics.InputTokens);
        Assert.Contains("citation 9", chat.Requests[1][^1].Text);
    }

    [Fact]
    public async Task Persistently_invalid_output_is_refused_after_max_attempts()
    {
        await SeedAsync();
        var chat = new ScriptedChatClient("not json", "still not json");

        var result = await Service(chat).AskAsync("Bagaj sınırı kaç kilo?");

        Assert.True(result.Refused);
        Assert.Equal(RefusalReasons.InvalidModelOutput, result.RefusalReason);
        Assert.Equal(2, result.Diagnostics.ModelCalls);
    }

    [Fact]
    public async Task Nothing_above_min_score_refuses_without_calling_the_model()
    {
        await SeedAsync();
        var chat = new ScriptedChatClient();

        var result = await Service(chat, minScore: 0.99).AskAsync("Bagaj sınırı kaç kilo?");

        Assert.True(result.Refused);
        Assert.Equal(RefusalReasons.NoRelevantContext, result.RefusalReason);
        Assert.Empty(chat.Requests);
        Assert.Equal(0, result.Diagnostics.ModelCalls);
        Assert.NotEmpty(result.Retrieved); // still reported, for debugging and eval
    }

    [Fact]
    public async Task In_memory_retriever_returns_best_matches_first_limited_to_top_k()
    {
        await SeedAsync();
        var query = await _embedder.GenerateVectorAsync("bagaj valiz kg");

        var hits = await _store.SearchAsync(query, topK: 2);

        Assert.Equal(2, hits.Count);
        Assert.Equal("bagaj.md", hits[0].SourceId);
        Assert.True(hits[0].Score >= hits[1].Score);
        Assert.Equal("bagaj.md#0", hits[0].ChunkId);
    }

    private AskService Service(IChatClient chat, double minScore = 0) => new(
        _embedder, _store, chat,
        Options.Create(new RetrievalOptions { TopK = 3, MinScore = minScore }),
        Options.Create(new AnswerOptions()),
        NullLogger<AskService>.Instance);

    private async Task AddDocumentAsync(string sourceId, string title, params string[] paragraphs)
    {
        var content = string.Join("\n\n", paragraphs);
        var chunks = new ParagraphChunker(60, 0).Chunk(content);
        var vectors = await _embedder.GenerateAsync(chunks.Select(c => c.Text));
        await _store.ReplaceDocumentAsync(
            new DocumentRecord(sourceId, title, "fp", "hashing"),
            chunks.Zip(vectors, (c, v) => new EmbeddedChunk(c, v.Vector)).ToArray());
    }
}
