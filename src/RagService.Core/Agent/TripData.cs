namespace RagService.Core.Agent;

public enum TripStatus { Scheduled, Delayed, CancelledByCompany, Departed }

/// <summary>A scheduled bus departure.</summary>
public sealed record Trip(
    string TripId,
    string From,
    string To,
    DateTimeOffset Departure,
    decimal Price,
    int AvailableSeats,
    TripStatus Status,
    int DelayMinutes);

/// <summary>A sold ticket, identified by its PNR.</summary>
public sealed record Ticket(
    string Pnr,
    string TripId,
    string PassengerName,
    int Seat,
    decimal PaidAmount,
    bool IsCampaign,
    DateTimeOffset PurchasedAt);

public interface ITripRepository
{
    IReadOnlyList<Trip> Search(string from, string to, DateOnly date);
    Trip? GetTrip(string tripId);
    Ticket? GetTicket(string pnr);
}

/// <summary>
/// Fake, in-memory trips and tickets for the agent demo and eval. Times are relative to "now" at construction, so a
/// given PNR is always in the same refund window (e.g. AYT1002 always departs in about 6 hours) whenever the app runs.
/// </summary>
public sealed class FakeTripRepository : ITripRepository
{
    private static readonly (string From, string To, decimal Price, int DurationHours)[] Routes =
    [
        ("İstanbul", "Ankara", 650m, 6),
        ("Ankara", "İstanbul", 650m, 6),
        ("İstanbul", "İzmir", 720m, 8),
        ("İzmir", "İstanbul", 720m, 8),
        ("Ankara", "Antalya", 800m, 8),
        ("İzmir", "Bursa", 450m, 5),
        ("Bursa", "İstanbul", 300m, 3),
    ];

    private static readonly int[] DepartureHours = [8, 13, 23];

    private readonly List<Trip> _trips = [];
    private readonly Dictionary<string, Trip> _bookedTrips = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Ticket> _tickets = new(StringComparer.OrdinalIgnoreCase);

    public FakeTripRepository(TimeProvider timeProvider)
    {
        var now = timeProvider.GetUtcNow();
        var turkey = TimeSpan.FromHours(3);
        var today = DateOnly.FromDateTime(now.ToOffset(turkey).DateTime);

        // A week of regular departures for SearchTrips.
        for (var day = 0; day < 7; day++)
        {
            for (var r = 0; r < Routes.Length; r++)
            {
                var (from, to, price, _) = Routes[r];
                foreach (var hour in DepartureHours)
                {
                    var departure = new DateTimeOffset(today.AddDays(day).ToDateTime(new TimeOnly(hour, 0)), turkey);
                    if (departure <= now)
                        continue;
                    var id = $"T{today.AddDays(day):MMdd}-{Code(from)}{Code(to)}-{hour:00}";
                    var seats = 3 + (day * 7 + r * 5 + hour) % 30; // deterministic, unlike string.GetHashCode
                    _trips.Add(new Trip(id, from, to, departure, price, seats, TripStatus.Scheduled, 0));
                }
            }
        }

        // Booked trips with fixed offsets from now, one per refund rule.
        AddBooking("AYT1001", "İstanbul", "Ankara", now.AddHours(30), TripStatus.Scheduled, 0, "Ayşe Yılmaz", 12, 650m, false, now.AddDays(-3));
        AddBooking("AYT1002", "İstanbul", "İzmir", now.AddHours(6), TripStatus.Delayed, 45, "Mehmet Kaya", 21, 720m, false, now.AddDays(-2));
        AddBooking("AYT1003", "Ankara", "Antalya", now.AddHours(2), TripStatus.Scheduled, 0, "Zeynep Demir", 5, 800m, false, now.AddDays(-5));
        AddBooking("AYT1004", "İzmir", "Bursa", now.AddHours(48), TripStatus.CancelledByCompany, 0, "Ali Çelik", 33, 450m, false, now.AddDays(-1));
        AddBooking("AYT1005", "İstanbul", "Ankara", now.AddHours(20), TripStatus.Scheduled, 0, "Elif Şahin", 8, 400m, true, now.AddDays(-4));
        AddBooking("AYT1006", "Bursa", "İstanbul", now.AddHours(-3), TripStatus.Departed, 0, "Can Arslan", 17, 300m, false, now.AddDays(-6));
        AddBooking("AYT1007", "Ankara", "İstanbul", now.AddHours(4), TripStatus.Delayed, 150, "Deniz Aydın", 2, 650m, false, now.AddDays(-2));
        AddBooking("AYT1008", "İstanbul", "Ankara", now.AddHours(1), TripStatus.Scheduled, 0, "Burak Öztürk", 40, 650m, true, now.AddMinutes(-5));
    }

    public IReadOnlyList<Trip> Search(string from, string to, DateOnly date) => _trips
        .Where(t => Same(t.From, from) && Same(t.To, to)
                    && DateOnly.FromDateTime(t.Departure.ToOffset(TimeSpan.FromHours(3)).DateTime) == date
                    && t.Status != TripStatus.Departed)
        .OrderBy(t => t.Departure)
        .ToArray();

    public Trip? GetTrip(string tripId) =>
        _bookedTrips.GetValueOrDefault(tripId) ?? _trips.FirstOrDefault(t => t.TripId.Equals(tripId, StringComparison.OrdinalIgnoreCase));

    public Ticket? GetTicket(string pnr) => _tickets.GetValueOrDefault(pnr.Trim());

    private void AddBooking(string pnr, string from, string to, DateTimeOffset departure, TripStatus status, int delayMinutes,
        string passenger, int seat, decimal paid, bool campaign, DateTimeOffset purchasedAt)
    {
        var tripId = $"B-{pnr}";
        _bookedTrips[tripId] = new Trip(tripId, from, to, departure, paid, 0, status, delayMinutes);
        _tickets[pnr] = new Ticket(pnr, tripId, passenger, seat, paid, campaign, purchasedAt);
    }

    private static bool Same(string a, string b) =>
        string.Compare(a.Trim(), b.Trim(), System.Globalization.CultureInfo.GetCultureInfo("tr-TR"),
            System.Globalization.CompareOptions.IgnoreCase) == 0;

    private static string Code(string city) =>
        city.Normalize(System.Text.NormalizationForm.FormD)
            .Where(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z')
            .Take(3)
            .Aggregate("", (s, c) => s + char.ToUpperInvariant(c));
}
