using Clarus.Application.Evaluation;
using Clarus.Application.Interfaces.Persistence;
using Clarus.Domain.Forecasts;
using Clarus.Domain.Locations;
using Clarus.Domain.Observations;

namespace Clarus.UnitTests.ForecastsTests;

// Verifierar historiska betyg, rullande perioder och datumhantering
public class AccuracyHistoryServiceTests
{
    private const string LocationName = "Malmö";
    private const string StationId = "52350";

    private static readonly GeographicCoordinate Coordinate =
        new(55.605, 13.0038);

    private static readonly TimeZoneInfo SwedishTimeZone =
        TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");

    private static readonly DateTimeOffset FixedNowUtc =
        new(2026, 10, 20, 22, 30, 0, TimeSpan.Zero);

    private static readonly DateOnly LastDate =
        new(2026, 10, 20);

    private static readonly string[] SourceKeys =
    [
        "smhi-snow",
        "met-norway",
        "dwd-icon"
    ];

    [Theory]
    [InlineData(7)]
    [InlineData(14)]
    [InlineData(21)]
    [InlineData(30)]
    public async Task GetHistoryAsync_ValidDisplayDays_ReturnsDailyPoints(
        int days)
    {
        var (service, _, _) = CreateContext();

        var result = await GetHistoryAsync(service, days);

        Assert.Equal(LocationName, result.LocationName);
        Assert.Equal(StationId, result.StationId);
        Assert.Equal(1, result.ForecastHorizonDays);
        Assert.Equal(30, result.RollingWindowDays);
        Assert.Equal(LastDate, result.LastDate);
        Assert.Equal(LastDate.AddDays(-(days - 1)), result.FirstDate);
        Assert.Equal(days * 3, result.Points.Count);

        var pointsByDate = result.Points
            .GroupBy(point => point.WindowEndDate)
            .OrderBy(group => group.Key)
            .ToArray();

        Assert.Equal(days, pointsByDate.Length);

        for (var index = 0; index < days; index++)
        {
            var group = pointsByDate[index];

            Assert.Equal(result.FirstDate.AddDays(index), group.Key);
            Assert.Equal(3, group.Count());

            Assert.Equal(
                SourceKeys.OrderBy(source => source),
                group.Select(point => point.SourceKey)
                    .OrderBy(source => source));
        }
    }

    [Fact]
    public async Task GetHistoryAsync_RollingWindow_ExcludesOlderObservations()
    {
        var (service, forecasts, observations) = CreateContext();

        // Den första dagen ska falla utanför nästa dags 30-dagarsfönster
        AddCompleteDay(
            forecasts,
            observations,
            new DateOnly(2026, 9, 15));

        // SMHI missar temperaturen den här dagen
        AddCompleteDay(
            forecasts,
            observations,
            new DateOnly(2026, 10, 14),
            smhiTemperatureOffset: 3);

        AddCompleteDay(
            forecasts,
            observations,
            new DateOnly(2026, 10, 20));

        var result = await GetHistoryAsync(service, 7);

        var first = GetPoint(
            result,
            new DateOnly(2026, 10, 14),
            "smhi-snow");

        var next = GetPoint(
            result,
            new DateOnly(2026, 10, 15),
            "smhi-snow");

        var last = GetPoint(
            result,
            new DateOnly(2026, 10, 20),
            "smhi-snow");

        // 14 oktober omfattar 15 september och 14 oktober
        Assert.Equal(48, first.TemperatureComparisonCount);
        Assert.Equal(48, first.WindComparisonCount);
        Assert.Equal(48, first.PrecipitationComparisonCount);

        // 15 september har fallit utanför nästa fönster
        Assert.Equal(24, next.TemperatureComparisonCount);
        Assert.Equal(24, next.WindComparisonCount);
        Assert.Equal(24, next.PrecipitationComparisonCount);

        // 20 oktober omfattar 14 och 20 oktober
        Assert.Equal(48, last.TemperatureComparisonCount);
        Assert.Equal(48, last.WindComparisonCount);
        Assert.Equal(48, last.PrecipitationComparisonCount);

        Assert.Equal(5.0, first.TemperatureScore!.Value, 6);
        Assert.Equal(0.0, next.TemperatureScore!.Value, 6);
        Assert.Equal(5.0, last.TemperatureScore!.Value, 6);

        Assert.Equal(25.0 / 3.0, first.TotalScore!.Value, 6);
        Assert.Equal(20.0 / 3.0, next.TotalScore!.Value, 6);
        Assert.Equal(25.0 / 3.0, last.TotalScore!.Value, 6);

        Assert.Null(first.TotalScoreUnavailableReason);
        Assert.Null(next.TotalScoreUnavailableReason);
        Assert.Null(last.TotalScoreUnavailableReason);

        // Övriga källor behåller full träffsäkerhet
        foreach (var sourceKey in SourceKeys.Where(
            source => source != "smhi-snow"))
        {
            var point = GetPoint(
                result,
                new DateOnly(2026, 10, 20),
                sourceKey);

            Assert.Equal(10.0, point.TotalScore!.Value, 6);
        }
    }

    [Fact]
    public async Task GetHistoryAsync_NoHistory_ReturnsMissingScores()
    {
        var (service, _, _) = CreateContext();

        var result = await GetHistoryAsync(service, 7);

        Assert.Equal(21, result.Points.Count);

        Assert.All(result.Points, point =>
        {
            Assert.Null(point.TotalScore);
            Assert.NotNull(point.TotalScoreUnavailableReason);

            Assert.Null(point.TemperatureScore);
            Assert.Equal(0, point.TemperatureComparisonCount);

            Assert.Null(point.WindScore);
            Assert.Equal(0, point.WindComparisonCount);

            Assert.Null(point.PrecipitationScore);
            Assert.Equal(0, point.PrecipitationComparisonCount);
        });
    }

    [Fact]
    public async Task GetHistoryAsync_OtherHorizon_DoesNotMixComparisons()
    {
        var (service, forecasts, observations) = CreateContext();

        AddCompleteDay(
            forecasts,
            observations,
            LastDate);

        var result = await service.GetHistoryAsync(
            LocationName,
            StationId,
            Coordinate,
            7,
            7);

        Assert.Equal(7, result.ForecastHorizonDays);
        Assert.Equal(21, result.Points.Count);

        Assert.All(result.Points, point =>
        {
            Assert.Null(point.TotalScore);
            Assert.Equal(0, point.TemperatureComparisonCount);
            Assert.Equal(0, point.WindComparisonCount);
            Assert.Equal(0, point.PrecipitationComparisonCount);
        });
    }

    [Fact]
    public async Task GetHistoryAsync_ThirtyDays_QueriesRepositoriesOnce()
    {
        var (service, forecasts, observations) = CreateContext();

        var result = await GetHistoryAsync(service, 30);

        // 59 väderdagar behövs för 30 rullande 30-dagarsbetyg
        Assert.Equal(new DateOnly(2026, 9, 21), result.FirstDate);
        Assert.Equal(3, forecasts.QueryCount);
        Assert.Equal(3, observations.QueryCount);

        Assert.Equal(
            new DateOnly(2026, 8, 23),
            forecasts.FirstRequestedObservationDate);
    }

    [Theory]
    [InlineData("2026-10-25T22:30:00Z", 2026, 10, 24)]
    [InlineData("2026-10-25T23:30:00Z", 2026, 10, 25)]
    public async Task GetHistoryAsync_SwedishMidnight_UsesLastCompletedDay(
        string currentUtc,
        int year,
        int month,
        int day)
    {
        var (service, _, _) = CreateContext(
            DateTimeOffset.Parse(currentUtc));

        var result = await GetHistoryAsync(service, 7);

        Assert.Equal(
            new DateOnly(year, month, day),
            result.LastDate);
    }

    [Fact]
    public async Task GetHistoryAsync_WinterTimeChange_Counts25Hours()
    {
        var currentUtc = new DateTimeOffset(
            2026, 10, 25, 23, 30, 0, TimeSpan.Zero);

        var (service, forecasts, observations) = CreateContext(currentUtc);

        AddCompleteDay(
            forecasts,
            observations,
            new DateOnly(2026, 10, 25));

        var result = await GetHistoryAsync(service, 7);

        foreach (var sourceKey in SourceKeys)
        {
            var point = GetPoint(
                result,
                new DateOnly(2026, 10, 25),
                sourceKey);

            Assert.Equal(25, point.TemperatureComparisonCount);
            Assert.Equal(25, point.WindComparisonCount);
            Assert.Equal(25, point.PrecipitationComparisonCount);
            Assert.Equal(10.0, point.TotalScore!.Value, 6);
        }
    }

    [Theory]
    [InlineData(null, "52350")]
    [InlineData("", "52350")]
    [InlineData(" ", "52350")]
    [InlineData("Malmö", null)]
    [InlineData("Malmö", "")]
    [InlineData("Malmö", " ")]
    public async Task GetHistoryAsync_MissingLocationOrStation_Throws(
        string? locationName,
        string? stationId)
    {
        var (service, _, _) = CreateContext();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.GetHistoryAsync(
                locationName!,
                stationId!,
                Coordinate,
                1,
                7));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(8)]
    public async Task GetHistoryAsync_InvalidHorizon_Throws(
        int horizonDays)
    {
        var (service, _, _) = CreateContext();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            service.GetHistoryAsync(
                LocationName,
                StationId,
                Coordinate,
                horizonDays,
                7));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(22)]
    [InlineData(31)]
    public async Task GetHistoryAsync_InvalidDisplayDays_Throws(
        int days)
    {
        var (service, _, _) = CreateContext();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            GetHistoryAsync(service, days));
    }

    [Fact]
    public async Task GetHistoryAsync_MissingCoordinate_Throws()
    {
        var (service, _, _) = CreateContext();

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.GetHistoryAsync(
                LocationName,
                StationId,
                null!,
                1,
                7));
    }

    [Fact]
    public async Task GetHistoryAsync_TrimmedNames_ReturnsNormalizedValues()
    {
        var (service, _, _) = CreateContext();

        var result = await service.GetHistoryAsync(
            " Malmö ",
            " 52350 ",
            Coordinate,
            1,
            7);

        Assert.Equal(LocationName, result.LocationName);
        Assert.Equal(StationId, result.StationId);
    }

    [Fact]
    public async Task GetHistoryAsync_CancelledRequest_DoesNotQueryRepositories()
    {
        var (service, forecasts, observations) = CreateContext();

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.GetHistoryAsync(
                LocationName,
                StationId,
                Coordinate,
                1,
                7,
                cancellation.Token));

        Assert.Equal(0, forecasts.QueryCount);
        Assert.Equal(0, observations.QueryCount);
    }

    [Fact]
    public async Task CalculateAccuracyWindows_ExplicitRange_ReusesMatchedDays()
    {
        var (service, forecasts, observations) = CreateContext();
        var date = new DateOnly(2025, 5, 12);
        AddCompleteDay(forecasts, observations, date);

        var matchingService = new ForecastObservationMatchingService(
            forecasts, observations, SwedishTimeZone);

        var matches = await matchingService.GetMatchesAsync(
            LocationName, StationId, Coordinate.Latitude,
            Coordinate.Longitude, date, date.AddDays(1));

        var windows = service.CalculateAccuracyWindows(
            matches, LocationName, StationId, date, date.AddDays(1));

        Assert.Equal(2, windows.Count);
        Assert.All(windows.Values, results => Assert.Equal(21, results.Count));
        Assert.All(windows[date], result =>
            Assert.Equal(
                result.ForecastHorizonDays == 1 ? 24 : 0,
                result.Temperature.ComparisonCount));
        Assert.All(windows[date.AddDays(1)], result =>
            Assert.Equal(
                result.ForecastHorizonDays == 1 ? 24 : 0,
                result.Temperature.ComparisonCount));
    }

    private static (
        AccuracyHistoryService Service,
        FakeForecastRepository Forecasts,
        FakeObservationRepository Observations) CreateContext(
            DateTimeOffset? currentUtc = null)
    {
        var forecasts = new FakeForecastRepository();
        var observations = new FakeObservationRepository();

        var matchingService = new ForecastObservationMatchingService(
            forecasts,
            observations,
            SwedishTimeZone);

        var service = new AccuracyHistoryService(
            matchingService,
            new ForecastAccuracyScoringService(),
            new FixedTimeProvider(currentUtc ?? FixedNowUtc),
            SwedishTimeZone);

        return (service, forecasts, observations);
    }

    private static Task<Clarus.Application.Models.AccuracyHistoryResult>
        GetHistoryAsync(AccuracyHistoryService service, int days)
    {
        return service.GetHistoryAsync(
            LocationName,
            StationId,
            Coordinate,
            1,
            days);
    }

    private static Clarus.Application.Models.AccuracyHistoryPoint
        GetPoint(
            Clarus.Application.Models.AccuracyHistoryResult result,
            DateOnly date,
            string sourceKey)
    {
        return Assert.Single(
            result.Points,
            point => point.WindowEndDate == date &&
                     point.SourceKey == sourceKey);
    }

    // Skapar fullständiga timvärden för samtliga prognoskällor
    private static void AddCompleteDay(
        FakeForecastRepository forecasts,
        FakeObservationRepository observations,
        DateOnly date,
        double smhiTemperatureOffset = 0)
    {
        var dayStartUtc = ToUtc(date);
        var dayEndUtc = ToUtc(date.AddDays(1));

        var hours = (int)(dayEndUtc - dayStartUtc).TotalHours;
        var retrievedAtUtc = ToUtc(
            date.AddDays(-1),
            new TimeOnly(6, 0));

        foreach (var sourceKey in SourceKeys)
        {
            var temperatureOffset = sourceKey == "smhi-snow"
                ? smhiTemperatureOffset
                : 0;

            var values = new List<ForecastTimePoint>();

            for (var hour = 0; hour <= hours; hour++)
            {
                var validAt = dayStartUtc.AddHours(hour);

                double? temperature = hour < hours
                    ? 10.0 + temperatureOffset
                    : null;

                double? wind = hour < hours ? 4.0 : null;

                double? precipitation = hour > 0
                    ? (hour - 1) % 2 == 0 ? 0.5 : 0.0
                    : null;

                values.Add(new ForecastTimePoint(
                    validAt,
                    hour > 0 ? validAt.AddHours(-1) : null,
                    temperature,
                    wind,
                    precipitation));
            }

            forecasts.Items.Add(new ForecastSnapshot(
                Guid.NewGuid(),
                sourceKey,
                Coordinate,
                Coordinate,
                retrievedAtUtc,
                null,
                null,
                values));
        }

        for (var hour = 0; hour < hours; hour++)
        {
            var observedAt = dayStartUtc.AddHours(hour);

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

    private static DateTimeOffset ToUtc(
        DateOnly date,
        TimeOnly? time = null)
    {
        var localDateTime = date.ToDateTime(
            time ?? TimeOnly.MinValue);

        return new DateTimeOffset(
            TimeZoneInfo.ConvertTimeToUtc(
                localDateTime,
                SwedishTimeZone));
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

        public int QueryCount { get; private set; }

        public DateOnly? FirstRequestedObservationDate { get; private set; }

        public Task<IReadOnlyList<ForecastSnapshot>> GetHistoryAsync(
            string sourceKey,
            double requestedLatitude,
            double requestedLongitude,
            DateTimeOffset fromUtc,
            DateTimeOffset toUtc,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            QueryCount++;

            var localForecastStart = TimeZoneInfo.ConvertTime(
                fromUtc,
                SwedishTimeZone);

            FirstRequestedObservationDate = DateOnly
                .FromDateTime(localForecastStart.DateTime)
                .AddDays(7);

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

    // Simulerar observationshistorik utan databasanslutning
    private class FakeObservationRepository : IObservationRepository
    {
        public List<WeatherObservation> Items { get; } = [];

        public int QueryCount { get; private set; }

        public Task<IReadOnlyList<WeatherObservation>> GetHistoryAsync(
            string stationId,
            int parameterId,
            DateTimeOffset fromUtc,
            DateTimeOffset toUtc,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            QueryCount++;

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
