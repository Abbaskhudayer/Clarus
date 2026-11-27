using System.Net;
using System.Text.Json;
using Clarus.Application.Interfaces.Persistence;
using Clarus.Domain.Forecasts;
using Clarus.Domain.Locations;
using Clarus.Domain.Observations;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MongoDB.Driver;

namespace Clarus.IntegrationTests.WebApiTests;

// Verifierar HTTP-svar, historikperioder och felhantering
public class AccuracyHistoryEndpointTests
    : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly DateTimeOffset FixedNowUtc =
        new(2026, 10, 20, 22, 30, 0, TimeSpan.Zero);

    private static readonly GeographicCoordinate Coordinate =
        new(55.605, 13.0038);

    private static readonly string[] SourceKeys =
    [
        "smhi-snow",
        "met-norway",
        "dwd-icon"
    ];

    private readonly WebApplicationFactory<Program> _factory;

    public AccuracyHistoryEndpointTests(
        WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("Malm%C3%B6", "Malmö", "52350")]
    [InlineData("malm%C3%B6", "Malmö", "52350")]
    [InlineData("Helsingborg", "Helsingborg", "62040")]
    public async Task GetHistory_ValidLocation_ReturnsThreeSourcesPerDate(
        string requestedLocation,
        string expectedLocation,
        string expectedStationId)
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            $"/api/history?location={requestedLocation}&horizonDays=1&days=7");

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

        Assert.Equal(
            30,
            root.GetProperty("rollingWindowDays").GetInt32());

        Assert.Equal(
            "2026-10-14",
            root.GetProperty("firstDate").GetString());

        Assert.Equal(
            "2026-10-20",
            root.GetProperty("lastDate").GetString());

        var points = root.GetProperty("points")
            .EnumerateArray()
            .ToArray();

        Assert.Equal(21, points.Length);

        var groups = points
            .GroupBy(point =>
                point.GetProperty("windowEndDate").GetString())
            .ToArray();

        Assert.Equal(7, groups.Length);

        foreach (var group in groups)
        {
            Assert.Equal(3, group.Count());

            Assert.Equal(
                SourceKeys.OrderBy(source => source),
                group.Select(point =>
                    point.GetProperty("sourceKey").GetString())
                    .OrderBy(source => source));
        }

        // Saknat underlag ger null och en förklaring
        foreach (var point in points)
        {
            Assert.Equal(
                JsonValueKind.Null,
                point.GetProperty("totalScore").ValueKind);

            Assert.False(string.IsNullOrWhiteSpace(
                point.GetProperty("totalScoreUnavailableReason")
                    .GetString()));

            Assert.Equal(
                0,
                point.GetProperty("temperatureComparisonCount").GetInt32());

            Assert.Equal(
                0,
                point.GetProperty("windComparisonCount").GetInt32());

            Assert.Equal(
                0,
                point.GetProperty("precipitationComparisonCount").GetInt32());
        }
    }

    [Theory]
    [InlineData(7)]
    [InlineData(14)]
    [InlineData(21)]
    [InlineData(30)]
    public async Task GetHistory_DisplayDays_ReturnsExpectedPointCount(
        int days)
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            $"/api/history?location=Malm%C3%B6&horizonDays=1&days={days}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        var root = document.RootElement;

        var firstDate = DateOnly.Parse(
            root.GetProperty("firstDate").GetString()!);

        var lastDate = DateOnly.Parse(
            root.GetProperty("lastDate").GetString()!);

        Assert.Equal(days - 1, lastDate.DayNumber - firstDate.DayNumber);

        Assert.Equal(
            days * 3,
            root.GetProperty("points").GetArrayLength());
    }

    [Fact]
    public async Task GetHistory_WithoutDays_UsesSevenDays()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            "/api/history?location=Malm%C3%B6&horizonDays=1");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        Assert.Equal(
            21,
            document.RootElement.GetProperty("points").GetArrayLength());
    }

    [Fact]
    public async Task GetHistory_WithObservations_ReturnsCalculatedScores()
    {
        using var factory = CreateFactory(withHistory: true);
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            "/api/history?location=Malm%C3%B6&horizonDays=1&days=7");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        var points = document.RootElement
            .GetProperty("points")
            .EnumerateArray()
            .Where(point =>
                point.GetProperty("windowEndDate").GetString() ==
                "2026-10-20")
            .ToArray();

        Assert.Equal(3, points.Length);

        foreach (var point in points)
        {
            Assert.Equal(
                10.0,
                point.GetProperty("totalScore").GetDouble(),
                6);

            Assert.Equal(
                10.0,
                point.GetProperty("temperatureScore").GetDouble(),
                6);

            Assert.Equal(
                10.0,
                point.GetProperty("windScore").GetDouble(),
                6);

            Assert.Equal(
                10.0,
                point.GetProperty("precipitationScore").GetDouble(),
                6);

            Assert.Equal(
                24,
                point.GetProperty("temperatureComparisonCount").GetInt32());

            Assert.Equal(
                24,
                point.GetProperty("windComparisonCount").GetInt32());

            Assert.Equal(
                24,
                point.GetProperty("precipitationComparisonCount").GetInt32());

            Assert.Equal(
                JsonValueKind.Null,
                point.GetProperty("totalScoreUnavailableReason").ValueKind);
        }
    }

    [Fact]
    public async Task GetHistory_SevenDayHorizon_DoesNotUseDayOneScores()
    {
        using var factory = CreateFactory(withHistory: true);
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            "/api/history?location=Malm%C3%B6&horizonDays=7&days=7");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        var root = document.RootElement;

        Assert.Equal(
            7,
            root.GetProperty("horizonDays").GetInt32());

        foreach (var point in root.GetProperty("points").EnumerateArray())
        {
            Assert.Equal(
                JsonValueKind.Null,
                point.GetProperty("totalScore").ValueKind);

            Assert.Equal(
                0,
                point.GetProperty("temperatureComparisonCount").GetInt32());
        }
    }

    [Theory]
    [InlineData("/api/history?horizonDays=1")]
    [InlineData("/api/history?location=&horizonDays=1")]
    [InlineData("/api/history?location=%20&horizonDays=1")]
    [InlineData("/api/history?location=Malm%C3%B6")]
    [InlineData("/api/history?location=Malm%C3%B6&horizonDays=0")]
    [InlineData("/api/history?location=Malm%C3%B6&horizonDays=8")]
    [InlineData("/api/history?location=Malm%C3%B6&horizonDays=abc")]
    [InlineData("/api/history?location=Malm%C3%B6&horizonDays=1&days=0")]
    [InlineData("/api/history?location=Malm%C3%B6&horizonDays=1&days=8")]
    [InlineData("/api/history?location=Malm%C3%B6&horizonDays=1&days=15")]
    [InlineData("/api/history?location=Malm%C3%B6&horizonDays=1&days=31")]
    [InlineData("/api/history?location=Malm%C3%B6&horizonDays=1&days=abc")]
    public async Task GetHistory_InvalidParameters_ReturnsBadRequest(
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
    public async Task GetHistory_UnknownLocation_ReturnsNotFound()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            "/api/history?location=Lund&horizonDays=1&days=7");

        Assert.Equal(
            HttpStatusCode.NotFound,
            response.StatusCode);
    }

    [Fact]
    public async Task GetHistory_DatabaseFailure_ReturnsServiceUnavailable()
    {
        using var factory = CreateFactory(simulateDatabaseFailure: true);
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            "/api/history?location=Malm%C3%B6&horizonDays=1&days=7");

        Assert.Equal(
            HttpStatusCode.ServiceUnavailable,
            response.StatusCode);

        var content = await response.Content.ReadAsStringAsync();

        using var document = JsonDocument.Parse(content);

        Assert.Equal(
            503,
            document.RootElement.GetProperty("status").GetInt32());

        Assert.Equal(
            "History data is temporarily unavailable.",
            document.RootElement.GetProperty("title").GetString());

        // Interna databasfel ska inte exponeras i API-svaret
        Assert.DoesNotContain(
            "Simulated database failure",
            content);
    }

    [Fact]
    public async Task GetHistory_ConfiguredFrontendOrigin_AllowsCors()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "/api/history?location=Malm%C3%B6&horizonDays=1&days=7");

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

    // Ersätter databasåtkomst och tid med kontrollerat testunderlag
    private WebApplicationFactory<Program> CreateFactory(
        bool withHistory = false,
        bool simulateDatabaseFailure = false)
    {
        return _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Evaluation:UsePrecomputedResults", "false");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IForecastRepository>();
                services.RemoveAll<IObservationRepository>();
                services.RemoveAll<TimeProvider>();

                var (forecasts, observations) = withHistory
                    ? CreateCompleteHistory()
                    : (
                        Array.Empty<ForecastSnapshot>(),
                        Array.Empty<WeatherObservation>());

                services.AddSingleton<IForecastRepository>(
                    new FakeForecastRepository(
                        forecasts,
                        simulateDatabaseFailure));

                services.AddSingleton<IObservationRepository>(
                    new FakeObservationRepository(observations));

                services.AddSingleton<TimeProvider>(
                    new FixedTimeProvider(FixedNowUtc));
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

    // Skapar 24 timmar med identiska prognoser och observationer
    private static (
        ForecastSnapshot[] Forecasts,
        WeatherObservation[] Observations) CreateCompleteHistory()
    {
        var dayStartUtc = new DateTimeOffset(
            2026, 10, 19, 22, 0, 0, TimeSpan.Zero);

        var retrievedAtUtc = new DateTimeOffset(
            2026, 10, 19, 4, 0, 0, TimeSpan.Zero);

        var forecastValues = new List<ForecastTimePoint>();

        for (var hour = 0; hour <= 24; hour++)
        {
            var validAt = dayStartUtc.AddHours(hour);

            double? temperature = hour < 24 ? 10.0 : null;
            double? wind = hour < 24 ? 4.0 : null;

            double? precipitation = hour > 0
                ? (hour - 1) % 2 == 0 ? 0.5 : 0.0
                : null;

            forecastValues.Add(new ForecastTimePoint(
                validAt,
                hour > 0 ? validAt.AddHours(-1) : null,
                temperature,
                wind,
                precipitation));
        }

        var forecasts = SourceKeys
            .Select(sourceKey => new ForecastSnapshot(
                Guid.NewGuid(),
                sourceKey,
                Coordinate,
                Coordinate,
                retrievedAtUtc,
                null,
                null,
                forecastValues))
            .ToArray();

        var observations = new List<WeatherObservation>();

        for (var hour = 0; hour < 24; hour++)
        {
            var observedAt = dayStartUtc.AddHours(hour);

            observations.Add(CreateObservation(
                1,
                observedAt,
                10.0));

            observations.Add(CreateObservation(
                4,
                observedAt,
                4.0));

            observations.Add(CreateObservation(
                7,
                observedAt.AddHours(1),
                hour % 2 == 0 ? 0.5 : 0.0));
        }

        return (forecasts, observations.ToArray());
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
            "Malmö",
            "52350",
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

    // Simulerar prognoshistorik eller ett databasfel
    private class FakeForecastRepository : IForecastRepository
    {
        private readonly IReadOnlyList<ForecastSnapshot> _items;
        private readonly bool _simulateDatabaseFailure;

        public FakeForecastRepository(
            IReadOnlyList<ForecastSnapshot> items,
            bool simulateDatabaseFailure)
        {
            _items = items;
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

            IReadOnlyList<ForecastSnapshot> result = _items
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

    // Simulerar observationshistorik utan riktig databas
    private class FakeObservationRepository : IObservationRepository
    {
        private readonly IReadOnlyList<WeatherObservation> _items;

        public FakeObservationRepository(
            IReadOnlyList<WeatherObservation> items)
        {
            _items = items;
        }

        public Task<IReadOnlyList<WeatherObservation>> GetHistoryAsync(
            string stationId,
            int parameterId,
            DateTimeOffset fromUtc,
            DateTimeOffset toUtc,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            IReadOnlyList<WeatherObservation> result = _items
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
