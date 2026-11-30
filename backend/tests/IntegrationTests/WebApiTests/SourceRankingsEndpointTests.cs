using System.Net;
using System.Text.Json;
using Clarus.Application.Interfaces.Persistence;
using Clarus.Application.Evaluation;
using Clarus.Application.Models;
using Clarus.Domain.Forecasts;
using Clarus.Domain.Observations;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Hosting;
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

    [Fact]
    public async Task GetRankings_UsesPublishedResultsWithoutReadingRawHistory()
    {
        using var factory = CreateFactory(
            simulateDatabaseFailure: true, usePrecomputed: true);
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            "/api/rankings?location=Malm%C3%B6&horizonDays=1");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());
        Assert.Equal(3, document.RootElement.GetProperty("rankings").GetArrayLength());

        using var history = await client.GetAsync(
            "/api/history?location=Malm%C3%B6&horizonDays=1&days=7");
        Assert.Equal(HttpStatusCode.OK, history.StatusCode);
        using var historyJson = JsonDocument.Parse(
            await history.Content.ReadAsStringAsync());
        Assert.Equal(21, historyJson.RootElement.GetProperty("points").GetArrayLength());

        using var comparisons = await client.GetAsync(
            "/api/comparisons?location=Malm%C3%B6&horizonDays=1");
        Assert.Equal(HttpStatusCode.OK, comparisons.StatusCode);
        using var comparisonJson = JsonDocument.Parse(
            await comparisons.Content.ReadAsStringAsync());
        Assert.Equal(0, comparisonJson.RootElement.GetProperty("comparisons").GetArrayLength());

        // Jämför de publicerade svaren med den tidigare beräkningsvägen.
        using var legacyFactory = CreateFactory();
        using var legacyClient = CreateClient(legacyFactory);
        foreach (var path in new[]
        {
            "/api/rankings?location=Malm%C3%B6&horizonDays=1",
            "/api/rankings/all?location=Malm%C3%B6",
            "/api/history?location=Malm%C3%B6&horizonDays=1&days=7",
            "/api/comparisons?location=Malm%C3%B6&horizonDays=1"
        })
        {
            using var publishedResponse = await client.GetAsync(path);
            using var legacyResponse = await legacyClient.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, publishedResponse.StatusCode);
            Assert.True(legacyResponse.StatusCode == HttpStatusCode.OK,
                await legacyResponse.Content.ReadAsStringAsync());
            Assert.Equal(await legacyResponse.Content.ReadAsStringAsync(),
                await publishedResponse.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task GetRankings_BrokenPublishedRevision_DoesNotFallBack()
    {
        using var factory = CreateFactory(
            usePrecomputed: true, brokenPublishedRevision: true);
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            "/api/rankings?location=Malm%C3%B6&horizonDays=1");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task OutdatedPublication_UsesLegacyCalculation()
    {
        using var factory = CreateFactory(
            usePrecomputed: true, outdatedPublication: true);
        using var legacyFactory = CreateFactory();
        using var client = CreateClient(factory);
        using var legacyClient = CreateClient(legacyFactory);

        foreach (var path in new[]
        {
            "/api/rankings/all?location=Malm%C3%B6",
            "/api/history?location=Malm%C3%B6&horizonDays=2&days=30",
            "/api/comparisons?location=Malm%C3%B6&horizonDays=2"
        })
        {
            using var actual = await client.GetAsync(path);
            using var expected = await legacyClient.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, actual.StatusCode);
            Assert.Equal(await expected.Content.ReadAsStringAsync(),
                await actual.Content.ReadAsStringAsync());
        }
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
        bool simulateDatabaseFailure = false,
        bool usePrecomputed = false,
        bool brokenPublishedRevision = false,
        bool outdatedPublication = false)
    {
        return _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureLogging(logging => logging.ClearProviders());
            if (usePrecomputed)
            {
                builder.UseSetting("Evaluation:UsePrecomputedResults", "true");
            }
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IForecastRepository>();
                services.RemoveAll<IObservationRepository>();
                if (usePrecomputed)
                {
                    services.RemoveAll<IForecastAccuracyRepository>();
                    services.AddSingleton<IForecastAccuracyRepository>(
                        new PublishedAccuracyRepository(
                            brokenPublishedRevision, outdatedPublication));
                    services.RemoveAll<IForecastComparisonRepository>();
                    services.AddSingleton<IForecastComparisonRepository>(
                        new PublishedComparisonRepository());
                }

                services.AddSingleton<IForecastRepository>(
                    new FakeForecastRepository(simulateDatabaseFailure));

                services.AddSingleton<IObservationRepository>(
                    new FakeObservationRepository());
            });
        });
    }

    private sealed class PublishedAccuracyRepository : IForecastAccuracyRepository
    {
        private static readonly Guid Revision = Guid.NewGuid();
        private static readonly Guid HistoryRevision = Guid.NewGuid();
        private readonly bool _broken;
        private readonly bool _outdated;

        public PublishedAccuracyRepository(bool broken, bool outdated)
        {
            _broken = broken;
            _outdated = outdated;
        }
        private static DateOnly LatestDate => DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(TimeProvider.System.GetUtcNow(),
                TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm")).DateTime)
            .AddDays(-1);

        public Task<EvaluationPublication?> GetPublicationAsync(
            string locationName, string stationId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<EvaluationPublication?>(new EvaluationPublication(
                locationName, stationId, Revision,
                _outdated ? "1" : ForecastEvaluationService.MethodVersion,
                new Dictionary<DateOnly, Guid>(),
                new Dictionary<DateOnly, Guid> { [LatestDate] = Revision })
            {
                ContextRevisions = new Dictionary<string, Guid>
                {
                    [$"ranking:{LatestDate:yyyy-MM-dd}"] = Revision,
                    [$"history-7:{LatestDate:yyyy-MM-dd}"] = HistoryRevision
                }
            });

        public Task<IReadOnlyList<ForecastAccuracySnapshot>> GetSnapshotsAsync(
            string locationName, string stationId,
            IReadOnlyDictionary<DateOnly, Guid> revisions,
            CancellationToken cancellationToken = default)
        {
            if (_broken)
            {
                return Task.FromResult<IReadOnlyList<ForecastAccuracySnapshot>>([]);
            }

            var isHistory = revisions.Values.Single() == HistoryRevision;
            IReadOnlyList<ForecastAccuracySnapshot> snapshots = revisions.Keys
                .Select(date => new ForecastAccuracySnapshot(
                    locationName, stationId, date,
                    isHistory ? HistoryRevision : Revision,
                    ForecastEvaluationService.MethodVersion,
                    TimeProvider.System.GetUtcNow(),
                    Enumerable.Range(0, isHistory ? 7 : 1)
                        .SelectMany(offset =>
                            new ForecastAccuracyScoringService().Calculate(
                                [], locationName, stationId,
                                date.AddDays(-offset)))
                        .OrderBy(result => result.LastObservationDate)
                        .ToArray())
                { Context = isHistory ? "history-7" : "ranking" })
                .ToArray();
            return Task.FromResult(snapshots);
        }

        public Task StageAsync(ForecastAccuracySnapshot snapshot,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> PublishAsync(EvaluationPublication publication,
            Guid? expectedRevision,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task CleanupAsync(EvaluationPublication publication,
            DateTimeOffset cutoffUtc,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class PublishedComparisonRepository : IForecastComparisonRepository
    {
        public Task<ForecastComparisonSnapshot?> GetSnapshotAsync(
            string locationName, string stationId, DateOnly weatherDate,
            int forecastHorizonDays, Guid revision,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<ForecastComparisonSnapshot?>(
                new ForecastComparisonSnapshot(locationName, stationId,
                    weatherDate, forecastHorizonDays, revision,
                    ForecastEvaluationService.MethodVersion,
                    TimeProvider.System.GetUtcNow(), []));

        public Task StageAsync(ForecastComparisonSnapshot snapshot,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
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
