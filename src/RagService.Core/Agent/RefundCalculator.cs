namespace RagService.Core.Agent;

public sealed record RefundQuote(
    string Pnr,
    bool Refundable,
    decimal RefundAmount,
    int RefundPercent,
    string Rule,
    bool CanConvertToOpenTicket,
    int? OpenTicketValidMonths);

/// <summary>
/// Applies the refund rules of iade-ve-iptal-politikasi.md to a ticket. Money is computed in code, not by the model:
/// the agent calls this tool and only has to explain the result.
/// </summary>
public static class RefundCalculator
{
    public static readonly TimeSpan FreeCancellationWindow = TimeSpan.FromMinutes(15);
    public const int FullRefundAboveHours = 12;
    public const int NoRefundBelowHours = 3;
    public const int PartialRefundPercent = 90;
    public const int CompanyDelayFullRefundMinutes = 120;

    public static RefundQuote Quote(Ticket ticket, Trip trip, DateTimeOffset now)
    {
        RefundQuote Result(int percent, string rule, bool openTicket = false, int? months = null) => new(
            ticket.Pnr, percent > 0, Math.Round(ticket.PaidAmount * percent / 100m, 2), percent, rule, openTicket, months);

        if (trip.Status == TripStatus.CancelledByCompany)
            return Result(100, "Sefer firma tarafından iptal edildi: bilet bedelinin tamamı iade edilir.");

        if (trip.Status == TripStatus.Delayed && trip.DelayMinutes > CompanyDelayFullRefundMinutes)
            return Result(100, $"Sefer {trip.DelayMinutes} dakika gecikmeli (2 saatten fazla): bilet bedelinin tamamı iade edilir.");

        if (now - ticket.PurchasedAt <= FreeCancellationWindow)
            return Result(100, "Bilet satın alındıktan sonraki 15 dakika içinde: ücretsiz iptal, tam iade.");

        if (now >= trip.Departure || trip.Status == TripStatus.Departed)
            return Result(0, "Kalkış saati geçmiş biletler iade edilemez ve açık bilete çevrilemez.");

        if (ticket.IsCampaign)
            return Result(0, "Kampanyalı biletler 15 dakikalık ücretsiz iptal süresi dışında iade edilemez.", true, 3);

        var hoursToDeparture = (trip.Departure - now).TotalHours;
        if (hoursToDeparture > FullRefundAboveHours)
            return Result(100, "Kalkışa 12 saatten fazla var: bilet bedelinin tamamı iade edilir.", true, 6);
        if (hoursToDeparture >= NoRefundBelowHours)
            return Result(PartialRefundPercent, "Kalkışa 3-12 saat var: %10 hizmet kesintisiyle iade edilir.", true, 6);
        return Result(0, "Kalkışa 3 saatten az kaldığı için iade yapılamaz; bilet açık bilete çevrilebilir.", true, 6);
    }
}
