using System.Net;
using Clarus.Application.DataCollection;
using Clarus.Application.Interfaces.Persistence;
using Clarus.Application.Interfaces.WeatherApis;
using Clarus.Application.Models;
using Clarus.Domain.DataCollection;
using Clarus.Domain.Forecasts;
using Clarus.Domain.Locations;
using Clarus.Infrastructure.Configuration;
using Clarus.Infrastructure.WeatherApis.MetNorway;
using Clarus.Worker.Jobs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Clarus.UnitTests.DataCollectionTests;

public class CollectForecastsJobTests
{
    private static readonly DateTimeOffset TestTime =
        new(2026, 10, 12, 6, 30, 0, TimeSpan.FromHours(2));

    [Fact]
    public async Task RunAsync_ValidLocation_SavesRawAndSnapshot()
    {
        using var fixture = new JobFixture(CreateMalmo());

        var result = await fixture.Job.RunAsync();

        Assert.Equal(1, result.Succeeded);
        Assert.Equal(0, result.Failed);
        Assert.Equal(0, result.Skipped);

        Assert.Single(fixture.RawRepository.SavedResponses);
        Assert.Single(fixture.ForecastRepository.SavedSnapshots);
    }

    // Verifierar att båda orterna samlas in och sparas separat
    [Fact]
    public async Task RunAsync_TwoLocations_SavesRawAndSnapshots()
    {
        using var fixture = new JobFixture(
            CreateMalmo(),
            CreateHelsingborg());

        var result = await fixture.Job.RunAsync();

        Assert.Equal(2, result.Succeeded);
        Assert.Equal(0, result.Failed);
        Assert.Equal(0, result.Skipped);

        Assert.Equal(2, fixture.RawRepository.SavedResponses.Count);
        Assert.Equal(2, fixture.ForecastRepository.SavedSnapshots.Count);

        Assert.Contains(
            fixture.RawRepository.SavedResponses,
            response =>
                response.RequestedLatitude == 55.6050 &&
                response.RequestedLongitude == 13.0038);

        Assert.Contains(
            fixture.RawRepository.SavedResponses,
            response =>
                response.RequestedLatitude == 56.0465 &&
                response.RequestedLongitude == 12.6945);

        Assert.Contains(
            fixture.ForecastRepository.SavedSnapshots,
            snapshot =>
                snapshot.RequestedCoordinate.Latitude == 55.6050 &&
                snapshot.RequestedCoordinate.Longitude == 13.0038);

        Assert.Contains(
            fixture.ForecastRepository.SavedSnapshots,
            snapshot =>
                snapshot.RequestedCoordinate.Latitude == 56.0465 &&
                snapshot.RequestedCoordinate.Longitude == 12.6945);

        Assert.All(
            fixture.RawRepository.SavedResponses,
            response => Assert.Equal("smhi-snow", response.SourceKey));

        Assert.All(
            fixture.ForecastRepository.SavedSnapshots,
            snapshot => Assert.Equal("smhi-snow", snapshot.SourceKey));
    }

    [Fact]
    public async Task RunAsync_AlreadyCollectedToday_SkipsLocation()
    {
        using var fixture = new JobFixture(CreateMalmo());

        await fixture.Job.RunAsync();

        var result = await fixture.Job.RunAsync();

        Assert.Equal(0, result.Succeeded);
        Assert.Equal(0, result.Failed);
        Assert.Equal(1, result.Skipped);

        Assert.Single(fixture.RawRepository.SavedResponses);
        Assert.Single(fixture.ForecastRepository.SavedSnapshots);
    }

    // En redan insamlad ort ska inte hindra insamling för en annan ort
    [Fact]
    public async Task RunAsync_MalmoAlreadyCollected_CollectsHelsingborg()
    {
        using var fixture = new JobFixture(
            CreateMalmo(),
            CreateHelsingborg());

        var existingRawResponse = new RawWeatherApiResponse(
            "smhi-snow",
            55.6050,
            13.0038,
            new Uri("https://example.com/forecast"),
            TestTime.ToUniversalTime(),
            """{"test":"forecast"}""");

        var existingSnapshot = new FakeMapper()
            .Map(existingRawResponse);

        fixture.ForecastRepository.SavedSnapshots.Add(
            existingSnapshot);

        var result = await fixture.Job.RunAsync();

        Assert.Equal(1, result.Succeeded);
        Assert.Equal(0, result.Failed);
        Assert.Equal(1, result.Skipped);

        var savedRaw = Assert.Single(
            fixture.RawRepository.SavedResponses);

        Assert.Equal(56.0465, savedRaw.RequestedLatitude);
        Assert.Equal(12.6945, savedRaw.RequestedLongitude);

        Assert.Equal(
            2,
            fixture.ForecastRepository.SavedSnapshots.Count);

        Assert.Single(fixture.ApiClient.RequestedLatitudes);
        Assert.Equal(
            56.0465,
            fixture.ApiClient.RequestedLatitudes[0]);
    }

    // En andra körning samma dag ska hoppa över båda orterna
    [Fact]
    public async Task RunAsync_TwoLocations_AlreadyCollectedToday_SkipsBoth()
    {
        using var fixture = new JobFixture(
            CreateMalmo(),
            CreateHelsingborg());

        await fixture.Job.RunAsync();

        var result = await fixture.Job.RunAsync();

        Assert.Equal(0, result.Succeeded);
        Assert.Equal(0, result.Failed);
        Assert.Equal(2, result.Skipped);

        Assert.Equal(2, fixture.RawRepository.SavedResponses.Count);
        Assert.Equal(2, fixture.ForecastRepository.SavedSnapshots.Count);
        Assert.Equal(2, fixture.ApiClient.RequestedLatitudes.Count);
    }

    [Fact]
    public async Task RunAsync_ApiFailure_ContinuesWithNextLocation()
    {
        using var fixture = new JobFixture(
            CreateMalmo(),
            CreateHelsingborg());

        fixture.ApiClient.FailingLatitude = 55.6050;

        var result = await fixture.Job.RunAsync();

        Assert.Equal(1, result.Succeeded);
        Assert.Equal(1, result.Failed);

        Assert.Equal(2, fixture.ApiClient.RequestedLatitudes.Count);
        Assert.Single(fixture.RawRepository.SavedResponses);
        Assert.Single(fixture.ForecastRepository.SavedSnapshots);
    }

    [Fact]
    public async Task RunAsync_Cancellation_StopsCollection()
    {
        using var fixture = new JobFixture(CreateMalmo());
        using var cancellation = new CancellationTokenSource();

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => fixture.Job.RunAsync(cancellation.Token));

        Assert.Empty(fixture.RawRepository.SavedResponses);
    }

    // Kontrollerar att båda prognoskällorna samlas in för båda orterna
    [Fact]
    public async Task RunAsync_TwoSourcesAndLocations_CollectsFourSnapshots()
    {
        using var fixture = new JobFixture(
            true,
            CreateMalmo(),
            CreateHelsingborg());

        var result = await fixture.Job.RunAsync();

        Assert.Equal(4, result.Succeeded);
        Assert.Equal(0, result.Failed);
        Assert.Equal(0, result.Skipped);

        Assert.Equal(4, fixture.RawRepository.SavedResponses.Count);
        Assert.Equal(4, fixture.ForecastRepository.SavedSnapshots.Count);

        Assert.Equal(
            2,
            fixture.ForecastRepository.SavedSnapshots.Count(
                snapshot => snapshot.SourceKey == "smhi-snow"));

        Assert.Equal(
            2,
            fixture.ForecastRepository.SavedSnapshots.Count(
                snapshot => snapshot.SourceKey == "met-norway"));
    }

    [Fact]
    public async Task RunAsync_TwoSources_AlreadyCollectedToday_SkipsBoth()
    {
        using var fixture = new JobFixture(
            true,
            CreateMalmo(),
            CreateHelsingborg());

        await fixture.Job.RunAsync();

        var result = await fixture.Job.RunAsync();

        Assert.Equal(0, result.Succeeded);
        Assert.Equal(0, result.Failed);
        Assert.Equal(4, result.Skipped);

        Assert.Equal(4, fixture.RawRepository.SavedResponses.Count);
        Assert.Equal(4, fixture.ForecastRepository.SavedSnapshots.Count);
    }

    // En felande prognoskälla får inte stoppa den andra
    [Fact]
    public async Task RunAsync_MetFailure_DoesNotStopSmhi()
    {
        using var fixture = new JobFixture(
            true,
            CreateMalmo(),
            CreateHelsingborg());

        fixture.MetApiClient.FailingLatitude = 55.6050;

        var result = await fixture.Job.RunAsync();

        Assert.Equal(3, result.Succeeded);
        Assert.Equal(1, result.Failed);
        Assert.Equal(0, result.Skipped);

        Assert.Equal(3, fixture.RawRepository.SavedResponses.Count);
        Assert.Equal(3, fixture.ForecastRepository.SavedSnapshots.Count);

        Assert.Equal(
            2,
            fixture.ForecastRepository.SavedSnapshots.Count(
                snapshot => snapshot.SourceKey == "smhi-snow"));

        Assert.Single(
            fixture.ForecastRepository.SavedSnapshots,
            snapshot =>
                snapshot.SourceKey == "met-norway" &&
                snapshot.RequestedCoordinate.Latitude == 56.0465);
    }

    [Fact]
    public async Task RunAsync_SmhiAlreadyCollected_StillCollectsMet()
    {
        using var fixture = new JobFixture(
            true,
            CreateMalmo());

        var existingRawResponse = new RawWeatherApiResponse(
            "smhi-snow",
            55.6050,
            13.0038,
            new Uri("https://example.com/forecast"),
            TestTime.ToUniversalTime(),
            """{"test":"forecast"}""");

        fixture.ForecastRepository.SavedSnapshots.Add(
            new FakeMapper().Map(existingRawResponse));

        var result = await fixture.Job.RunAsync();

        Assert.Equal(1, result.Succeeded);
        Assert.Equal(0, result.Failed);
        Assert.Equal(1, result.Skipped);

        var savedRaw = Assert.Single(
            fixture.RawRepository.SavedResponses);

        Assert.Equal("met-norway", savedRaw.SourceKey);
    }

    [Fact]
    public async Task RunAsync_ValidMetCache_DoesNotMakeHttpRequest()
    {
        var requestCount = 0;

        using var handler = new StubHttpMessageHandler(_ =>
        {
            requestCount++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var httpClient = new HttpClient(handler);
        var metClient = new MetNorwayForecastClient(httpClient);

        using var fixture = new JobFixture(
            metClient,
            CreateMalmo());

        var raw = CreateCachedMetResponse(
            expiresAtUtc: TestTime.ToUniversalTime().AddHours(1));

        fixture.RawRepository.SavedResponses.Add(raw);

        var result = await fixture.Job.RunAsync();

        Assert.Equal(1, result.Succeeded);
        Assert.Equal(0, result.Failed);
        Assert.Equal(1, result.Skipped);
        Assert.Equal(0, requestCount);

        // MET:s tidigare rådata behålls medan SMHI samlas in
        Assert.Equal(2, fixture.RawRepository.SavedResponses.Count);

        var cached = Assert.Single(
            fixture.RawRepository.SavedResponses,
            response => response.SourceKey == "met-norway");

        Assert.Equal(raw.Id, cached.Id);
        Assert.Equal(raw.RawJson, cached.RawJson);

        Assert.Single(
            fixture.RawRepository.SavedResponses,
            response => response.SourceKey == "smhi-snow");

        var snapshot = Assert.Single(
            fixture.ForecastRepository.SavedSnapshots);

        Assert.Equal("smhi-snow", snapshot.SourceKey);
    }

    [Fact]
    public async Task RunAsync_NotModified_UpdatesCacheWithoutNewSnapshot()
    {
        var lastModified = DateTimeOffset.Parse(
            "2026-10-11T05:00:00Z");

        var newExpires = TestTime.ToUniversalTime().AddHours(1);

        using var handler = new StubHttpMessageHandler(request =>
        {
            Assert.Equal(
                lastModified,
                request.Headers.IfModifiedSince);

            var response = new HttpResponseMessage(
                HttpStatusCode.NotModified)
            {
                Content = new ByteArrayContent([])
            };

            response.Content.Headers.Expires = newExpires;

            return response;
        });

        using var httpClient = new HttpClient(handler);
        var metClient = new MetNorwayForecastClient(httpClient);

        using var fixture = new JobFixture(
            metClient,
            CreateMalmo());

        var raw = CreateCachedMetResponse(
            expiresAtUtc: TestTime.ToUniversalTime().AddHours(-1),
            lastModifiedAtUtc: lastModified);

        fixture.RawRepository.SavedResponses.Add(raw);

        var result = await fixture.Job.RunAsync();

        Assert.Equal(1, result.Succeeded);
        Assert.Equal(0, result.Failed);
        Assert.Equal(1, result.Skipped);

        // Ett 304-svar skapar ingen ny MET-rådata eller nytt MET-snapshot
        Assert.Equal(2, fixture.RawRepository.SavedResponses.Count);

        var cached = Assert.Single(
            fixture.RawRepository.SavedResponses,
            response => response.SourceKey == "met-norway");

        Assert.Equal(raw.Id, cached.Id);
        Assert.Equal(newExpires, cached.ExpiresAtUtc);
        Assert.Equal(raw.RawJson, cached.RawJson);

        Assert.Single(
            fixture.RawRepository.SavedResponses,
            response => response.SourceKey == "smhi-snow");

        var snapshot = Assert.Single(
            fixture.ForecastRepository.SavedSnapshots);

        Assert.Equal("smhi-snow", snapshot.SourceKey);
    }

    [Fact]
    public async Task RunAsync_Met429_StopsFurtherMetRequests()
    {
        var metRequests = 0;

        using var handler = new StubHttpMessageHandler(_ =>
        {
            metRequests++;

            return new HttpResponseMessage(
                HttpStatusCode.TooManyRequests);
        });

        using var httpClient = new HttpClient(handler);
        var metClient = new MetNorwayForecastClient(httpClient);

        using var fixture = new JobFixture(
            metClient,
            CreateMalmo(),
            CreateHelsingborg());

        var result = await fixture.Job.RunAsync();

        Assert.Equal(2, result.Succeeded);
        Assert.Equal(1, result.Failed);
        Assert.Equal(1, result.Skipped);
        Assert.Equal(1, metRequests);

        Assert.Equal(
            2,
            fixture.ForecastRepository.SavedSnapshots.Count);

        Assert.All(
            fixture.ForecastRepository.SavedSnapshots,
            snapshot => Assert.Equal("smhi-snow", snapshot.SourceKey));
    }

    // Samtliga prognoskällor ska kunna återhämta sig efter HTTP 503
    [Theory]
    [InlineData("smhi-snow")]
    [InlineData("met-norway")]
    [InlineData("dwd-icon")]
    public async Task RunAsync_Http503_RetriesOnceAndSavesForecast(
        string sourceKey)
    {
        using var fixture = new JobFixture(
            true,
            true,
            CreateMalmo());

        var failingClient = sourceKey switch
        {
            "smhi-snow" => fixture.ApiClient,
            "met-norway" => fixture.MetApiClient,
            "dwd-icon" => fixture.DwdApiClient,
            _ => throw new ArgumentOutOfRangeException(
                nameof(sourceKey))
        };

        failingClient.FailingLatitude = 55.6050;
        failingClient.FailureStatusCode =
            HttpStatusCode.ServiceUnavailable;
        failingClient.FailuresBeforeSuccess = 1;

        var result = await fixture.Job.RunAsync();

        Assert.Equal(3, result.Succeeded);
        Assert.Equal(0, result.Failed);
        Assert.Equal(0, result.Skipped);

        Assert.Equal(
            2,
            failingClient.RequestedLatitudes.Count);

        Assert.Single(fixture.RetryDelays);
        Assert.Equal(
            TimeSpan.FromMinutes(5),
            fixture.RetryDelays[0]);

        Assert.Equal(3, fixture.RawRepository.SavedResponses.Count);
        Assert.Equal(3, fixture.ForecastRepository.SavedSnapshots.Count);

        Assert.Single(
            fixture.ForecastRepository.SavedSnapshots,
            snapshot => snapshot.SourceKey == sourceKey);
    }

    [Fact]
    public async Task RunAsync_Http503_RetriesOnlyFailedSourceAndLocation()
    {
        using var fixture = new JobFixture(
            true,
            true,
            CreateMalmo(),
            CreateHelsingborg());

        fixture.ApiClient.FailingLatitude = 56.0465;
        fixture.ApiClient.FailureStatusCode =
            HttpStatusCode.ServiceUnavailable;
        fixture.ApiClient.FailuresBeforeSuccess = 1;

        fixture.DwdApiClient.FailingLatitude = 55.6050;
        fixture.DwdApiClient.FailureStatusCode =
            HttpStatusCode.ServiceUnavailable;
        fixture.DwdApiClient.FailuresBeforeSuccess = 1;

        var result = await fixture.Job.RunAsync();

        Assert.Equal(6, result.Succeeded);
        Assert.Equal(0, result.Failed);
        Assert.Equal(0, result.Skipped);

        // Två misslyckade anrop väntar tillsammans till 06:35
        Assert.Single(fixture.RetryDelays);
        Assert.Equal(
            TimeSpan.FromMinutes(5),
            fixture.RetryDelays[0]);

        Assert.Equal(3, fixture.ApiClient.RequestedLatitudes.Count);
        Assert.Equal(2, fixture.MetApiClient.RequestedLatitudes.Count);
        Assert.Equal(3, fixture.DwdApiClient.RequestedLatitudes.Count);

        Assert.Equal(
            2,
            fixture.ApiClient.RequestedLatitudes.Count(
                latitude => latitude == 56.0465));

        Assert.Equal(
            2,
            fixture.DwdApiClient.RequestedLatitudes.Count(
                latitude => latitude == 55.6050));

        // Varje lyckad kombination ska bara sparas en gång
        Assert.Equal(6, fixture.RawRepository.SavedResponses.Count);
        Assert.Equal(6, fixture.ForecastRepository.SavedSnapshots.Count);

        Assert.Equal(
            6,
            fixture.ForecastRepository.SavedSnapshots
                .Select(snapshot => (
                    snapshot.SourceKey,
                    snapshot.RequestedCoordinate.Latitude,
                    snapshot.RequestedCoordinate.Longitude))
                .Distinct()
                .Count());
    }

    [Fact]
    public async Task RunAsync_Http503Twice_StopsAfterSecondAttempt()
    {
        using var fixture = new JobFixture(
            true,
            true,
            CreateMalmo());

        fixture.DwdApiClient.FailingLatitude = 55.6050;
        fixture.DwdApiClient.FailureStatusCode =
            HttpStatusCode.ServiceUnavailable;
        fixture.DwdApiClient.FailuresBeforeSuccess = 2;

        var result = await fixture.Job.RunAsync();

        Assert.Equal(2, result.Succeeded);
        Assert.Equal(1, result.Failed);
        Assert.Equal(0, result.Skipped);

        Assert.Equal(2, fixture.DwdApiClient.RequestedLatitudes.Count);
        Assert.Single(fixture.RetryDelays);

        Assert.Equal(2, fixture.RawRepository.SavedResponses.Count);
        Assert.Equal(2, fixture.ForecastRepository.SavedSnapshots.Count);

        Assert.DoesNotContain(
            fixture.ForecastRepository.SavedSnapshots,
            snapshot => snapshot.SourceKey == "dwd-icon");
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    public async Task RunAsync_OtherHttpErrors_AreNotRetried(
        HttpStatusCode statusCode)
    {
        using var fixture = new JobFixture(CreateMalmo());

        fixture.ApiClient.FailingLatitude = 55.6050;
        fixture.ApiClient.FailureStatusCode = statusCode;
        fixture.ApiClient.FailuresBeforeSuccess = 1;

        var result = await fixture.Job.RunAsync();

        Assert.Equal(0, result.Succeeded);
        Assert.Equal(1, result.Failed);
        Assert.Equal(0, result.Skipped);

        Assert.Single(fixture.ApiClient.RequestedLatitudes);
        Assert.Empty(fixture.RetryDelays);
        Assert.Empty(fixture.RawRepository.SavedResponses);
        Assert.Empty(fixture.ForecastRepository.SavedSnapshots);
    }

    [Fact]
    public async Task RunAsync_AfterRetryTime_RetriesWithoutWaiting()
    {
        using var fixture = new JobFixture(
            TestTime.AddMinutes(10).ToUniversalTime(),
            false,
            false,
            CreateMalmo());

        fixture.ApiClient.FailingLatitude = 55.6050;
        fixture.ApiClient.FailureStatusCode =
            HttpStatusCode.ServiceUnavailable;
        fixture.ApiClient.FailuresBeforeSuccess = 1;

        var result = await fixture.Job.RunAsync();

        Assert.Equal(1, result.Succeeded);
        Assert.Equal(0, result.Failed);

        Assert.Equal(2, fixture.ApiClient.RequestedLatitudes.Count);
        Assert.Empty(fixture.RetryDelays);
        Assert.Single(fixture.ForecastRepository.SavedSnapshots);
    }

    [Fact]
    public async Task RunAsync_NoHttp503_DoesNotWaitForRetry()
    {
        using var fixture = new JobFixture(
            true,
            true,
            CreateMalmo(),
            CreateHelsingborg());

        var result = await fixture.Job.RunAsync();

        Assert.Equal(6, result.Succeeded);
        Assert.Equal(0, result.Failed);
        Assert.Equal(0, result.Skipped);

        Assert.Empty(fixture.RetryDelays);
        Assert.Equal(6, fixture.ForecastRepository.SavedSnapshots.Count);
    }

    private static RawWeatherApiResponse CreateCachedMetResponse(
        DateTimeOffset expiresAtUtc,
        DateTimeOffset? lastModifiedAtUtc = null)
    {
        return new RawWeatherApiResponse(
            "met-norway",
            55.6050,
            13.0038,
            new Uri("https://api.met.no/weatherapi/locationforecast/2.0/compact?lat=55.605&lon=13.0038"),
            TestTime.ToUniversalTime().AddDays(-1),
            """{"test":"cached-forecast"}""",
            expiresAtUtc,
            lastModifiedAtUtc);
    }

    private static WeatherLocationOptions CreateMalmo()
    {
        return new WeatherLocationOptions
        {
            Name = "Malmö",
            Latitude = 55.6050,
            Longitude = 13.0038
        };
    }

    private static WeatherLocationOptions CreateHelsingborg()
    {
        return new WeatherLocationOptions
        {
            Name = "Helsingborg",
            Latitude = 56.0465,
            Longitude = 12.6945
        };
    }

    // Bygger en isolerad testmiljö utan riktiga API- eller databasanrop
    private sealed class JobFixture : IDisposable
    {
        private readonly ServiceProvider _provider;

        public JobFixture(params WeatherLocationOptions[] locations)
            : this(
                null,
                false,
                false,
                TestTime.ToUniversalTime(),
                locations)
        {
        }

        public JobFixture(
            bool includeMetNorway,
            params WeatherLocationOptions[] locations)
            : this(
                null,
                includeMetNorway,
                false,
                TestTime.ToUniversalTime(),
                locations)
        {
        }

        public JobFixture(
            bool includeMetNorway,
            bool includeDwdIcon,
            params WeatherLocationOptions[] locations)
            : this(
                null,
                includeMetNorway,
                includeDwdIcon,
                TestTime.ToUniversalTime(),
                locations)
        {
        }

        public JobFixture(
            DateTimeOffset nowUtc,
            bool includeMetNorway,
            bool includeDwdIcon,
            params WeatherLocationOptions[] locations)
            : this(
                null,
                includeMetNorway,
                includeDwdIcon,
                nowUtc,
                locations)
        {
        }

        public JobFixture(
            MetNorwayForecastClient metClient,
            params WeatherLocationOptions[] locations)
            : this(
                metClient,
                true,
                false,
                TestTime.ToUniversalTime(),
                locations)
        {
        }

        private JobFixture(
            MetNorwayForecastClient? metClient,
            bool includeMetNorway,
            bool includeDwdIcon,
            DateTimeOffset nowUtc,
            WeatherLocationOptions[] locations)
        {
            var timeProvider = new FixedTimeProvider(
                nowUtc.ToUniversalTime());

            ApiClient = new FakeApiClient(
                timeProvider,
                "smhi-snow");

            MetApiClient = new FakeApiClient(
                timeProvider,
                "met-norway");

            DwdApiClient = new FakeApiClient(
                timeProvider,
                "dwd-icon");

            RawRepository = new FakeRawRepository();
            ForecastRepository = new FakeForecastRepository();

            var services = new ServiceCollection();

            services.AddSingleton<IForecastApiClient>(ApiClient);

            services.AddSingleton<IRawWeatherApiResponseRepository>(
                RawRepository);

            services.AddSingleton<IForecastRepository>(
                ForecastRepository);

            services.AddSingleton<IForecastSnapshotMapper>(
                new FakeMapper());

            if (includeMetNorway)
            {
                services.AddSingleton<IForecastApiClient>(
                    (IForecastApiClient?)metClient ?? MetApiClient);

                services.AddSingleton<IForecastSnapshotMapper>(
                    new FakeMapper("met-norway"));
            }

            if (includeDwdIcon)
            {
                services.AddSingleton<IForecastApiClient>(DwdApiClient);

                services.AddSingleton<IForecastSnapshotMapper>(
                    new FakeMapper("dwd-icon"));
            }

            services.AddScoped<CollectForecastsService>();

            _provider = services.BuildServiceProvider();

            var configuration = new ConfigurationManager();
            configuration["WeatherDataCollection:ForecastTime"] = "06:30";

            // Simulerar fördröjningen utan att testerna väntar fem minuter
            Task DelayAsync(
                TimeSpan delay,
                CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                RetryDelays.Add(delay);
                return Task.CompletedTask;
            }

            Job = new CollectForecastsJob(
                _provider.GetRequiredService<IServiceScopeFactory>(),
                locations,
                timeProvider,
                TimeZoneInfo.FindSystemTimeZoneById(
                    "Europe/Stockholm"),
                NullLogger<CollectForecastsJob>.Instance,
                configuration,
                DelayAsync);
        }

        public CollectForecastsJob Job { get; }

        public FakeApiClient ApiClient { get; }

        public FakeApiClient MetApiClient { get; }

        public FakeApiClient DwdApiClient { get; }

        public FakeRawRepository RawRepository { get; }

        public FakeForecastRepository ForecastRepository { get; }

        public List<TimeSpan> RetryDelays { get; } = [];

        public void Dispose()
        {
            _provider.Dispose();
        }
    }

    private sealed class FixedTimeProvider(
        DateTimeOffset nowUtc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => nowUtc;
    }

    // Simulerar prognoshämtning och valfria API-fel
    private sealed class FakeApiClient(
        TimeProvider timeProvider,
        string sourceKey) : IForecastApiClient
    {
        public string SourceKey => sourceKey;

        public double? FailingLatitude { get; set; }

        public HttpStatusCode? FailureStatusCode { get; set; }

        public int FailuresBeforeSuccess { get; set; } = int.MaxValue;

        public List<double> RequestedLatitudes { get; } = [];

        public Task<ForecastApiResult> GetForecastAsync(
            double latitude,
            double longitude,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            RequestedLatitudes.Add(latitude);

            if (FailingLatitude == latitude &&
                FailuresBeforeSuccess > 0)
            {
                FailuresBeforeSuccess--;

                throw new HttpRequestException(
                    "Simulated API failure.",
                    null,
                    FailureStatusCode);
            }

            return Task.FromResult(new ForecastApiResult(
                SourceKey,
                latitude,
                longitude,
                new Uri("https://example.com/forecast"),
                timeProvider.GetUtcNow(),
                """{"test":"forecast"}"""));
        }
    }

    private sealed class FakeMapper(
        string sourceKey = "smhi-snow") : IForecastSnapshotMapper
    {
        public string SourceKey => sourceKey;

        public ForecastSnapshot Map(
            RawWeatherApiResponse rawResponse)
        {
            var coordinate = new GeographicCoordinate(
                rawResponse.RequestedLatitude,
                rawResponse.RequestedLongitude);

            return new ForecastSnapshot(
                rawResponse.Id,
                rawResponse.SourceKey,
                coordinate,
                coordinate,
                rawResponse.RetrievedAtUtc,
                null,
                null,
                [
                    new ForecastTimePoint(
                        rawResponse.RetrievedAtUtc.AddHours(1),
                        null,
                        12.0,
                        5.0,
                        null)
                ]);
        }
    }

    private sealed class FakeRawRepository
        : IRawWeatherApiResponseRepository
    {
        public List<RawWeatherApiResponse> SavedResponses { get; } = [];

        public Task SaveAsync(
            RawWeatherApiResponse response,
            CancellationToken cancellationToken = default)
        {
            SavedResponses.Add(response);
            return Task.CompletedTask;
        }

        public Task<RawWeatherApiResponse?> GetByIdAsync(
            Guid id,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(
                SavedResponses.FirstOrDefault(x => x.Id == id));
        }

        public Task<RawWeatherApiResponse?> GetLatestAsync(
            string sourceKey,
            double requestedLatitude,
            double requestedLongitude,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<RawWeatherApiResponse?>(
                SavedResponses
                    .Where(x =>
                        x.SourceKey == sourceKey &&
                        x.RequestedLatitude == requestedLatitude &&
                        x.RequestedLongitude == requestedLongitude)
                    .OrderByDescending(x => x.RetrievedAtUtc)
                    .FirstOrDefault());
        }

        public Task<IReadOnlyList<RawWeatherApiResponse>> GetHistoryAsync(
            string sourceKey,
            double requestedLatitude,
            double requestedLongitude,
            DateTimeOffset fromUtc,
            DateTimeOffset toUtc,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<RawWeatherApiResponse> results = [];
            return Task.FromResult(results);
        }

        public Task UpdateExpiresAtUtcAsync(
            Guid id,
            DateTimeOffset expiresAtUtc,
            CancellationToken cancellationToken = default)
        {
            var index = SavedResponses.FindIndex(x => x.Id == id);

            if (index < 0)
            {
                throw new InvalidOperationException(
                    "Cached raw response was not found.");
            }

            var existing = SavedResponses[index];

            SavedResponses[index] = new RawWeatherApiResponse(
                existing.Id,
                existing.SourceKey,
                existing.RequestedLatitude,
                existing.RequestedLongitude,
                existing.RequestUri,
                existing.RetrievedAtUtc,
                existing.RawJson,
                expiresAtUtc,
                existing.LastModifiedAtUtc);

            return Task.CompletedTask;
        }
    }

    private sealed class FakeForecastRepository : IForecastRepository
    {
        public List<ForecastSnapshot> SavedSnapshots { get; } = [];

        public Task SaveAsync(
            ForecastSnapshot snapshot,
            CancellationToken cancellationToken = default)
        {
            SavedSnapshots.Add(snapshot);
            return Task.CompletedTask;
        }

        public Task<ForecastSnapshot?> GetByIdAsync(
            Guid id,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(
                SavedSnapshots.FirstOrDefault(x => x.Id == id));
        }

        public Task<ForecastSnapshot?> GetByRawResponseIdAsync(
            Guid rawWeatherApiResponseId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(
                SavedSnapshots.FirstOrDefault(x =>
                    x.RawWeatherApiResponseId == rawWeatherApiResponseId));
        }

        public Task<ForecastSnapshot?> GetLatestAsync(
            string sourceKey,
            double requestedLatitude,
            double requestedLongitude,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<ForecastSnapshot?>(
                SavedSnapshots
                    .Where(x =>
                        x.SourceKey == sourceKey &&
                        x.RequestedCoordinate.Latitude ==
                            requestedLatitude &&
                        x.RequestedCoordinate.Longitude ==
                            requestedLongitude)
                    .OrderByDescending(x => x.RetrievedAtUtc)
                    .FirstOrDefault());
        }

        public Task<IReadOnlyList<ForecastSnapshot>> GetHistoryAsync(
            string sourceKey,
            double requestedLatitude,
            double requestedLongitude,
            DateTimeOffset fromUtc,
            DateTimeOffset toUtc,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<ForecastSnapshot> results = [];
            return Task.FromResult(results);
        }
    }

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, HttpResponseMessage> responseFactory)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            return Task.FromResult(responseFactory(request));
        }
    }
}
