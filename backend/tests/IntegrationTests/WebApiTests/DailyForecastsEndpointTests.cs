using System.Net;
using System.Net.Http.Json;
using Clarus.Application.Interfaces.Persistence;
using Clarus.Domain.Forecasts;
using Clarus.Domain.Locations;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Clarus.IntegrationTests.WebApiTests;

public class DailyForecastsEndpointTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    [Theory]
    [InlineData("Malmö", 55.605, 13.0038)]
    [InlineData("Helsingborg", 56.0465, 12.6945)]
    public async Task Get_ReturnsSevenDaysAndNullableCoverage(string location, double latitude, double longitude)
    {
        var repository = new Repository();
        var coordinate = new GeographicCoordinate(latitude, longitude);
        var start = DateTimeOffset.Parse("2026-12-02T23:00:00Z");
        foreach (var source in new[] { "smhi-snow", "met-norway", "dwd-icon" })
        {
            var end = source == "dwd-icon" ? start.AddDays(6) : start.AddDays(7).AddHours(1);
            var points = Enumerable.Range(0, (int)(end - start).TotalHours + 2)
                .Select(index => start.AddHours(index - 1))
                .Where(time => time <= end)
                .Select(time => new ForecastTimePoint(time, time.AddHours(-1), 0, 0, 0))
                .ToArray();
            repository.Snapshots[source] = new ForecastSnapshot(Guid.NewGuid(), source, coordinate, coordinate,
                DateTimeOffset.Parse("2026-12-02T06:35:00Z"), null, null, points);
        }

        using var app = CreateFactory(repository);
        using var client = CreateClient(app);
        using var response = await client.GetAsync($"/api/forecasts/daily?location={Uri.EscapeDataString(location)}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<DailyResponse>();
        Assert.NotNull(result);
        Assert.Equal(location, result.Location);
        Assert.Equal("2026-12-02", result.BaseDate);
        Assert.Equal(7, result.Days.Length);
        Assert.Equal("2026-12-03", result.Days[0].Date);
        Assert.Equal("2026-12-09", result.Days[6].Date);
        Assert.Equal(1, result.Days[0].HorizonDays);
        Assert.Equal(7, result.Days[6].HorizonDays);
        Assert.Equal(3, repository.Requests.Count);
        Assert.All(result.Days[0].Sources, source =>
        {
            Assert.True(source.HasSufficientCoverage);
            Assert.Equal(0, source.Temperature.Value);
            Assert.Equal(0, source.Wind.Value);
            Assert.Equal(0, source.Precipitation.Value);
            Assert.Equal("2026-12-02T06:35:00+00:00", source.RetrievedAtUtc);
        });
        var dwd = Assert.Single(result.Days[6].Sources, source => source.SourceKey == "dwd-icon");
        Assert.False(dwd.HasSufficientCoverage);
        Assert.Null(dwd.Temperature.Value);
        Assert.False(dwd.Temperature.HasCoverage);
        Assert.NotNull(dwd.Temperature.UnavailableReason);
    }

    [Fact]
    public async Task Get_ValidatesLocationAndReturnsServiceUnavailable()
    {
        var repository = new Repository { Fail = true };
        using var app = CreateFactory(repository);
        using var client = CreateClient(app);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/forecasts/daily")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/forecasts/daily?location=Unknown")).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,
            (await client.GetAsync("/api/forecasts/daily?location=Malm%C3%B6")).StatusCode);
    }

    private WebApplicationFactory<Program> CreateFactory(Repository repository) => factory.WithWebHostBuilder(builder =>
    {
        builder.ConfigureLogging(logging => logging.ClearProviders());
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IForecastRepository>();
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<IForecastRepository>(repository);
            services.AddSingleton<TimeProvider>(new FixedTimeProvider());
        });
    });

    private static HttpClient CreateClient(WebApplicationFactory<Program> app) => app.CreateClient(
        new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.Parse("2026-12-02T12:00:00Z");
    }

    private sealed class Repository : IForecastRepository
    {
        public Dictionary<string, ForecastSnapshot> Snapshots { get; } = [];
        public List<string> Requests { get; } = [];
        public bool Fail { get; set; }
        public Task<ForecastSnapshot?> GetLatestAsync(string sourceKey, double latitude, double longitude,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(sourceKey);
            if (Fail) throw new TimeoutException("Simulated database timeout");
            return Task.FromResult(Snapshots.GetValueOrDefault(sourceKey));
        }
        public Task SaveAsync(ForecastSnapshot snapshot, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ForecastSnapshot?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ForecastSnapshot?> GetByRawResponseIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ForecastSnapshot>> GetHistoryAsync(string sourceKey, double latitude,
            double longitude, DateTimeOffset fromUtc, DateTimeOffset toUtc,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private record DailyResponse(string Location, string BaseDate, DayResponse[] Days);
    private record DayResponse(int HorizonDays, string Date, SourceResponse[] Sources);
    private record SourceResponse(string SourceKey, string? RetrievedAtUtc, bool HasSufficientCoverage,
        ParameterResponse Temperature, ParameterResponse Wind, ParameterResponse Precipitation);
    private record ParameterResponse(double? Value, bool HasCoverage, string? UnavailableReason);
}
