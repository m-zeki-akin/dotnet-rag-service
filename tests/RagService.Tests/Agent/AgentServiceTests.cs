using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RagService.Core.Agent;
using RagService.Core.Embeddings;
using RagService.Core.Storage;
using RagService.Tests.TestDoubles;

namespace RagService.Tests.Agent;

public class AgentServiceTests
{
    private readonly FakeTripRepository _trips = new(TimeProvider.System);

    [Fact]
    public void Fake_bookings_land_in_their_intended_refund_windows()
    {
        var now = TimeProvider.System.GetUtcNow();
        int Percent(string pnr)
        {
            var ticket = _trips.GetTicket(pnr)!;
            return RefundCalculator.Quote(ticket, _trips.GetTrip(ticket.TripId)!, now).RefundPercent;
        }

        Assert.Equal(100, Percent("AYT1001")); // 30 h before departure
        Assert.Equal(90, Percent("AYT1002"));  // 6 h
        Assert.Equal(0, Percent("AYT1003"));   // 2 h
        Assert.Equal(100, Percent("AYT1004")); // cancelled by company
        Assert.Equal(0, Percent("AYT1005"));   // campaign
        Assert.Equal(0, Percent("AYT1006"));   // departed
        Assert.Equal(100, Percent("AYT1007")); // delayed 150 min
        Assert.Equal(100, Percent("AYT1008")); // bought 5 min ago
        Assert.Null(_trips.GetTicket("AYT0000"));
    }

    [Fact]
    public void Search_matches_cities_case_insensitively_in_turkish()
    {
        var tomorrow = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(3)).DateTime).AddDays(1);

        var found = _trips.Search("istanbul", "ANKARA", tomorrow);

        Assert.Equal(3, found.Count);
        Assert.All(found, t => Assert.Equal("İstanbul", t.From));
    }

    [Fact]
    public async Task Model_tool_call_is_executed_recorded_and_fed_back()
    {
        var chat = new ScriptedChatClient
        {
            Responder = (messages, _) =>
            {
                if (messages.Any(m => m.Contents.OfType<FunctionResultContent>().Any()))
                {
                    var result = messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().Single();
                    var refund = JsonSerializer.Serialize(result.Result);
                    return new ChatResponse(new ChatMessage(ChatRole.Assistant, $"İade tutarınız: {refund}"));
                }
                return new ChatResponse(new ChatMessage(ChatRole.Assistant,
                    [new FunctionCallContent("call-1", "CalculateRefund", new Dictionary<string, object?> { ["pnr"] = "AYT1002" })]));
            },
        };

        var result = await Service(chat).RunAsync("AYT1002 biletimi iade edersem ne kadar alırım?");

        var call = Assert.Single(result.ToolCalls);
        Assert.Equal("CalculateRefund", call.Name);
        Assert.Contains("AYT1002", call.Arguments);
        Assert.Contains("648", call.Result); // 90 % of 720
        Assert.Contains("648", result.Answer);
        Assert.Equal(AgentService.PromptVersion, result.Diagnostics.PromptVersion);
        Assert.NotNull(chat.Options[0]!.Tools);
        Assert.Equal(4, chat.Options[0]!.Tools!.Count);
    }

    [Fact]
    public async Task Unknown_pnr_returns_an_error_result_instead_of_throwing()
    {
        var tools = new TravelTools(_trips, new HashingEmbeddingGenerator(32), new InMemoryChunkStore(), TimeProvider.System);

        var status = JsonSerializer.Serialize(tools.GetTripStatus("AYT0000"));

        Assert.Contains("bulunamad", status);
        Assert.Single(tools.Calls);
    }

    private AgentService Service(IChatClient chat) => new(
        chat, _trips, new HashingEmbeddingGenerator(32), new InMemoryChunkStore(), TimeProvider.System,
        Options.Create(new AgentOptions()), NullLogger<AgentService>.Instance);
}
