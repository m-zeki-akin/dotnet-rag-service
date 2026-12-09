using RagService.Core.Chunking;

namespace RagService.Tests.Chunking;

public class ChunkerTests
{
    private static readonly string LoremWords = string.Join(' ',
        Enumerable.Range(0, 400).Select(i => $"kelime{i % 37}x{i}"));

    public static TheoryData<ITextChunker> AllChunkers() => new()
    {
        new FixedSizeChunker(120, 20),
        new FixedSizeChunker(120, 0),
        new ParagraphChunker(120, 20),
    };

    [Theory]
    [MemberData(nameof(AllChunkers))]
    public void Empty_or_whitespace_input_produces_no_chunks(ITextChunker chunker)
    {
        Assert.Empty(chunker.Chunk(""));
        Assert.Empty(chunker.Chunk("  \r\n\t \n\n  "));
    }

    [Theory]
    [MemberData(nameof(AllChunkers))]
    public void Short_input_is_a_single_trimmed_chunk(ITextChunker chunker)
    {
        const string text = "\n  Bilet iadesi kalkıştan 3 saat öncesine kadar yapılabilir.  \n";

        var chunk = Assert.Single(chunker.Chunk(text));

        Assert.Equal(text.Trim(), chunk.Text);
        Assert.Equal(0, chunk.Index);
    }

    [Theory]
    [MemberData(nameof(AllChunkers))]
    public void Chunks_respect_size_map_back_to_source_and_cover_all_content(ITextChunker chunker)
    {
        var text = BuildDocument();

        var chunks = chunker.Chunk(text);

        Assert.True(chunks.Count > 1);
        var covered = new bool[text.Length];
        for (var i = 0; i < chunks.Count; i++)
        {
            var c = chunks[i];
            Assert.Equal(i, c.Index);
            Assert.InRange(c.Text.Length, 1, 120);
            Assert.Equal(text[c.StartOffset..c.EndOffset], c.Text);
            Assert.Equal(c.Text.Trim(), c.Text);
            for (var p = c.StartOffset; p < c.EndOffset; p++) covered[p] = true;
        }

        for (var p = 0; p < text.Length; p++)
        {
            if (!char.IsWhiteSpace(text[p]))
                Assert.True(covered[p], $"Character at {p} ('{text[p]}') is not in any chunk.");
        }
    }

    [Fact]
    public void Fixed_size_windows_overlap_and_never_start_mid_word()
    {
        var chunks = new FixedSizeChunker(100, 30).Chunk(LoremWords);

        for (var i = 1; i < chunks.Count; i++)
        {
            Assert.True(chunks[i].StartOffset < chunks[i - 1].EndOffset, $"Chunk {i} does not overlap chunk {i - 1}.");
            Assert.True(char.IsWhiteSpace(LoremWords[chunks[i].StartOffset - 1]), $"Chunk {i} starts mid-word.");
        }
    }

    [Fact]
    public void Fixed_size_without_overlap_partitions_the_words_exactly()
    {
        var chunks = new FixedSizeChunker(100, 0).Chunk(LoremWords);

        for (var i = 1; i < chunks.Count; i++)
            Assert.True(chunks[i].StartOffset >= chunks[i - 1].EndOffset);

        var rejoined = chunks.SelectMany(c => c.Text.Split(' ')).ToArray();
        Assert.Equal(LoremWords.Split(' '), rejoined);
    }

    [Fact]
    public void Fixed_size_hard_splits_a_token_longer_than_the_window()
    {
        var text = new string('a', 250);

        var chunks = new FixedSizeChunker(100, 10).Chunk(text);

        Assert.All(chunks, c => Assert.True(c.Text.Length <= 100));
        Assert.Equal(text.Length, chunks[^1].EndOffset);
    }

    [Fact]
    public void Paragraph_chunker_packs_small_paragraphs_without_splitting_them()
    {
        const string text = "Birinci paragraf.\n\nİkinci paragraf.\r\n\r\nÜçüncü paragraf burada biraz daha uzun.";

        var chunks = new ParagraphChunker(40, 0).Chunk(text);

        Assert.Equal(2, chunks.Count);
        Assert.Equal("Birinci paragraf.\n\nİkinci paragraf.", chunks[0].Text);
        Assert.Equal("Üçüncü paragraf burada biraz daha uzun.", chunks[1].Text);
    }

    [Fact]
    public void Paragraph_chunker_splits_an_oversize_paragraph_and_resumes_packing()
    {
        var longParagraph = string.Join(' ', Enumerable.Repeat("uzun", 60));
        var text = $"Kısa giriş.\n\n{longParagraph}\n\nKısa son.";

        var chunks = new ParagraphChunker(100, 10).Chunk(text);

        Assert.Equal("Kısa giriş.", chunks[0].Text);
        Assert.Equal("Kısa son.", chunks[^1].Text);
        Assert.True(chunks.Count >= 5);
        Assert.All(chunks, c => Assert.True(c.Text.Length <= 100));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-5, 0)]
    [InlineData(100, -1)]
    [InlineData(100, 100)]
    public void Invalid_options_are_rejected(int size, int overlap)
    {
        var options = new ChunkingOptions { ChunkSize = size, ChunkOverlap = overlap };

        Assert.Throws<ArgumentOutOfRangeException>(() => ChunkerFactory.Create(options));
    }

    [Theory]
    [InlineData(ChunkingStrategy.FixedSize, typeof(FixedSizeChunker))]
    [InlineData(ChunkingStrategy.Paragraph, typeof(ParagraphChunker))]
    public void Factory_returns_configured_strategy(ChunkingStrategy strategy, Type expected)
    {
        var chunker = ChunkerFactory.Create(new ChunkingOptions { Strategy = strategy });

        Assert.IsType(expected, chunker);
    }

    private static string BuildDocument()
    {
        var paragraphs = Enumerable.Range(0, 12).Select(i => i % 4 == 3
            ? string.Join(' ', Enumerable.Range(0, 50).Select(w => $"uzun{i}_{w}"))
            : $"Paragraf {i}: kısa bir politika maddesi, numara {i * 7}.");
        return "# Başlık\n\n" + string.Join("\n\n", paragraphs) + "\n";
    }
}
