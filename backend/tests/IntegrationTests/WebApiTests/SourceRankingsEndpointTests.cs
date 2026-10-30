using System.Net;
using System.Text.Json;
using Clarus.Application.Interfaces.Persistence;
using Clarus.Domain.Forecasts;
using Clarus.Domain.Observations;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MongoDB.Driver;

namespace Clarus.IntegrationTests.WebApiTests;

// Verifierar HTTP-svar, validering och felhantering för ranking
public class SourceRankingsEndpointTests
    : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public SourceRankingsEndpointTests(
        WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("Malm%C3%B6", "Malmö", "52350")]
    [InlineData("malm%C3%B6", "Malmö", "52350")]
    [InlineData("Helsingborg", "Helsingborg", "62040")]
    public async Task GetRankings_ValidLocation_ReturnsThreeSources(
        string requestedLocation,
        string expectedLocation,
        string expectedStationId)
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            $"/api/rankings?location={requestedLocation}&horizonDays=1");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        var root = document.RootElement;

        Assert.Equal(
            expectedLocation,
            root.GetProperty("location").GetString());

        Assert.Equal(
            expectedStationId,
            root.GetProperty("stationId").GetString());

        Assert.Equal(
            1,
            root.GetProperty("horizonDays").GetInt32());

        var firstDate = DateOnly.Parse(
            root.GetProperty("firstObservationDate").GetString()!);

        var lastDate = DateOnly.Parse(
            root.GetProperty("lastObservationDate").GetString()!);

        Assert.Equal(29, lastDate.DayNumber - firstDate.DayNumber);

        var rankings = root.GetProperty("rankings")
            .EnumerateArray()
            .ToArray();

        Assert.Equal(3, rankings.Length);

        Assert.Equal(
            new[] { "dwd-icon", "met-norway", "smhi-snow" },
            rankings
                .Select(entry =>
                    entry.GetProperty("sourceKey").GetString())
                .OrderBy(source => source)
                .ToArray());

        // Utan jämförelsehistorik ska betyg och placering saknas
        foreach (var entry in rankings)
        {
            Assert.Equal(
                JsonValueKind.Null,
                entry.GetProperty("rank").ValueKind);

            Assert.Equal(
                JsonValueKind.Null,
                entry.GetProperty("totalScore").ValueKind);

            Assert.False(string.IsNullOrWhiteSpace(
                entry.GetProperty("totalScoreUnavailableReason")
                    .GetString()));

            Assert.Equal(
                0,
                entry.GetProperty("temperature")
                    .GetProperty("comparisonCount")
                    .GetInt32());

            Assert.Equal(
                0,
                entry.GetProperty("wind")
                    .GetProperty("comparisonCount")
                    .GetInt32());

            Assert.Equal(
                0,
                entry.GetProperty("precipitation")
                    .GetProperty("comparisonCount")
                    .GetInt32());
        }
    }

    [Theory]
    [InlineData("/api/rankings?horizonDays=1")]
    [InlineData("/api/rankings?location=&horizonDays=1")]
    [InlineData("/api/rankings?location=%20&horizonDays=1")]
    [InlineData("/api/rankings?location=Malm%C3%B6")]
    [InlineData("/api/rankings?location=Malm%C3%B6&horizonDays=0")]
    [InlineData("/api/rankings?location=Malm%C3%B6&horizonDays=8")]
    [InlineData("/api/rankings?location=Malm%C3%B6&horizonDays=abc")]
    public async Task GetRankings_InvalidParameters_ReturnsBadRequest(
        string requestPath)
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(requestPath);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            response.StatusCode);
    }

    [Fact]
    public async Task GetRankings_UnknownLocation_ReturnsNotFound()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            "/api/rankings?location=Lund&horizonDays=1");

        Assert.Equal(
            HttpStatusCode.NotFound,
            response.StatusCode);
    }

    [Fact]
    public async Task GetRankings_DatabaseFailure_ReturnsServiceUnavailable()
    {
        using var factory = CreateFactory(simulateDatabaseFailure: true);
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            "/api/rankings?location=Malm%C3%B6&horizonDays=1");

        Assert.Equal(
            HttpStatusCode.ServiceUnavailable,
            response.StatusCode);

        var content = await response.Content.ReadAsStringAsync();

        using var document = JsonDocument.Parse(content);

        Assert.Equal(
            503,
            document.RootElement.GetProperty("status").GetInt32());

        Assert.Equal(
            "Ranking data is temporarily unavailable.",
            document.RootElement.GetProperty("title").GetString());

        // Interna databasfel ska inte exponeras i API-svaret
        Assert.DoesNotContain(
            "Simulated database failure",
            content);
    }

    [Fact]
    public async Task GetRankings_ConfiguredFrontendOrigin_AllowsCors()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "/api/rankings?location=Malm%C3%B6&horizonDays=1");

        request.Headers.Add(
            "Origin",
            "http://localhost:5173");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        Assert.True(
            response.Headers.TryGetValues(
                "Access-Control-Allow-Origin",
                out var allowedOrigins));

        Assert.Contains(
            "http://localhost:5173",
            allowedOrigins);
    }

    // Ersätter bara databasåtkomsten med kontrollerat testunderlag
    private WebApplicationFactory<Program> CreateFactory(
        bool simulateDatabaseFailure = false)
    {
        return _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IForecastRepository>();
                services.RemoveAll<IObservationRepository>();

                services.AddSingleton<IForecastRepository>(
                    new FakeForecastRepository(simulateDatabaseFailure));

                services.AddSingleton<IObservationRepository>(
                    new FakeObservationRepository());
            });
        });
    }

    private static HttpClient CreateClient(
        WebApplicationFactory<Program> factory)
    {
        return factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });
    }

    // Simulerar tom prognoshistorik eller ett databasfel
    private class FakeForecastRepository : IForecastRepository
    {
        private readonly bool _simulateDatabaseFailure;

        public FakeForecastRepository(bool simulateDatabaseFailure)
        {
            _simulateDatabaseFailure = simulateDatabaseFailure;
        }

        public Task<IReadOnlyList<ForecastSnapshot>> GetHistoryAsync(
            string sourceKey,
            double requestedLatitude,
            double requestedLongitude,
            DateTimeOffset fromUtc,
            DateTimeOffset toUtc,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (_simulateDatabaseFailure)
            {
                throw new MongoException(
                    "Simulated database failure");
            }

            return Task.FromResult<IReadOnlyList<ForecastSnapshot>>(
                Array.Empty<ForecastSnapshot>());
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

    // Returnerar tom observationshistorik utan riktig databas
    private class FakeObservationRepository : IObservationRepository
    {
        public Task<IReadOnlyList<WeatherObservation>> GetHistoryAsync(
            string stationId,
            int parameterId,
            DateTimeOffset fromUtc,
            DateTimeOffset toUtc,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            return Task.FromResult<IReadOnlyList<WeatherObservation>>(
                Array.Empty<WeatherObservation>());
        }

        public Task UpsertAsync(
            IReadOnlyList<WeatherObservation> observations,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }
    }
}
