using RagService.Core.Answering;

namespace RagService.Tests.Answering;

public class ModelAnswerTests
{
    [Fact]
    public void Parses_a_supported_answer_and_normalises_citations()
    {
        Assert.True(ModelAnswer.TryParse("""{"supported": true, "answer": " Evet. ", "citations": [2, 1, 2]}""", 3, out var a, out _));

        Assert.True(a.Supported);
        Assert.Equal("Evet.", a.Answer);
        Assert.Equal([1, 2], a.Citations);
    }

    [Fact]
    public void Accepts_a_json_code_fence_and_case_insensitive_fields()
    {
        const string reply = "```json\n{\"Supported\": false, \"Answer\": \"Bilgi yok\", \"Citations\": []}\n```";

        Assert.True(ModelAnswer.TryParse(reply, 3, out var a, out _));
        Assert.False(a.Supported);
    }

    [Theory]
    [InlineData("bu json değil", "not valid JSON")]
    [InlineData("""{"answer": "x", "citations": [1]}""", "supported")]
    [InlineData("""{"supported": true, "answer": "", "citations": [1]}""", "\"answer\" is empty")]
    [InlineData("""{"supported": true, "answer": "x", "citations": []}""", "\"citations\" is empty")]
    [InlineData("""{"supported": true, "answer": "x", "citations": [4]}""", "citation 4")]
    [InlineData("""{"supported": true, "answer": "x", "citations": [0]}""", "citation 0")]
    public void Rejects_invalid_replies_with_a_reason_the_model_can_act_on(string reply, string expectedError)
    {
        Assert.False(ModelAnswer.TryParse(reply, 3, out _, out var error));
        Assert.Contains(expectedError, error);
    }
}
