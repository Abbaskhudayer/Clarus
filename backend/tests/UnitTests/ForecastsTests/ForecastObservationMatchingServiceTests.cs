using Clarus.Application.Evaluation;
using Clarus.Application.Interfaces.Persistence;
using Clarus.Domain.Forecasts;
using Clarus.Domain.Locations;
using Clarus.Domain.Observations;

namespace Clarus.UnitTests.ForecastsTests;

public class ForecastObservationMatchingServiceTests
{
    private const string LocationName = "Malmö";
    private const string StationId = "52350";
    private const double Latitude = 55.6050;
    private const double Longitude = 13.0038;

    private static readonly string[] SourceKeys =
    [
        "smhi-snow",
        "met-norway",
        "dwd-icon"
    ];

    private static readonly DateTimeOffset RetrievedAt =
        DateTimeOffset.Parse("2026-10-19T06:30:00+02:00");

    private static readonly DateTimeOffset ObservedAt =
        DateTimeOffset.Parse("2026-10-20T12:00:00+02:00");

    private static readonly DateOnly LastCompleteDate =
        new(2026, 10, 20);

    [Fact]
    public async Task GetMatchesAsync_AllSourcesAvailable_ReturnsThreeMatches()
    {
        var (service, forecasts, observations) = CreateContext();

        AddForecasts(forecasts, RetrievedAt, ObservedAt);

        observations.Items.Add(CreateObservation(1, ObservedAt, 9.5));

        var matches = await GetMatchesAsync(service);

        Assert.Equal(3, matches.Count);
        Assert.All(matches, match =>
        {
            Assert.Equal(1, match.ParameterId);
            Assert.Equal(1, match.ForecastHorizonDays);
            Assert.Equal(ObservedAt, match.ObservedAtUtc);
            Assert.Equal(10, match.ForecastValue);
            Assert.Equal(9.5, match.ObservedValue);
            Assert.Equal(StationId, match.StationId);
        });

        foreach (var sourceKey in SourceKeys)
        {
            Assert.Contains(matches, match => match.SourceKey == sourceKey);
        }
    }

    [Fact]
    public async Task GetMatchesAsync_MissingSource_ReturnsNoMatches()
    {
        var (service, forecasts, observations) = CreateContext();

        AddForecasts(forecasts, RetrievedAt, ObservedAt);

        forecasts.Items.RemoveAll(
            snapshot => snapshot.SourceKey == "dwd-icon");

        observations.Items.Add(CreateObservation(1, ObservedAt, 9.5));

        var matches = await GetMatchesAsync(service);

        Assert.Empty(matches);
    }

    [Fact]
    public async Task GetMatchesAsync_DifferentForecastHour_ReturnsNoMatches()
    {
        var (service, forecasts, observations) = CreateContext();

        foreach (var sourceKey in SourceKeys)
        {
            var forecastTime = sourceKey == "met-norway"
                ? ObservedAt.AddHours(1)
                : ObservedAt;

            forecasts.Items.Add(
                CreateSnapshot(sourceKey, RetrievedAt, forecastTime));
        }

        observations.Items.Add(CreateObservation(1, ObservedAt, 9.5));

        var matches = await GetMatchesAsync(service);

        Assert.Empty(matches);
    }

    [Fact]
    public async Task GetMatchesAsync_SixHourPrecipitation_SkipsOnlyPrecipitation()
    {
        var (service, forecasts, observations) = CreateContext();

        foreach (var sourceKey in SourceKeys)
        {
            var intervalStart = sourceKey == "met-norway"
                ? ObservedAt.AddHours(-6)
                : ObservedAt.AddHours(-1);

            forecasts.Items.Add(
                CreateSnapshot(
                    sourceKey,
                    RetrievedAt,
                    ObservedAt,
                    precipitationIntervalStart: intervalStart));
        }

        observations.Items.Add(CreateObservation(1, ObservedAt, 9.5));
        observations.Items.Add(CreateObservation(7, ObservedAt, 0));

        var matches = await GetMatchesAsync(service);

        Assert.Equal(3, matches.Count);
        Assert.All(matches, match => Assert.Equal(1, match.ParameterId));
    }

    [Fact]
    public async Task GetMatchesAsync_MatchingPrecipitationIntervals_AcceptsZero()
    {
        var (service, forecasts, observations) = CreateContext();

        AddForecasts(forecasts, RetrievedAt, ObservedAt);

        observations.Items.Add(CreateObservation(7, ObservedAt, 0));

        var matches = await GetMatchesAsync(service);

        Assert.Equal(3, matches.Count);
        Assert.All(matches, match =>
        {
            Assert.Equal(7, match.ParameterId);
            Assert.Equal(0, match.ForecastValue);
            Assert.Equal(0, match.ObservedValue);
            Assert.Equal(
                ObservedAt.AddHours(-1),
                match.IntervalStartUtc);
        });
    }

    [Fact]
    public async Task GetMatchesAsync_SevenDayHorizon_ReturnsCorrectHorizon()
    {
        var (service, forecasts, observations) = CreateContext();

        var observedAt =
            DateTimeOffset.Parse("2026-10-26T12:00:00+01:00");

        AddForecasts(forecasts, RetrievedAt, observedAt);

        observations.Items.Add(CreateObservation(1, observedAt, 8));

        var matches = await service.GetMatchesAsync(
            LocationName,
            StationId,
            Latitude,
            Longitude,
            new DateOnly(2026, 10, 26));

        Assert.Equal(3, matches.Count);

        Assert.All(matches, match =>
            Assert.Equal(7, match.ForecastHorizonDays));
    }

    [Fact]
    public async Task GetMatchesAsync_MultipleSnapshotsSameDay_UsesFirst()
    {
        var (service, forecasts, observations) = CreateContext();

        AddForecasts(forecasts, RetrievedAt, ObservedAt);

        forecasts.Items.Add(
            CreateSnapshot(
                "smhi-snow",
                RetrievedAt.AddMinutes(30),
                ObservedAt,
                temperature: 15));

        observations.Items.Add(CreateObservation(1, ObservedAt, 9.5));

        var matches = await GetMatchesAsync(service);

        var smhiMatch = Assert.Single(
            matches, match => match.SourceKey == "smhi-snow");

        Assert.Equal(10, smhiMatch.ForecastValue);
        Assert.Equal(RetrievedAt, smhiMatch.ForecastRetrievedAtUtc);
    }

    [Fact]
    public async Task GetMatchesAsync_UnsupportedObservationQuality_ReturnsNoMatches()
    {
        var (service, forecasts, observations) = CreateContext();

        AddForecasts(forecasts, RetrievedAt, ObservedAt);

        observations.Items.Add(
            CreateObservation(1, ObservedAt, 9.5, quality: "Y"));

        var matches = await GetMatchesAsync(service);

        Assert.Empty(matches);
    }

    [Fact]
    public async Task GetMatchesAsync_HistoryQuery_IncludesEarlierForecastDays()
    {
        var (service, forecasts, _) = CreateContext();

        await GetMatchesAsync(service);

        Assert.Equal(3, forecasts.HistoryQueries.Count);

        var expectedFromUtc =
            DateTimeOffset.Parse("2026-09-13T22:00:00Z");

        Assert.All(forecasts.HistoryQueries, query =>
            Assert.Equal(expectedFromUtc, query.FromUtc));
    }

    private static (
        ForecastObservationMatchingService Service,
        FakeForecastRepository Forecasts,
        FakeObservationRepository Observations) CreateContext()
    {
        var forecasts = new FakeForecastRepository();
        var observations = new FakeObservationRepository();

        var timeZone =
            TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");

        var service = new ForecastObservationMatchingService(
            forecasts,
            observations,
            timeZone);

        return (service, forecasts, observations);
    }

    private static Task<IReadOnlyList<Clarus.Application.Models.ForecastObservationMatch>>
        GetMatchesAsync(ForecastObservationMatchingService service)
    {
        return service.GetMatchesAsync(
            LocationName,
            StationId,
            Latitude,
            Longitude,
            LastCompleteDate);
    }

    private static void AddForecasts(
        FakeForecastRepository repository,
        DateTimeOffset retrievedAt,
        DateTimeOffset validAt)
    {
        foreach (var sourceKey in SourceKeys)
        {
            repository.Items.Add(
                CreateSnapshot(sourceKey, retrievedAt, validAt));
        }
    }

    private static ForecastSnapshot CreateSnapshot(
        string sourceKey,
        DateTimeOffset retrievedAt,
        DateTimeOffset validAt,
        double? temperature = 10,
        DateTimeOffset? precipitationIntervalStart = null)
    {
        var coordinate = new GeographicCoordinate(
            Latitude,
            Longitude);

        var timePoint = new ForecastTimePoint(
            validAt,
            precipitationIntervalStart ?? validAt.AddHours(-1),
            temperature,
            4,
            0);

        return new ForecastSnapshot(
            Guid.NewGuid(),
            sourceKey,
            coordinate,
            coordinate,
            retrievedAt,
            null,
            null,
            [timePoint]);
    }

    private static WeatherObservation CreateObservation(
        int parameterId,
        DateTimeOffset observedAt,
        double value,
        string quality = "G")
    {
        var intervalStart = parameterId == 7
            ? observedAt.AddHours(-1)
            : (DateTimeOffset?)null;

        var unit = parameterId switch
        {
            1 => "celsius",
            4 => "meter per sekund",
            7 => "millimeter",
            _ => throw new ArgumentOutOfRangeException(nameof(parameterId))
        };

        return new WeatherObservation(
            Guid.NewGuid(),
            "smhi-metobs",
            LocationName,
            StationId,
            "Malmö A",
            new GeographicCoordinate(55.5715, 13.0708),
            parameterId,
            observedAt,
            intervalStart,
            value,
            unit,
            quality,
            observedAt.AddDays(1));
    }

    // Simulerar hämtning av historiska prognoser
    private class FakeForecastRepository : IForecastRepository
    {
        public List<ForecastSnapshot> Items { get; } = [];

        public List<(DateTimeOffset FromUtc, DateTimeOffset ToUtc)>
            HistoryQueries { get; } = [];

        public Task<IReadOnlyList<ForecastSnapshot>> GetHistoryAsync(
            string sourceKey,
            double requestedLatitude,
            double requestedLongitude,
            DateTimeOffset fromUtc,
            DateTimeOffset toUtc,
            CancellationToken cancellationToken = default)
        {
            HistoryQueries.Add((fromUtc, toUtc));

            IReadOnlyList<ForecastSnapshot> result = Items
                .Where(snapshot =>
                    snapshot.SourceKey == sourceKey &&
                    snapshot.RequestedCoordinate.Latitude == requestedLatitude &&
                    snapshot.RequestedCoordinate.Longitude == requestedLongitude &&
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

    // Simulerar observationshistoriken utan att ansluta till MongoDB
    private class FakeObservationRepository : IObservationRepository
    {
        public List<WeatherObservation> Items { get; } = [];

        public Task<IReadOnlyList<WeatherObservation>> GetHistoryAsync(
            string stationId,
            int parameterId,
            DateTimeOffset fromUtc,
            DateTimeOffset toUtc,
            CancellationToken cancellationToken = default)
        {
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