using Clarus.Application.Evaluation;
using Clarus.Application.Interfaces.Persistence;
using Clarus.Domain.Forecasts;
using Clarus.Domain.Locations;
using Clarus.Domain.Observations;

namespace Clarus.UnitTests.ForecastsTests;

// Verifierar jämförelser för vald väderdag och prognoshorisont
public class ForecastComparisonServiceTests
{
    private const string LocationName = "Malmö";
    private const string StationId = "52350";

    private static readonly GeographicCoordinate Coordinate =
        new(55.605, 13.0038);

    private static readonly TimeZoneInfo SwedishTimeZone =
        TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");

    private static readonly DateTimeOffset FixedNowUtc =
        new(2026, 10, 20, 22, 30, 0, TimeSpan.Zero);

    private static readonly DateOnly LastCompleteDate =
        new(2026, 10, 20);

    private static readonly string[] SourceKeys =
    [
        "smhi-snow",
        "met-norway",
        "dwd-icon"
    ];

    [Fact]
    public async Task GetComparisonsAsync_CompleteDay_ReturnsAllParametersAndSources()
    {
        var (service, forecasts, observations) = CreateContext();

        AddCompleteDay(
            forecasts,
            observations,
            LastCompleteDate);

        var result = await GetComparisonsAsync(service);

        Assert.Equal(LastCompleteDate, result.Date);
        Assert.Equal(216, result.Matches.Count);

        foreach (var parameterId in new[] { 1, 4, 7 })
        {
            var matches = result.Matches
                .Where(match => match.ParameterId == parameterId)
                .ToArray();

            Assert.Equal(72, matches.Length);

            foreach (var sourceKey in SourceKeys)
            {
                Assert.Equal(
                    24,
                    matches.Count(match => match.SourceKey == sourceKey));
            }
        }

        Assert.All(result.Matches, match =>
        {
            Assert.Equal(LocationName, match.LocationName);
            Assert.Equal(StationId, match.StationId);
            Assert.Equal(1, match.ForecastHorizonDays);
        });

        // Varje jämförelsetidpunkt ska använda samma observationer
        var groups = result.Matches.GroupBy(match => new
        {
            match.ParameterId,
            match.IntervalStartUtc,
            match.ObservedAtUtc
        });

        foreach (var group in groups)
        {
            var matches = group.ToArray();

            Assert.Equal(3, matches.Length);

            Assert.Equal(
                SourceKeys.OrderBy(source => source),
                matches.Select(match => match.SourceKey)
                    .OrderBy(source => source));

            Assert.All(matches, match =>
            {
                Assert.Equal(
                    matches[0].ObservedValue,
                    match.ObservedValue);

                Assert.Equal(
                    matches[0].ObservationIds,
                    match.ObservationIds);
            });
        }

        Assert.Equal(3, forecasts.QueryCount);
        Assert.Equal(3, observations.QueryCount);
    }

    [Fact]
    public async Task GetComparisonsAsync_ValidData_PreservesForecastAndObservedValues()
    {
        var (service, forecasts, observations) = CreateContext();

        AddCompleteDay(
            forecasts,
            observations,
            LastCompleteDate);

        var result = await GetComparisonsAsync(service);

        var temperature = Assert.Single(
            result.Matches,
            match => match.SourceKey == "smhi-snow" &&
                     match.ParameterId == 1 &&
                     match.ObservedAtUtc == ToUtc(LastCompleteDate));

        Assert.Equal(12.0, temperature.ForecastValue);
        Assert.Equal(10.0, temperature.ObservedValue);
        Assert.Equal(2.0,
            temperature.ForecastValue - temperature.ObservedValue,
            6);

        Assert.Null(temperature.IntervalStartUtc);
        Assert.Single(temperature.ObservationIds);

        var wind = Assert.Single(
            result.Matches,
            match => match.SourceKey == "met-norway" &&
                     match.ParameterId == 4 &&
                     match.ObservedAtUtc == ToUtc(LastCompleteDate));

        Assert.Equal(3.0, wind.ForecastValue);
        Assert.Equal(4.0, wind.ObservedValue);
        Assert.Equal(-1.0,
            wind.ForecastValue - wind.ObservedValue,
            6);

        var precipitation = Assert.Single(
            result.Matches,
            match => match.SourceKey == "dwd-icon" &&
                     match.ParameterId == 7 &&
                     match.IntervalStartUtc == ToUtc(LastCompleteDate));

        Assert.Equal(
            ToUtc(LastCompleteDate).AddHours(1),
            precipitation.ObservedAtUtc);

        Assert.Equal(0.7, precipitation.ForecastValue, 6);
        Assert.Equal(0.5, precipitation.ObservedValue, 6);

        Assert.Equal(
            0.2,
            precipitation.ForecastValue - precipitation.ObservedValue,
            6);

        Assert.Single(precipitation.ObservationIds);
    }

    [Fact]
    public async Task GetComparisonsAsync_WithoutDate_UsesLastCompletedSwedishDay()
    {
        var (service, forecasts, observations) = CreateContext();

        AddCompleteDay(
            forecasts,
            observations,
            LastCompleteDate);

        var result = await GetComparisonsAsync(service);

        Assert.Equal(new DateOnly(2026, 10, 20), result.Date);
        Assert.Equal(216, result.Matches.Count);
    }

    [Fact]
    public async Task GetComparisonsAsync_SelectedDate_ExcludesOtherDays()
    {
        var (service, forecasts, observations) = CreateContext();

        var earlierDate = new DateOnly(2026, 10, 19);

        AddCompleteDay(forecasts, observations, earlierDate);
        AddCompleteDay(forecasts, observations, LastCompleteDate);

        var result = await service.GetComparisonsAsync(
            LocationName,
            StationId,
            Coordinate,
            1,
            earlierDate);

        Assert.Equal(earlierDate, result.Date);
        Assert.Equal(216, result.Matches.Count);

        Assert.All(result.Matches, match =>
        {
            var comparisonTime =
                match.IntervalStartUtc ?? match.ObservedAtUtc;

            var swedishTime = TimeZoneInfo.ConvertTime(
                comparisonTime,
                SwedishTimeZone);

            Assert.Equal(
                earlierDate,
                DateOnly.FromDateTime(swedishTime.DateTime));
        });
    }

    [Fact]
    public async Task GetComparisonsAsync_SevenDayHorizon_ExcludesOtherHorizons()
    {
        var (service, forecasts, observations) = CreateContext();

        AddCompleteDay(
            forecasts,
            observations,
            LastCompleteDate,
            horizonDays: 1);

        AddCompleteDay(
            forecasts,
            observations,
            LastCompleteDate,
            horizonDays: 7,
            addObservations: false);

        var result = await service.GetComparisonsAsync(
            LocationName,
            StationId,
            Coordinate,
            7,
            LastCompleteDate);

        Assert.Equal(216, result.Matches.Count);

        Assert.All(result.Matches, match =>
            Assert.Equal(7, match.ForecastHorizonDays));

        Assert.Equal(
            216,
            result.Matches.Count(match =>
                match.ForecastHorizonDays == 7));
    }

    [Fact]
    public async Task GetComparisonsAsync_MissingSource_ReturnsNoComparisons()
    {
        var (service, forecasts, observations) = CreateContext();

        AddCompleteDay(
            forecasts,
            observations,
            LastCompleteDate,
            excludedSource: "dwd-icon");

        var result = await GetComparisonsAsync(service);

        // Inga ofullständiga jämförelser mellan källorna ska returneras
        Assert.Empty(result.Matches);
    }

    [Fact]
    public async Task GetComparisonsAsync_NoHistory_ReturnsEmptyComparisons()
    {
        var (service, forecasts, observations) = CreateContext();

        var result = await GetComparisonsAsync(service);

        Assert.Equal(LastCompleteDate, result.Date);
        Assert.Empty(result.Matches);
        Assert.Equal(3, forecasts.QueryCount);
        Assert.Equal(3, observations.QueryCount);
    }

    [Theory]
    [InlineData("2026-10-25T22:30:00Z", 2026, 10, 24)]
    [InlineData("2026-10-25T23:30:00Z", 2026, 10, 25)]
    public async Task GetComparisonsAsync_SwedishMidnight_UsesCompletedDay(
        string currentUtc,
        int year,
        int month,
        int day)
    {
        var (service, _, _) = CreateContext(
            DateTimeOffset.Parse(currentUtc));

        var result = await GetComparisonsAsync(service);

        Assert.Equal(
            new DateOnly(year, month, day),
            result.Date);
    }

    [Fact]
    public async Task GetComparisonsAsync_WinterTimeChange_Includes25Hours()
    {
        var currentUtc = DateTimeOffset.Parse(
            "2026-10-25T23:30:00Z");

        var (service, forecasts, observations) = CreateContext(
            currentUtc);

        var date = new DateOnly(2026, 10, 25);

        AddCompleteDay(forecasts, observations, date);

        var result = await GetComparisonsAsync(service);

        Assert.Equal(date, result.Date);
        Assert.Equal(225, result.Matches.Count);

        foreach (var parameterId in new[] { 1, 4, 7 })
        {
            foreach (var sourceKey in SourceKeys)
            {
                Assert.Equal(
                    25,
                    result.Matches.Count(match =>
                        match.ParameterId == parameterId &&
                        match.SourceKey == sourceKey));
            }
        }
    }

    [Theory]
    [InlineData(null, "52350")]
    [InlineData("", "52350")]
    [InlineData(" ", "52350")]
    [InlineData("Malmö", null)]
    [InlineData("Malmö", "")]
    [InlineData("Malmö", " ")]
    public async Task GetComparisonsAsync_MissingLocationOrStation_Throws(
        string? locationName,
        string? stationId)
    {
        var (service, _, _) = CreateContext();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.GetComparisonsAsync(
                locationName!,
                stationId!,
                Coordinate,
                1));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(8)]
    public async Task GetComparisonsAsync_InvalidHorizon_Throws(
        int horizonDays)
    {
        var (service, _, _) = CreateContext();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            service.GetComparisonsAsync(
                LocationName,
                StationId,
                Coordinate,
                horizonDays));
    }

    [Fact]
    public async Task GetComparisonsAsync_FutureDate_Throws()
    {
        var (service, forecasts, observations) = CreateContext();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            service.GetComparisonsAsync(
                LocationName,
                StationId,
                Coordinate,
                1,
                new DateOnly(2026, 10, 21)));

        Assert.Equal(0, forecasts.QueryCount);
        Assert.Equal(0, observations.QueryCount);
    }

    [Fact]
    public async Task GetComparisonsAsync_EmptyDate_Throws()
    {
        var (service, _, _) = CreateContext();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            service.GetComparisonsAsync(
                LocationName,
                StationId,
                Coordinate,
                1,
                default(DateOnly)));
    }

    [Fact]
    public async Task GetComparisonsAsync_DateBeforeSupportedRange_Throws()
    {
        var (service, _, _) = CreateContext();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            service.GetComparisonsAsync(
                LocationName,
                StationId,
                Coordinate,
                1,
                new DateOnly(1, 1, 7)));
    }

    [Fact]
    public async Task GetComparisonsAsync_MissingCoordinate_Throws()
    {
        var (service, _, _) = CreateContext();

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.GetComparisonsAsync(
                LocationName,
                StationId,
                null!,
                1));
    }

    [Fact]
    public async Task GetComparisonsAsync_TrimmedNames_ReturnsNormalizedValues()
    {
        var (service, forecasts, observations) = CreateContext();

        AddCompleteDay(
            forecasts,
            observations,
            LastCompleteDate);

        var result = await service.GetComparisonsAsync(
            " Malmö ",
            " 52350 ",
            Coordinate,
            1);

        Assert.Equal(216, result.Matches.Count);

        Assert.All(result.Matches, match =>
        {
            Assert.Equal(LocationName, match.LocationName);
            Assert.Equal(StationId, match.StationId);
        });
    }

    [Fact]
    public async Task GetComparisonsAsync_CancelledRequest_DoesNotQueryRepositories()
    {
        var (service, forecasts, observations) = CreateContext();

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.GetComparisonsAsync(
                LocationName,
                StationId,
                Coordinate,
                1,
                null,
                cancellation.Token));

        Assert.Equal(0, forecasts.QueryCount);
        Assert.Equal(0, observations.QueryCount);
    }

    [Fact]
    public async Task SelectComparisons_ExplicitHistoricalDate_PreservesMatches()
    {
        var (service, forecasts, observations) = CreateContext();
        var date = LastCompleteDate.AddDays(-10);
        AddCompleteDay(forecasts, observations, date);

        var matchingService = new ForecastObservationMatchingService(
            forecasts, observations, SwedishTimeZone);

        var matches = await matchingService.GetMatchesAsync(
            LocationName, StationId, Coordinate.Latitude,
            Coordinate.Longitude, date, date);

        var result = service.SelectComparisons(matches, 1, date);

        Assert.Equal(date, result.Date);
        Assert.NotEmpty(result.Matches);
        Assert.All(result.Matches, match =>
            Assert.Equal(1, match.ForecastHorizonDays));
    }

    private static (
        ForecastComparisonService Service,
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

        var service = new ForecastComparisonService(
            matchingService,
            new FixedTimeProvider(currentUtc ?? FixedNowUtc),
            SwedishTimeZone);

        return (service, forecasts, observations);
    }

    private static Task<(
        DateOnly Date,
        IReadOnlyList<Clarus.Application.Models.ForecastObservationMatch> Matches)>
        GetComparisonsAsync(ForecastComparisonService service)
    {
        return service.GetComparisonsAsync(
            LocationName,
            StationId,
            Coordinate,
            1);
    }

    // Skapar prognoser och observationer för ett helt svenskt kalenderdygn
    private static void AddCompleteDay(
        FakeForecastRepository forecasts,
        FakeObservationRepository observations,
        DateOnly date,
        int horizonDays = 1,
        bool addObservations = true,
        string? excludedSource = null)
    {
        var dayStartUtc = ToUtc(date);
        var dayEndUtc = ToUtc(date.AddDays(1));

        var hours = (int)(dayEndUtc - dayStartUtc).TotalHours;

        var retrievedAtUtc = ToUtc(
            date.AddDays(-horizonDays),
            new TimeOnly(6, 0));

        foreach (var sourceKey in SourceKeys)
        {
            if (sourceKey == excludedSource)
            {
                continue;
            }

            var values = new List<ForecastTimePoint>();

            for (var hour = 0; hour <= hours; hour++)
            {
                var validAt = dayStartUtc.AddHours(hour);

                double? temperature = hour < hours
                    ? sourceKey == "smhi-snow" ? 12.0 : 10.0
                    : null;

                double? wind = hour < hours
                    ? sourceKey == "met-norway" ? 3.0 : 4.0
                    : null;

                double? precipitation = hour > 0
                    ? (hour - 1) % 2 == 0
                        ? sourceKey == "dwd-icon" ? 0.7 : 0.5
                        : 0.0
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

        if (!addObservations)
        {
            return;
        }

        for (var hour = 0; hour < hours; hour++)
        {
            var observedAt = dayStartUtc.AddHours(hour);

            observations.Items.Add(
                CreateObservation(1, observedAt, 10.0));

            observations.Items.Add(
                CreateObservation(4, observedAt, 4.0));

            observations.Items.Add(
                CreateObservation(
                    7,
                    observedAt.AddHours(1),
                    hour % 2 == 0 ? 0.5 : 0.0));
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

    // Simulerar historiska prognoser utan databasanslutning
    private class FakeForecastRepository : IForecastRepository
    {
        public List<ForecastSnapshot> Items { get; } = [];

        public int QueryCount { get; private set; }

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

    // Simulerar observerade vädervärden utan databasanslutning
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
