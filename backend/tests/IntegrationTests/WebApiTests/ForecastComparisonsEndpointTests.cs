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

// Verifierar HTTP-svar, jämförelsevärden och felhantering
public class ForecastComparisonsEndpointTests
    : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly DateTimeOffset FixedNowUtc =
        new(2026, 10, 20, 22, 30, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset DayStartUtc =
        new(2026, 10, 19, 22, 0, 0, TimeSpan.Zero);

    private static readonly GeographicCoordinate Coordinate =
        new(55.605, 13.0038);

    private static readonly string[] SourceKeys =
    [
        "smhi-snow",
        "met-norway",
        "dwd-icon"
    ];

    private readonly WebApplicationFactory<Program> _factory;

    public ForecastComparisonsEndpointTests(
        WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("Malm%C3%B6", "Malmö", "52350")]
    [InlineData("malm%C3%B6", "Malmö", "52350")]
    [InlineData("Helsingborg", "Helsingborg", "62040")]
    public async Task GetComparisons_ValidLocation_ReturnsCorrectMetadata(
        string requestedLocation,
        string expectedLocation,
        string expectedStationId)
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            $"/api/comparisons?location={requestedLocation}" +
            "&horizonDays=1&date=2026-10-20");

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
            "2026-10-20",
            root.GetProperty("date").GetString());

        Assert.Equal(
            0,
            root.GetProperty("comparisons").GetArrayLength());
    }

    [Fact]
    public async Task GetComparisons_WithoutDate_UsesLastCompletedDay()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            "/api/comparisons?location=Malm%C3%B6&horizonDays=1");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        Assert.Equal(
            "2026-10-20",
            document.RootElement.GetProperty("date").GetString());
    }

    [Fact]
    public async Task GetComparisons_WithHistory_ReturnsAllMatchingValues()
    {
        using var factory = CreateFactory(withHistory: true);
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            "/api/comparisons?location=Malm%C3%B6" +
            "&horizonDays=1&date=2026-10-20");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        var root = document.RootElement;

        Assert.Equal(
            "Malmö",
            root.GetProperty("location").GetString());

        Assert.Equal(
            "2026-10-20",
            root.GetProperty("date").GetString());

        var comparisons = root.GetProperty("comparisons")
            .EnumerateArray()
            .ToArray();

        // 24 timmar, tre parametrar och tre prognoskällor
        Assert.Equal(216, comparisons.Length);

        foreach (var parameterId in new[] { 1, 4, 7 })
        {
            Assert.Equal(
                72,
                comparisons.Count(entry =>
                    entry.GetProperty("parameterId").GetInt32() ==
                    parameterId));
        }

        foreach (var sourceKey in SourceKeys)
        {
            Assert.Equal(
                72,
                comparisons.Count(entry =>
                    entry.GetProperty("sourceKey").GetString() ==
                    sourceKey));
        }

        Assert.All(comparisons, entry =>
        {
            Assert.True(entry.TryGetProperty(
                "forecastRetrievedAtUtc", out _));

            Assert.True(entry.TryGetProperty(
                "observedAtUtc", out _));

            Assert.True(entry.TryGetProperty(
                "intervalStartUtc", out _));

            Assert.True(entry.TryGetProperty(
                "forecastValue", out _));

            Assert.True(entry.TryGetProperty(
                "observedValue", out _));

            Assert.True(entry.TryGetProperty(
                "deviation", out _));
        });
    }

    [Fact]
    public async Task GetComparisons_WithHistory_ReturnsCorrectDeviationsAndUnits()
    {
        using var factory = CreateFactory(withHistory: true);
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            "/api/comparisons?location=Malm%C3%B6" +
            "&horizonDays=1&date=2026-10-20");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        var comparisons = document.RootElement
            .GetProperty("comparisons")
            .EnumerateArray()
            .ToArray();

        var temperature = Assert.Single(
            comparisons,
            entry =>
                entry.GetProperty("sourceKey").GetString() ==
                    "smhi-snow" &&
                entry.GetProperty("parameterId").GetInt32() == 1 &&
                entry.GetProperty("observedAtUtc")
                    .GetDateTimeOffset() == DayStartUtc);

        Assert.Equal(
            "°C",
            temperature.GetProperty("unit").GetString());

        Assert.Equal(
            12.0,
            temperature.GetProperty("forecastValue").GetDouble());

        Assert.Equal(
            10.0,
            temperature.GetProperty("observedValue").GetDouble());

        Assert.Equal(
            2.0,
            temperature.GetProperty("deviation").GetDouble(),
            6);

        Assert.Equal(
            JsonValueKind.Null,
            temperature.GetProperty("intervalStartUtc").ValueKind);

        var wind = Assert.Single(
            comparisons,
            entry =>
                entry.GetProperty("sourceKey").GetString() ==
                    "met-norway" &&
                entry.GetProperty("parameterId").GetInt32() == 4 &&
                entry.GetProperty("observedAtUtc")
                    .GetDateTimeOffset() == DayStartUtc);

        Assert.Equal(
            "m/s",
            wind.GetProperty("unit").GetString());

        Assert.Equal(
            -1.0,
            wind.GetProperty("deviation").GetDouble(),
            6);

        var precipitation = Assert.Single(
            comparisons,
            entry =>
                entry.GetProperty("sourceKey").GetString() ==
                    "dwd-icon" &&
                entry.GetProperty("parameterId").GetInt32() == 7 &&
                entry.GetProperty("intervalStartUtc")
                    .GetDateTimeOffset() == DayStartUtc);

        Assert.Equal(
            "mm",
            precipitation.GetProperty("unit").GetString());

        Assert.Equal(
            DayStartUtc.AddHours(1),
            precipitation.GetProperty("observedAtUtc")
                .GetDateTimeOffset());

        Assert.Equal(
            0.7,
            precipitation.GetProperty("forecastValue").GetDouble(),
            6);

        Assert.Equal(
            0.5,
            precipitation.GetProperty("observedValue").GetDouble(),
            6);

        Assert.Equal(
            0.2,
            precipitation.GetProperty("deviation").GetDouble(),
            6);
    }

    [Fact]
    public async Task GetComparisons_WithoutHistory_ReturnsEmptyArray()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            "/api/comparisons?location=Malm%C3%B6" +
            "&horizonDays=1&date=2026-10-20");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        Assert.Equal(
            JsonValueKind.Array,
            document.RootElement.GetProperty("comparisons").ValueKind);

        Assert.Equal(
            0,
            document.RootElement.GetProperty("comparisons").GetArrayLength());
    }

    [Fact]
    public async Task GetComparisons_SevenDayHorizon_DoesNotReturnDayOneMatches()
    {
        using var factory = CreateFactory(withHistory: true);
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            "/api/comparisons?location=Malm%C3%B6" +
            "&horizonDays=7&date=2026-10-20");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        Assert.Equal(
            7,
            document.RootElement.GetProperty("horizonDays").GetInt32());

        Assert.Equal(
            0,
            document.RootElement.GetProperty("comparisons").GetArrayLength());
    }

    [Theory]
    [InlineData("/api/comparisons?horizonDays=1")]
    [InlineData("/api/comparisons?location=&horizonDays=1")]
    [InlineData("/api/comparisons?location=%20&horizonDays=1")]
    [InlineData("/api/comparisons?location=Malm%C3%B6")]
    [InlineData("/api/comparisons?location=Malm%C3%B6&horizonDays=0")]
    [InlineData("/api/comparisons?location=Malm%C3%B6&horizonDays=8")]
    [InlineData("/api/comparisons?location=Malm%C3%B6&horizonDays=abc")]
    [InlineData("/api/comparisons?location=Malm%C3%B6&horizonDays=1&date=invalid")]
    [InlineData("/api/comparisons?location=Malm%C3%B6&horizonDays=1&date=2026-02-30")]
    [InlineData("/api/comparisons?location=Malm%C3%B6&horizonDays=1&date=2026-10-21")]
    [InlineData("/api/comparisons?location=Malm%C3%B6&horizonDays=1&date=0001-01-01")]
    public async Task GetComparisons_InvalidParameters_ReturnsBadRequest(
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
    public async Task GetComparisons_UnknownLocation_ReturnsNotFound()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            "/api/comparisons?location=Lund" +
            "&horizonDays=1&date=2026-10-20");

        Assert.Equal(
            HttpStatusCode.NotFound,
            response.StatusCode);
    }

    [Fact]
    public async Task GetComparisons_DatabaseFailure_ReturnsServiceUnavailable()
    {
        using var factory = CreateFactory(
            simulateDatabaseFailure: true);

        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            "/api/comparisons?location=Malm%C3%B6" +
            "&horizonDays=1&date=2026-10-20");

        Assert.Equal(
            HttpStatusCode.ServiceUnavailable,
            response.StatusCode);

        var content = await response.Content.ReadAsStringAsync();

        using var document = JsonDocument.Parse(content);

        Assert.Equal(
            503,
            document.RootElement.GetProperty("status").GetInt32());

        Assert.Equal(
            "Comparison data is temporarily unavailable.",
            document.RootElement.GetProperty("title").GetString());

        // Interna databasfel ska inte exponeras i API-svaret
        Assert.DoesNotContain(
            "Simulated database failure",
            content);
    }

    [Fact]
    public async Task GetComparisons_ConfiguredFrontendOrigin_AllowsCors()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "/api/comparisons?location=Malm%C3%B6" +
            "&horizonDays=1&date=2026-10-20");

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

    // Ersätter databasåtkomst och aktuell tid med testunderlag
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

    // Skapar ett komplett dygn med tre gemensamt jämförbara prognoser
    private static (
        ForecastSnapshot[] Forecasts,
        WeatherObservation[] Observations) CreateCompleteHistory()
    {
        var retrievedAtUtc = new DateTimeOffset(
            2026, 10, 19, 4, 0, 0, TimeSpan.Zero);

        var forecasts = new List<ForecastSnapshot>();

        foreach (var sourceKey in SourceKeys)
        {
            var values = new List<ForecastTimePoint>();

            for (var hour = 0; hour <= 24; hour++)
            {
                var validAt = DayStartUtc.AddHours(hour);

                double? temperature = hour < 24
                    ? sourceKey == "smhi-snow" ? 12.0 : 10.0
                    : null;

                double? wind = hour < 24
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

            forecasts.Add(new ForecastSnapshot(
                Guid.NewGuid(),
                sourceKey,
                Coordinate,
                Coordinate,
                retrievedAtUtc,
                null,
                null,
                values));
        }

        var observations = new List<WeatherObservation>();

        for (var hour = 0; hour < 24; hour++)
        {
            var observedAt = DayStartUtc.AddHours(hour);

            observations.Add(
                CreateObservation(1, observedAt, 10.0));

            observations.Add(
                CreateObservation(4, observedAt, 4.0));

            observations.Add(
                CreateObservation(
                    7,
                    observedAt.AddHours(1),
                    hour % 2 == 0 ? 0.5 : 0.0));
        }

        return (forecasts.ToArray(), observations.ToArray());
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
