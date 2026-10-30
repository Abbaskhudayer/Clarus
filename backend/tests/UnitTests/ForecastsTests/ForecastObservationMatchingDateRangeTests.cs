using Clarus.Application.Evaluation;
using Clarus.Application.Interfaces.Persistence;
using Clarus.Domain.Forecasts;
using Clarus.Domain.Locations;
using Clarus.Domain.Observations;

namespace Clarus.UnitTests.ForecastsTests;

// Verifierar historikhämtning för valbara datumintervall
public class ForecastObservationMatchingDateRangeTests
{
    private const string LocationName = "Malmö";
    private const string StationId = "52350";
    private const double Latitude = 55.605;
    private const double Longitude = 13.0038;

    private static readonly string[] SourceKeys =
    [
        "smhi-snow",
        "met-norway",
        "dwd-icon"
    ];

    [Fact]
    public async Task GetMatchesAsync_CustomRange_Queries59DaysInSwedishTime()
    {
        var (service, forecasts, observations) = CreateContext();

        var matches = await service.GetMatchesAsync(
            LocationName,
            StationId,
            Latitude,
            Longitude,
            new DateOnly(2026, 9, 1),
            new DateOnly(2026, 10, 29));

        Assert.Empty(matches);

        // Tre prognoskällor och tre observationsparametrar hämtas en gång
        Assert.Equal(3, forecasts.Queries.Count);
        Assert.Equal(3, observations.Queries.Count);

        var forecastFromUtc = new DateTimeOffset(
            2026, 8, 24, 22, 0, 0, TimeSpan.Zero);

        var observationFromUtc = new DateTimeOffset(
            2026, 8, 31, 22, 0, 0, TimeSpan.Zero);

        var observationEndUtc = new DateTimeOffset(
            2026, 10, 29, 23, 0, 0, TimeSpan.Zero);

        Assert.All(forecasts.Queries, query =>
        {
            Assert.Equal(forecastFromUtc, query.FromUtc);
            Assert.Equal(
                observationEndUtc.AddTicks(-1),
                query.ToUtc);
        });

        Assert.All(observations.Queries, query =>
            Assert.Equal(observationFromUtc, query.FromUtc));

        Assert.All(
            observations.Queries.Where(query => query.ParameterId != 7),
            query => Assert.Equal(
                observationEndUtc.AddTicks(-1),
                query.ToUtc));

        Assert.Equal(
            observationEndUtc,
            Assert.Single(
                observations.Queries,
                query => query.ParameterId == 7).ToUtc);
    }

    [Fact]
    public async Task GetMatchesAsync_CustomRange_IncludesOlderComparisons()
    {
        var (service, forecasts, observations) = CreateContext();

        var oldRetrievedAt = new DateTimeOffset(
            2026, 9, 1, 6, 0, 0, TimeSpan.FromHours(2));

        var oldObservedAt = new DateTimeOffset(
            2026, 9, 2, 12, 0, 0, TimeSpan.FromHours(2));

        var newRetrievedAt = new DateTimeOffset(
            2026, 10, 28, 6, 0, 0, TimeSpan.FromHours(1));

        var newObservedAt = new DateTimeOffset(
            2026, 10, 29, 12, 0, 0, TimeSpan.FromHours(1));

        foreach (var sourceKey in SourceKeys)
        {
            forecasts.Items.Add(CreateSnapshot(
                sourceKey, oldRetrievedAt, oldObservedAt));

            forecasts.Items.Add(CreateSnapshot(
                sourceKey, newRetrievedAt, newObservedAt));
        }

        observations.Items.Add(CreateObservation(oldObservedAt));
        observations.Items.Add(CreateObservation(newObservedAt));

        var extendedMatches = await service.GetMatchesAsync(
            LocationName,
            StationId,
            Latitude,
            Longitude,
            new DateOnly(2026, 9, 1),
            new DateOnly(2026, 10, 29));

        Assert.Equal(6, extendedMatches.Count);
        Assert.Equal(
            3,
            extendedMatches.Count(match =>
                match.ObservedAtUtc == oldObservedAt));

        Assert.Equal(
            3,
            extendedMatches.Count(match =>
                match.ObservedAtUtc == newObservedAt));

        Assert.All(extendedMatches, match =>
        {
            Assert.Equal(1, match.ParameterId);
            Assert.Equal(1, match.ForecastHorizonDays);
        });

        // Den ursprungliga metoden behåller sin 30-dagarsgräns
        var standardMatches = await service.GetMatchesAsync(
            LocationName,
            StationId,
            Latitude,
            Longitude,
            new DateOnly(2026, 10, 29));

        Assert.Equal(3, standardMatches.Count);
        Assert.All(standardMatches, match =>
            Assert.Equal(newObservedAt, match.ObservedAtUtc));
    }

    [Fact]
    public async Task GetMatchesAsync_CustomRange_RejectsReversedDates()
    {
        var (service, forecasts, observations) = CreateContext();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.GetMatchesAsync(
                LocationName,
                StationId,
                Latitude,
                Longitude,
                new DateOnly(2026, 10, 29),
                new DateOnly(2026, 9, 1)));

        Assert.Empty(forecasts.Queries);
        Assert.Empty(observations.Queries);
    }

    [Fact]
    public async Task GetMatchesAsync_CustomRange_RejectsMissingStartDate()
    {
        var (service, _, _) = CreateContext();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.GetMatchesAsync(
                LocationName,
                StationId,
                Latitude,
                Longitude,
                default(DateOnly),
                new DateOnly(2026, 10, 29)));
    }

    [Fact]
    public async Task GetMatchesAsync_CustomRange_RejectsMissingEndDate()
    {
        var (service, _, _) = CreateContext();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.GetMatchesAsync(
                LocationName,
                StationId,
                Latitude,
                Longitude,
                new DateOnly(2026, 9, 1),
                default(DateOnly)));
    }

    [Fact]
    public async Task GetMatchesAsync_CustomRange_RespectsCancellation()
    {
        var (service, forecasts, observations) = CreateContext();

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.GetMatchesAsync(
                LocationName,
                StationId,
                Latitude,
                Longitude,
                new DateOnly(2026, 9, 1),
                new DateOnly(2026, 10, 29),
                cancellation.Token));

        Assert.Empty(forecasts.Queries);
        Assert.Empty(observations.Queries);
    }

    private static (
        ForecastObservationMatchingService Service,
        FakeForecastRepository Forecasts,
        FakeObservationRepository Observations) CreateContext()
    {
        var forecasts = new FakeForecastRepository();
        var observations = new FakeObservationRepository();

        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(
            "Europe/Stockholm");

        var service = new ForecastObservationMatchingService(
            forecasts,
            observations,
            timeZone);

        return (service, forecasts, observations);
    }

    private static ForecastSnapshot CreateSnapshot(
        string sourceKey,
        DateTimeOffset retrievedAt,
        DateTimeOffset observedAt)
    {
        var coordinate = new GeographicCoordinate(
            Latitude,
            Longitude);

        return new ForecastSnapshot(
            Guid.NewGuid(),
            sourceKey,
            coordinate,
            coordinate,
            retrievedAt,
            null,
            null,
            [
                new ForecastTimePoint(
                    observedAt,
                    null,
                    10,
                    null,
                    null)
            ]);
    }

    private static WeatherObservation CreateObservation(
        DateTimeOffset observedAt)
    {
        return new WeatherObservation(
            Guid.NewGuid(),
            "smhi-metobs",
            LocationName,
            StationId,
            "Malmö A",
            new GeographicCoordinate(55.5715, 13.0708),
            1,
            observedAt,
            null,
            9.5,
            "celsius",
            "G",
            observedAt.AddDays(1));
    }

    // Sparar efterfrågade tidsintervall utan databasanslutning
    private class FakeForecastRepository : IForecastRepository
    {
        public List<ForecastSnapshot> Items { get; } = [];

        public List<(DateTimeOffset FromUtc, DateTimeOffset ToUtc)>
            Queries { get; } = [];

        public Task<IReadOnlyList<ForecastSnapshot>> GetHistoryAsync(
            string sourceKey,
            double requestedLatitude,
            double requestedLongitude,
            DateTimeOffset fromUtc,
            DateTimeOffset toUtc,
            CancellationToken cancellationToken = default)
        {
            Queries.Add((fromUtc, toUtc));

            IReadOnlyList<ForecastSnapshot> result = Items
                .Where(snapshot =>
                    snapshot.SourceKey == sourceKey &&
                    snapshot.RequestedCoordinate.Latitude ==
                        requestedLatitude &&
                    snapshot.RequestedCoordinate.Longitude ==
                        requestedLongitude &&
                    snapshot.RetrievedAtUtc >= fromUtc &&
                    snapshot.RetrievedAtUtc <= toUtc)
                .ToArray();

            return Task.FromResult(result);
        }

        public Task SaveAsync(
            ForecastSnapshot snapshot,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<ForecastSnapshot?> GetByIdAsync(
            Guid id,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<ForecastSnapshot?> GetByRawResponseIdAsync(
            Guid rawWeatherApiResponseId,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<ForecastSnapshot?> GetLatestAsync(
            string sourceKey,
            double requestedLatitude,
            double requestedLongitude,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }
    }

    // Sparar efterfrågade observationsperioder utan databasanslutning
    private class FakeObservationRepository : IObservationRepository
    {
        public List<WeatherObservation> Items { get; } = [];

        public List<(
            int ParameterId,
            DateTimeOffset FromUtc,
            DateTimeOffset ToUtc)> Queries { get; } = [];

        public Task<IReadOnlyList<WeatherObservation>> GetHistoryAsync(
            string stationId,
            int parameterId,
            DateTimeOffset fromUtc,
            DateTimeOffset toUtc,
            CancellationToken cancellationToken = default)
        {
            Queries.Add((parameterId, fromUtc, toUtc));

            IReadOnlyList<WeatherObservation> result = Items
                .Where(observation =>
                    observation.StationId == stationId &&
                    observation.ParameterId == parameterId &&
                    observation.ObservedAtUtc >= fromUtc &&
                    observation.ObservedAtUtc <= toUtc)
                .ToArray();

            return Task.FromResult(result);
        }

        public Task UpsertAsync(
            IReadOnlyList<WeatherObservation> observations,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }
    }
}
