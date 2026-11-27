using Clarus.Application.Evaluation;
using Clarus.Application.Interfaces.Persistence;
using Clarus.Domain.Forecasts;
using Clarus.Domain.Locations;
using Clarus.Domain.Observations;

namespace Clarus.UnitTests.ForecastsTests;

// Verifierar rangordning, datum och hantering av saknat underlag
public class SourceRankingServiceTests
{
    private const string LocationName = "Malmö";
    private const string StationId = "52350";

    private static readonly GeographicCoordinate Coordinate =
        new(55.605, 13.0038);

    private static readonly DateTimeOffset ObservationDayStartUtc =
        new(2026, 10, 19, 22, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset ForecastRetrievedAtUtc =
        new(2026, 10, 19, 6, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset FixedNowUtc =
        new(2026, 10, 20, 22, 30, 0, TimeSpan.Zero);

    private static readonly string[] SourceKeys =
    [
        "smhi-snow",
        "met-norway",
        "dwd-icon"
    ];

    [Fact]
    public async Task GetRankingsAsync_ValidData_RanksSourcesAndHandlesTies()
    {
        var (service, forecasts, observations) = CreateContext();

        AddCompleteHistory(forecasts, observations);

        var result = await GetRankingsAsync(service);

        Assert.Equal(LocationName, result.LocationName);
        Assert.Equal(StationId, result.StationId);
        Assert.Equal(1, result.ForecastHorizonDays);
        Assert.Equal(new DateOnly(2026, 9, 21), result.FirstObservationDate);
        Assert.Equal(new DateOnly(2026, 10, 20), result.LastObservationDate);
        Assert.Equal(3, result.Rankings.Count);

        var rankings = result.Rankings.ToDictionary(
            entry => entry.Accuracy.SourceKey);

        // SMHI har högst betyg och övriga två delar andraplatsen
        Assert.Equal(1, rankings["smhi-snow"].Rank);
        Assert.Equal(2, rankings["met-norway"].Rank);
        Assert.Equal(2, rankings["dwd-icon"].Rank);

        Assert.Equal(
            10.0,
            rankings["smhi-snow"].Accuracy.TotalScore!.Value,
            6);

        Assert.Equal(
            20.0 / 3.0,
            rankings["met-norway"].Accuracy.TotalScore!.Value,
            6);

        Assert.Equal(
            20.0 / 3.0,
            rankings["dwd-icon"].Accuracy.TotalScore!.Value,
            6);

        Assert.Equal(
            "smhi-snow",
            result.Rankings[0].Accuracy.SourceKey);

        foreach (var entry in result.Rankings)
        {
            Assert.Equal(24, entry.Accuracy.Temperature.ComparisonCount);
            Assert.Equal(24, entry.Accuracy.Wind.ComparisonCount);
            Assert.Equal(24, entry.Accuracy.Precipitation.ComparisonCount);
            Assert.Null(entry.Accuracy.TotalScoreUnavailableReason);
        }

        Assert.Equal(
            0.0,
            rankings["met-norway"].Accuracy.Temperature.HitRate!.Value,
            6);

        Assert.Equal(
            0.0,
            rankings["dwd-icon"].Accuracy.Wind.HitRate!.Value,
            6);
    }

    [Fact]
    public async Task GetRankingsAsync_NoHistory_ReturnsSourcesWithoutRanks()
    {
        var (service, _, _) = CreateContext();

        var result = await GetRankingsAsync(service);

        Assert.Equal(3, result.Rankings.Count);

        Assert.Equal(
            SourceKeys.OrderBy(source => source),
            result.Rankings.Select(entry => entry.Accuracy.SourceKey));

        foreach (var entry in result.Rankings)
        {
            Assert.Null(entry.Rank);
            Assert.Null(entry.Accuracy.TotalScore);
            Assert.NotNull(entry.Accuracy.TotalScoreUnavailableReason);
            Assert.Equal(0, entry.Accuracy.Temperature.ComparisonCount);
            Assert.Equal(0, entry.Accuracy.Wind.ComparisonCount);
            Assert.Equal(0, entry.Accuracy.Precipitation.ComparisonCount);
        }
    }

    [Fact]
    public async Task GetRankingsAsync_OtherHorizon_ExcludesFirstDayScores()
    {
        var (service, forecasts, observations) = CreateContext();

        AddCompleteHistory(forecasts, observations);

        var result = await service.GetRankingsAsync(
            LocationName,
            StationId,
            Coordinate,
            7);

        Assert.Equal(7, result.ForecastHorizonDays);
        Assert.Equal(3, result.Rankings.Count);

        Assert.All(result.Rankings, entry =>
        {
            Assert.Null(entry.Rank);
            Assert.Null(entry.Accuracy.TotalScore);
            Assert.Equal(7, entry.Accuracy.ForecastHorizonDays);
            Assert.Equal(0, entry.Accuracy.Temperature.ComparisonCount);
        });
    }

    [Fact]
    public async Task GetRankingsAsync_SwedishMidnight_UsesLastCompletedDay()
    {
        var (service, _, _) = CreateContext(
            new DateTimeOffset(2026, 10, 20, 21, 30, 0, TimeSpan.Zero));

        var result = await GetRankingsAsync(service);

        // 21:30 UTC motsvarar 23:30 svensk tid den 20 oktober
        Assert.Equal(new DateOnly(2026, 10, 19), result.LastObservationDate);
        Assert.Equal(new DateOnly(2026, 9, 20), result.FirstObservationDate);
    }

    [Theory]
    [InlineData(null, "52350")]
    [InlineData("", "52350")]
    [InlineData(" ", "52350")]
    [InlineData("Malmö", null)]
    [InlineData("Malmö", "")]
    [InlineData("Malmö", " ")]
    public async Task GetRankingsAsync_MissingLocationOrStation_Throws(
        string? locationName,
        string? stationId)
    {
        var (service, _, _) = CreateContext();

        await Assert.ThrowsAsync<ArgumentException>(
            () => service.GetRankingsAsync(
                locationName!,
                stationId!,
                Coordinate,
                1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(8)]
    public async Task GetRankingsAsync_InvalidHorizon_Throws(
        int horizonDays)
    {
        var (service, _, _) = CreateContext();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => service.GetRankingsAsync(
                LocationName,
                StationId,
                Coordinate,
                horizonDays));
    }

    [Fact]
    public async Task GetRankingsAsync_MissingCoordinate_Throws()
    {
        var (service, _, _) = CreateContext();

        await Assert.ThrowsAsync<ArgumentNullException>(
            () => service.GetRankingsAsync(
                LocationName,
                StationId,
                null!,
                1));
    }

    [Fact]
    public async Task GetRankingsAsync_CancelledRequest_StopsProcessing()
    {
        var (service, _, _) = CreateContext();

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.GetRankingsAsync(
                LocationName,
                StationId,
                Coordinate,
                1,
                cancellation.Token));
    }

    [Fact]
    public void RankAccuracyResults_ExplicitDate_RanksAllSevenHorizons()
    {
        var (service, _, _) = CreateContext();
        var date = new DateOnly(2025, 5, 12);
        var accuracy = new ForecastAccuracyScoringService().Calculate(
            [], LocationName, StationId, date);

        var rankings = service.RankAccuracyResults(
            accuracy, LocationName, StationId);

        Assert.Equal(7, rankings.Count);
        Assert.All(rankings, result =>
        {
            Assert.Equal(date, result.LastObservationDate);
            Assert.Equal(3, result.Rankings.Count);
            Assert.All(result.Rankings, entry => Assert.Null(entry.Rank));
        });
    }

    private static (
        SourceRankingService Service,
        FakeForecastRepository Forecasts,
        FakeObservationRepository Observations) CreateContext(
            DateTimeOffset? currentUtc = null)
    {
        var forecasts = new FakeForecastRepository();
        var observations = new FakeObservationRepository();

        var timeZone =
            TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");

        var matchingService = new ForecastObservationMatchingService(
            forecasts,
            observations,
            timeZone);

        var service = new SourceRankingService(
            matchingService,
            new ForecastAccuracyScoringService(),
            new FixedTimeProvider(currentUtc ?? FixedNowUtc),
            timeZone);

        return (service, forecasts, observations);
    }

    private static Task<Clarus.Application.Models.SourceRankingResult>
        GetRankingsAsync(SourceRankingService service)
    {
        return service.GetRankingsAsync(
            LocationName,
            StationId,
            Coordinate,
            1);
    }

    // Skapar 24 jämförelser för varje parameter och prognoskälla
    private static void AddCompleteHistory(
        FakeForecastRepository forecasts,
        FakeObservationRepository observations)
    {
        foreach (var sourceKey in SourceKeys)
        {
            var temperatureOffset =
                sourceKey == "met-norway" ? 3.0 : 0.0;

            var windOffset =
                sourceKey == "dwd-icon" ? 3.0 : 0.0;

            var values = Enumerable.Range(0, 25)
                .Select(hour =>
                {
                    var validAt = ObservationDayStartUtc
                        .AddHours(hour);

                    double? temperature = hour < 24
                        ? 10.0 + temperatureOffset
                        : null;

                    double? wind = hour < 24
                        ? 4.0 + windOffset
                        : null;

                    double? precipitation = hour > 0
                        ? (hour - 1) % 2 == 0 ? 0.5 : 0.0
                        : null;

                    return new ForecastTimePoint(
                        validAt,
                        hour > 0 ? validAt.AddHours(-1) : null,
                        temperature,
                        wind,
                        precipitation);
                })
                .ToArray();

            forecasts.Items.Add(new ForecastSnapshot(
                Guid.NewGuid(),
                sourceKey,
                Coordinate,
                Coordinate,
                ForecastRetrievedAtUtc,
                null,
                null,
                values));
        }

        for (var hour = 0; hour < 24; hour++)
        {
            var observedAt = ObservationDayStartUtc
                .AddHours(hour);

            observations.Items.Add(
                CreateObservation(1, observedAt, 10.0));

            observations.Items.Add(
                CreateObservation(4, observedAt, 4.0));

            var precipitation = hour % 2 == 0 ? 0.5 : 0.0;

            observations.Items.Add(CreateObservation(
                7,
                observedAt.AddHours(1),
                precipitation));
        }
    }

    private static WeatherObservation CreateObservation(
        int parameterId,
        DateTimeOffset observedAt,
        double value)
    {
        var intervalStart = parameterId == 7
            ? observedAt.AddHours(-1)
            : (DateTimeOffset?)null;

        var unit = parameterId switch
        {
            1 => "celsius",
            4 => "meter per sekund",
            7 => "millimeter",
            _ => throw new ArgumentOutOfRangeException(
                nameof(parameterId))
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
            "G",
            observedAt.AddDays(1));
    }

    private class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _utcNow;

        public FixedTimeProvider(DateTimeOffset utcNow)
        {
            _utcNow = utcNow;
        }

        public override DateTimeOffset GetUtcNow() => _utcNow;
    }

    // Simulerar prognoshistorik utan databasanslutning
    private class FakeForecastRepository : IForecastRepository
    {
        public List<ForecastSnapshot> Items { get; } = [];

        public Task<IReadOnlyList<ForecastSnapshot>> GetHistoryAsync(
            string sourceKey,
            double requestedLatitude,
            double requestedLongitude,
            DateTimeOffset fromUtc,
            DateTimeOffset toUtc,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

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

    // Simulerar observationer och filtrerar enligt repository-kontraktet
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
            cancellationToken.ThrowIfCancellationRequested();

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
