using RagService.Core.Agent;

namespace RagService.Tests.Agent;

public class RefundCalculatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(12.01, 100)]
    [InlineData(12.0, 90)]
    [InlineData(6, 90)]
    [InlineData(3.0, 90)]
    [InlineData(2.99, 0)]
    public void Refund_percent_follows_hours_to_departure(double hours, int expectedPercent)
    {
        var quote = RefundCalculator.Quote(Ticket(paid: 500m), Trip(Now.AddHours(hours)), Now);

        Assert.Equal(expectedPercent, quote.RefundPercent);
        Assert.Equal(500m * expectedPercent / 100m, quote.RefundAmount);
        Assert.True(quote.CanConvertToOpenTicket);
        Assert.Equal(6, quote.OpenTicketValidMonths);
    }

    [Fact]
    public void Company_cancellation_refunds_in_full_even_close_to_departure()
    {
        var quote = RefundCalculator.Quote(Ticket(), Trip(Now.AddHours(1), TripStatus.CancelledByCompany), Now);

        Assert.Equal(100, quote.RefundPercent);
    }

    [Theory]
    [InlineData(120, 0)]
    [InlineData(121, 100)]
    public void Delay_over_two_hours_refunds_in_full(int delayMinutes, int expectedPercent)
    {
        var quote = RefundCalculator.Quote(Ticket(), Trip(Now.AddHours(1), TripStatus.Delayed, delayMinutes), Now);

        Assert.Equal(expectedPercent, quote.RefundPercent);
    }

    [Fact]
    public void Fifteen_minute_window_beats_campaign_and_short_notice()
    {
        var ticket = Ticket(campaign: true, purchasedAt: Now.AddMinutes(-15));

        Assert.Equal(100, RefundCalculator.Quote(ticket, Trip(Now.AddHours(1)), Now).RefundPercent);
        Assert.Equal(0, RefundCalculator.Quote(ticket with { PurchasedAt = Now.AddMinutes(-16) }, Trip(Now.AddHours(1)), Now).RefundPercent);
    }

    [Fact]
    public void Campaign_ticket_is_not_refundable_but_converts_to_a_three_month_open_ticket()
    {
        var quote = RefundCalculator.Quote(Ticket(campaign: true), Trip(Now.AddHours(48)), Now);

        Assert.False(quote.Refundable);
        Assert.True(quote.CanConvertToOpenTicket);
        Assert.Equal(3, quote.OpenTicketValidMonths);
    }

    [Fact]
    public void Departed_trip_is_neither_refundable_nor_convertible()
    {
        var quote = RefundCalculator.Quote(Ticket(), Trip(Now.AddMinutes(-1)), Now);

        Assert.False(quote.Refundable);
        Assert.False(quote.CanConvertToOpenTicket);
    }

    private static Ticket Ticket(decimal paid = 400m, bool campaign = false, DateTimeOffset? purchasedAt = null) =>
        new("AYT9999", "B-1", "Test Yolcu", 1, paid, campaign, purchasedAt ?? Now.AddDays(-1));

    private static Trip Trip(DateTimeOffset departure, TripStatus status = TripStatus.Scheduled, int delay = 0) =>
        new("B-1", "İstanbul", "Ankara", departure, 400m, 0, status, delay);
}
