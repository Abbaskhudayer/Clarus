using Clarus.Application.Forecasts;
using Clarus.Application.Interfaces.Persistence;
using Clarus.Domain.Forecasts;
using Clarus.Domain.Locations;

namespace Clarus.UnitTests.ForecastsTests;

public class DailyForecastServiceTests
{
    private static readonly GeographicCoordinate Coordinate = new(55.605, 13.0038);
    private static readonly TimeZoneInfo Stockholm = TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");

    [Theory]
    [InlineData("2026-03-28T12:00:00Z", 23)]
    [InlineData("2026-10-24T12:00:00Z", 25)]
    public async Task SwedishDaylightSavingDay_UsesActualDayLength(string now, int hours)
    {
        var date = DateOnly.FromDateTime(DateTime.Parse(now).AddDays(1));
        var start = LocalMidnight(date);
        var end = LocalMidnight(date.AddDays(1));
        Assert.Equal(hours, (end - start).TotalHours);

        var repository = new Repository();
        foreach (var source in Sources)
            repository.Snapshots[source] = Snapshot(source, Hourly(start.AddHours(-1), end.AddHours(1), 10, 4, 1));

        var result = await Service(repository, now).GetAsync("Malmö", Coordinate);
        Assert.Equal(date, result.Days[0].Date);
        Assert.Equal(date.AddDays(6), result.Days[6].Date);
        Assert.All(result.Days[0].Sources, source =>
        {
            Assert.True(source.HasSufficientCoverage);
            Assert.Equal(10, source.Temperature.Value);
            Assert.Equal(hours, source.Precipitation.Value);
        });
        Assert.Equal(3, repository.Requests.Count);
    }

    [Fact]
    public async Task PointMean_WeightsVariableIntervalsAndClipsAtMidnight()
    {
        var start = LocalMidnight(new DateOnly(2026, 12, 3));
        var points = new[]
        {
            Point(start.AddHours(-6), start.AddHours(-12), 0, 0, 0),
            Point(start, start.AddHours(-6), 0, 0, 0),
            Point(start.AddHours(6), start, 10, 2, 0),
            Point(start.AddHours(18), start.AddHours(6), 20, 4, 0),
            Point(start.AddHours(24), start.AddHours(18), 30, 6, 0),
            Point(start.AddHours(30), start.AddHours(24), 30, 6, 0)
        };
        var repository = new Repository();
        repository.Snapshots["smhi-snow"] = Snapshot("smhi-snow", points);
        var day = (await Service(repository).GetAsync("Malmö", Coordinate)).Days[0];
        var source = day.Sources[0];
        Assert.True(source.HasSufficientCoverage);
        Assert.Equal((0 * 3d + 10 * 9 + 20 * 9 + 30 * 3) / 24, source.Temperature.Value!.Value, 8);
        Assert.Equal((0 * 3d + 2 * 9 + 4 * 9 + 6 * 3) / 24, source.Wind.Value!.Value, 8);
        Assert.Equal(0, source.Precipitation.Value);
    }

    [Fact]
    public async Task CrossingPositiveRain_HasCoverageButNoExactSum()
    {
        var start = LocalMidnight(new DateOnly(2026, 12, 3));
        var points = Hourly(start.AddHours(-1), start.AddHours(25), 10, 4, 0).ToArray();
        points[2] = Point(start.AddHours(1), start.AddMinutes(-30), 10, 4, 2);
        var repository = new Repository();
        repository.Snapshots["dwd-icon"] = Snapshot("dwd-icon", points);
        var source = (await Service(repository).GetAsync("Malmö", Coordinate)).Days[0].Sources[2];
        Assert.True(source.HasSufficientCoverage);
        Assert.True(source.Precipitation.HasCoverage);
        Assert.Null(source.Precipitation.Value);
        Assert.NotNull(source.Precipitation.UnavailableReason);
    }

    [Fact]
    public async Task MissingValuesAndGaps_DoNotBecomeZero()
    {
        var start = LocalMidnight(new DateOnly(2026, 12, 3));
        var points = Hourly(start.AddHours(-1), start.AddHours(25), 0, 0, 0).ToList();
        points[10] = Point(points[10].ValidAtUtc, points[10].PrecipitationIntervalStartUtc, null, 0, 0);
        points.RemoveAt(15);
        var repository = new Repository();
        repository.Snapshots["dwd-icon"] = Snapshot("dwd-icon", points);
        var source = (await Service(repository).GetAsync("Malmö", Coordinate)).Days[0].Sources[2];
        Assert.False(source.HasSufficientCoverage);
        Assert.Null(source.Temperature.Value);
        Assert.False(source.Temperature.HasCoverage);
        Assert.Null(source.Wind.Value);
        Assert.False(source.Precipitation.HasCoverage);
    }

    [Fact]
    public async Task SevenDays_UsesSameCoverageRulesIncludingLastDay()
    {
        var start = LocalMidnight(new DateOnly(2026, 12, 3));
        var repository = new Repository();
        foreach (var source in Sources)
            repository.Snapshots[source] = Snapshot(source, Hourly(start.AddHours(-1), start.AddDays(7).AddHours(1), 0, 0, 0));
        var days = (await Service(repository).GetAsync("Malmö", Coordinate)).Days;
        Assert.Equal(7, days.Count);
        Assert.All(days, day => Assert.All(day.Sources, source => Assert.True(source.HasSufficientCoverage)));
        Assert.Equal(7, days[6].HorizonDays);

        repository.Snapshots["dwd-icon"] = Snapshot("dwd-icon", Hourly(start.AddHours(-1), start.AddDays(6), 0, 0, 0));
        days = (await Service(repository).GetAsync("Malmö", Coordinate)).Days;
        Assert.All(days.Take(5), day => Assert.True(day.Sources[2].HasSufficientCoverage));
        Assert.False(days[6].Sources[2].HasSufficientCoverage);
    }

    [Fact]
    public async Task SwedishBaseDate_CanDifferFromUtcDate()
    {
        var result = await Service(new Repository(), "2026-12-02T23:30:00Z").GetAsync("Malmö", Coordinate);
        Assert.Equal(new DateOnly(2026, 12, 3), result.BaseDate);
        Assert.Equal(new DateOnly(2026, 12, 4), result.Days[0].Date);
        Assert.All(result.Days[0].Sources, source =>
        {
            Assert.False(source.HasSufficientCoverage);
            Assert.Null(source.Temperature.Value);
            Assert.Null(source.RetrievedAtUtc);
        });
    }

    [Fact]
    public async Task MissingSurroundingPoint_LeavesBoundaryUncovered()
    {
        var start = LocalMidnight(new DateOnly(2026, 12, 3));
        var repository = new Repository();
        repository.Snapshots["dwd-icon"] = Snapshot("dwd-icon", Hourly(start, start.AddDays(1), 0, 0, 0));
        var source = (await Service(repository).GetAsync("Malmö", Coordinate)).Days[0].Sources[2];
        Assert.False(source.Temperature.HasCoverage);
        Assert.False(source.Wind.HasCoverage);
        Assert.True(source.Precipitation.HasCoverage);
        Assert.Equal(0, source.Precipitation.Value);
    }

    [Fact]
    public async Task ZeroRainCrossingMidnight_CanBeClippedWithoutChangingSum()
    {
        var start = LocalMidnight(new DateOnly(2026, 12, 3));
        var points = Hourly(start.AddHours(-1), start.AddHours(25), 0, 0, 0).ToArray();
        points[2] = Point(start.AddHours(1), start.AddMinutes(-30), 0, 0, 0);
        var repository = new Repository();
        repository.Snapshots["dwd-icon"] = Snapshot("dwd-icon", points);
        var source = (await Service(repository).GetAsync("Malmö", Coordinate)).Days[0].Sources[2];
        Assert.True(source.HasSufficientCoverage);
        Assert.Equal(0, source.Precipitation.Value);
    }

    [Fact]
    public async Task OverlappingRainIntervals_AreNotDoubleCounted()
    {
        var start = LocalMidnight(new DateOnly(2026, 12, 3));
        var points = Hourly(start.AddHours(-1), start.AddHours(25), 0, 0, 1).ToArray();
        points[5] = Point(start.AddHours(4), start.AddHours(2), 0, 0, 1);
        var repository = new Repository();
        repository.Snapshots["dwd-icon"] = Snapshot("dwd-icon", points);
        var source = (await Service(repository).GetAsync("Malmö", Coordinate)).Days[0].Sources[2];
        Assert.False(source.Precipitation.HasCoverage);
        Assert.Null(source.Precipitation.Value);
    }

    private static readonly string[] Sources = ["smhi-snow", "met-norway", "dwd-icon"];

    private static DailyForecastService Service(Repository repository, string now = "2026-12-02T12:00:00Z") =>
        new(repository, new FixedTimeProvider(DateTimeOffset.Parse(now)), Stockholm);

    private static DateTimeOffset LocalMidnight(DateOnly date) =>
        new(TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(TimeOnly.MinValue), Stockholm));

    private static IEnumerable<ForecastTimePoint> Hourly(DateTimeOffset first, DateTimeOffset last,
        double temperature, double wind, double rain)
    {
        for (var time = first; time <= last; time = time.AddHours(1))
            yield return Point(time, time.AddHours(-1), temperature, wind, rain);
    }

    private static ForecastTimePoint Point(DateTimeOffset time, DateTimeOffset? rainStart,
        double? temperature, double? wind, double? rain) => new(time, rainStart, temperature, wind, rain);

    private static ForecastSnapshot Snapshot(string source, IEnumerable<ForecastTimePoint> points) =>
        new(Guid.NewGuid(), source, Coordinate, Coordinate, DateTimeOffset.Parse("2026-12-02T06:35:00Z"),
            null, null, points.ToArray());

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class Repository : IForecastRepository
    {
        public Dictionary<string, ForecastSnapshot> Snapshots { get; } = [];
        public List<string> Requests { get; } = [];
        public Task<ForecastSnapshot?> GetLatestAsync(string sourceKey, double latitude, double longitude,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(sourceKey);
            return Task.FromResult(Snapshots.GetValueOrDefault(sourceKey));
        }
        public Task SaveAsync(ForecastSnapshot snapshot, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<ForecastSnapshot?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<ForecastSnapshot?> GetByRawResponseIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<ForecastSnapshot>> GetHistoryAsync(string sourceKey, double latitude,
            double longitude, DateTimeOffset fromUtc, DateTimeOffset toUtc,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
