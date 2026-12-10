using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.AI;
using RagService.Core.Retrieval;

namespace RagService.Core.Agent;

public sealed record ToolCallRecord(string Name, string Arguments, string Result, double DurationMs);

/// <summary>
/// The agent's tools. One instance per request: every call is recorded so the API response and the eval can show which
/// tools the model chose and with which arguments.
/// </summary>
public sealed class TravelTools(
    ITripRepository trips,
    IEmbeddingGenerator<string, Embedding<float>> embedder,
    IChunkRetriever retriever,
    TimeProvider timeProvider)
{
    private static readonly TimeSpan Turkey = TimeSpan.FromHours(3);
    private static readonly JsonSerializerOptions Json = new(AIJsonUtilities.DefaultOptions) { WriteIndented = false };

    public List<ToolCallRecord> Calls { get; } = [];

    public IList<AITool> AsAITools() =>
    [
        AIFunctionFactory.Create(SearchTrips, nameof(SearchTrips)),
        AIFunctionFactory.Create(GetTripStatus, nameof(GetTripStatus)),
        AIFunctionFactory.Create(CalculateRefund, nameof(CalculateRefund)),
        AIFunctionFactory.Create(GetRefundPolicy, nameof(GetRefundPolicy)),
    ];

    [Description("Lists bus departures between two cities on a date. Use for questions about available trips, times or prices.")]
    public object SearchTrips(
        [Description("Departure city, e.g. İstanbul")] string from,
        [Description("Arrival city, e.g. Ankara")] string to,
        [Description("Travel date as yyyy-MM-dd")] string date) =>
        Record(nameof(SearchTrips), new { from, to, date }, () =>
        {
            if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                return new { error = "date must be yyyy-MM-dd" };
            var found = trips.Search(from, to, day);
            return found.Count == 0
                ? new { message = $"{from} - {to} için {date} tarihinde sefer bulunamadı.", trips = Array.Empty<object>() }
                : (object)new
                {
                    message = $"{found.Count} sefer bulundu.",
                    trips = found.Select(t => new
                    {
                        tripId = t.TripId,
                        departure = Local(t.Departure),
                        price = t.Price,
                        availableSeats = t.AvailableSeats,
                    }).ToArray(),
                };
        });

    [Description("Gets the current status (scheduled, delayed, cancelled, departed) and departure time of the trip for a ticket PNR.")]
    public object GetTripStatus([Description("Ticket PNR, e.g. AYT1001")] string pnr) =>
        Record(nameof(GetTripStatus), new { pnr }, () =>
        {
            if (trips.GetTicket(pnr) is not { } ticket || trips.GetTrip(ticket.TripId) is not { } trip)
                return new { error = $"{pnr} numaralı bilet bulunamadı." };
            return new
            {
                pnr = ticket.Pnr,
                route = $"{trip.From} - {trip.To}",
                departure = Local(trip.Departure),
                status = trip.Status.ToString(),
                delayMinutes = trip.DelayMinutes,
                seat = ticket.Seat,
            };
        });

    [Description("Calculates the exact refund amount for a ticket PNR under the refund policy. Always use this for refund amounts; never compute them yourself.")]
    public object CalculateRefund([Description("Ticket PNR, e.g. AYT1001")] string pnr) =>
        Record(nameof(CalculateRefund), new { pnr }, () =>
        {
            if (trips.GetTicket(pnr) is not { } ticket || trips.GetTrip(ticket.TripId) is not { } trip)
                return new { error = $"{pnr} numaralı bilet bulunamadı." };
            var quote = RefundCalculator.Quote(ticket, trip, timeProvider.GetUtcNow());
            return new
            {
                pnr = quote.Pnr,
                paidAmount = ticket.PaidAmount,
                refundable = quote.Refundable,
                refundAmount = quote.RefundAmount,
                refundPercent = quote.RefundPercent,
                rule = quote.Rule,
                canConvertToOpenTicket = quote.CanConvertToOpenTicket,
                openTicketValidMonths = quote.OpenTicketValidMonths,
            };
        });

    [Description("Searches the company's policy documents (refunds, baggage, pets, payment, loyalty, privacy, travel rules) and returns the most relevant passages. Use for general policy questions that are not about a specific ticket.")]
    public async Task<object> GetRefundPolicy(
        [Description("The policy question in the customer's words")] string question,
        CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var vector = await embedder.GenerateVectorAsync(question, cancellationToken: cancellationToken);
        var hits = await retriever.SearchAsync(vector, 3, cancellationToken);
        object result = new { passages = hits.Select(h => new { source = h.ChunkId, text = h.Text }).ToArray() };
        Calls.Add(new ToolCallRecord(nameof(GetRefundPolicy), Serialize(new { question }),
            string.Join(", ", hits.Select(h => h.ChunkId)), Stopwatch.GetElapsedTime(started).TotalMilliseconds));
        return result;
    }

    private object Record(string name, object arguments, Func<object> body)
    {
        var started = Stopwatch.GetTimestamp();
        var result = body();
        Calls.Add(new ToolCallRecord(name, Serialize(arguments), Serialize(result), Stopwatch.GetElapsedTime(started).TotalMilliseconds));
        return result;
    }

    private static string Local(DateTimeOffset time) => time.ToOffset(Turkey).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static string Serialize(object value) => JsonSerializer.Serialize(value, Json);
}
