using Clarus.Application.DataCollection;
using Clarus.Application.Interfaces.Persistence;
using Clarus.Application.Interfaces.WeatherApis;
using Clarus.Application.Models;
using Clarus.Domain.DataCollection;
using Clarus.Domain.Forecasts;
using Clarus.Domain.Locations;

namespace Clarus.UnitTests.DataCollectionTests;

public class CollectForecastsServiceTests
{
    private const double Latitude = 55.6050;
    private const double Longitude = 13.0038;
    private const string RawJson = """{"test":"forecast"}""";

    private static readonly DateTimeOffset RetrievedAtUtc =
        new(2026, 10, 12, 10, 0, 0, TimeSpan.Zero);

    private static readonly Uri RequestUri =
        new("https://example.com/forecast");

    [Fact]
    public async Task CollectAsync_SavesRawResponseAndLinkedSnapshot()
    {
        var apiClient = new FakeForecastApiClient();
        var rawRepository = new FakeRawRepository();
        var mapper = new FakeForecastSnapshotMapper();
        var forecastRepository = new FakeForecastRepository();

        var service = CreateService(
            apiClient,
            rawRepository,
            mapper,
            forecastRepository);

        var result = await service.CollectAsync(
            Latitude,
            Longitude);

        var savedRaw = Assert.Single(rawRepository.SavedResponses);
        var snapshot = Assert.Single(forecastRepository.SavedSnapshots);

        Assert.Same(result, savedRaw);
        Assert.Same(result, mapper.MappedRawResponse);

        Assert.NotEqual(Guid.Empty, result.Id);
        Assert.Equal("smhi-snow", result.SourceKey);
        Assert.Equal(Latitude, result.RequestedLatitude);
        Assert.Equal(Longitude, result.RequestedLongitude);
        Assert.Equal(RequestUri, result.RequestUri);
        Assert.Equal(RetrievedAtUtc, result.RetrievedAtUtc);
        Assert.Equal(RawJson, result.RawJson);

        Assert.NotEqual(Guid.Empty, snapshot.Id);
        Assert.Equal(result.Id, snapshot.RawWeatherApiResponseId);
        Assert.Equal(result.SourceKey, snapshot.SourceKey);
        Assert.Equal(result.RetrievedAtUtc, snapshot.RetrievedAtUtc);
        Assert.Single(snapshot.Values);
    }

    [Fact]
    public async Task CollectAsync_ForwardsCancellationToken()
    {
        var apiClient = new FakeForecastApiClient();
        var rawRepository = new FakeRawRepository();
        var mapper = new FakeForecastSnapshotMapper();
        var forecastRepository = new FakeForecastRepository();

        var service = CreateService(
            apiClient,
            rawRepository,
            mapper,
            forecastRepository);

        using var cancellation = new CancellationTokenSource();

        await service.CollectAsync(
            Latitude,
            Longitude,
            cancellation.Token);

        Assert.Equal(
            cancellation.Token,
            apiClient.ReceivedToken);

        Assert.Equal(
            cancellation.Token,
            rawRepository.ReceivedToken);

        Assert.Equal(
            cancellation.Token,
            forecastRepository.ReceivedToken);
    }

    [Fact]
    public async Task CollectAsync_WhenApiFails_DoesNotSave()
    {
        var apiClient = new FakeForecastApiClient
        {
            ExceptionToThrow =
                new HttpRequestException("API unavailable")
        };

        var rawRepository = new FakeRawRepository();
        var mapper = new FakeForecastSnapshotMapper();
        var forecastRepository = new FakeForecastRepository();

        var service = CreateService(
            apiClient,
            rawRepository,
            mapper,
            forecastRepository);

        await Assert.ThrowsAsync<HttpRequestException>(
            () => service.CollectAsync(Latitude, Longitude));

        Assert.Empty(rawRepository.SavedResponses);
        Assert.Empty(forecastRepository.SavedSnapshots);
        Assert.Equal(0, mapper.CallCount);
    }

    [Fact]
    public async Task CollectAsync_WhenRawSaveFails_DoesNotMapOrSaveSnapshot()
    {
        var apiClient = new FakeForecastApiClient();

        var rawRepository = new FakeRawRepository
        {
            ExceptionToThrow =
                new InvalidOperationException("Raw storage unavailable")
        };

        var mapper = new FakeForecastSnapshotMapper();
        var forecastRepository = new FakeForecastRepository();

        var service = CreateService(
            apiClient,
            rawRepository,
            mapper,
            forecastRepository);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.CollectAsync(Latitude, Longitude));

        Assert.Empty(rawRepository.SavedResponses);
        Assert.Equal(0, mapper.CallCount);
        Assert.Empty(forecastRepository.SavedSnapshots);
    }

    [Fact]
    public async Task CollectAsync_WhenMappingFails_PreservesRawResponse()
    {
        var apiClient = new FakeForecastApiClient();
        var rawRepository = new FakeRawRepository();

        var mapper = new FakeForecastSnapshotMapper
        {
            ExceptionToThrow =
                new InvalidDataException("Invalid forecast data")
        };

        var forecastRepository = new FakeForecastRepository();

        var service = CreateService(
            apiClient,
            rawRepository,
            mapper,
            forecastRepository);

        await Assert.ThrowsAsync<InvalidDataException>(
            () => service.CollectAsync(Latitude, Longitude));

        Assert.Single(rawRepository.SavedResponses);
        Assert.Equal(1, mapper.CallCount);
        Assert.Empty(forecastRepository.SavedSnapshots);
    }

    [Fact]
    public async Task CollectAsync_WhenSnapshotSaveFails_PreservesRawResponse()
    {
        var apiClient = new FakeForecastApiClient();
        var rawRepository = new FakeRawRepository();
        var mapper = new FakeForecastSnapshotMapper();

        var forecastRepository = new FakeForecastRepository
        {
            ExceptionToThrow =
                new InvalidOperationException("Snapshot storage unavailable")
        };

        var service = CreateService(
            apiClient,
            rawRepository,
            mapper,
            forecastRepository);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.CollectAsync(Latitude, Longitude));

        Assert.Single(rawRepository.SavedResponses);
        Assert.Equal(1, mapper.CallCount);
        Assert.Empty(forecastRepository.SavedSnapshots);
    }

    [Fact]
    public async Task CollectAsync_WhenCalledTwice_CreatesDistinctRecords()
    {
        var apiClient = new FakeForecastApiClient();
        var rawRepository = new FakeRawRepository();
        var mapper = new FakeForecastSnapshotMapper();
        var forecastRepository = new FakeForecastRepository();

        var service = CreateService(
            apiClient,
            rawRepository,
            mapper,
            forecastRepository);

        var first = await service.CollectAsync(
            Latitude,
            Longitude);

        var second = await service.CollectAsync(
            Latitude,
            Longitude);

        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(2, rawRepository.SavedResponses.Count);
        Assert.Equal(2, forecastRepository.SavedSnapshots.Count);

        var firstSnapshot = forecastRepository.SavedSnapshots[0];
        var secondSnapshot = forecastRepository.SavedSnapshots[1];

        Assert.NotEqual(firstSnapshot.Id, secondSnapshot.Id);
        Assert.Equal(first.Id, firstSnapshot.RawWeatherApiResponseId);
        Assert.Equal(second.Id, secondSnapshot.RawWeatherApiResponseId);
    }

    [Fact]
    public async Task SaveResultAsync_PreservesHttpCacheMetadata()
    {
        var service = CreateService(
            new FakeForecastApiClient(),
            new FakeRawRepository(),
            new FakeForecastSnapshotMapper(),
            new FakeForecastRepository());

        var expires = DateTimeOffset.Parse(
            "2026-10-12T12:00:00Z");

        var lastModified = DateTimeOffset.Parse(
            "2026-10-12T06:00:00Z");

        var result = new ForecastApiResult(
            "smhi-snow",
            Latitude,
            Longitude,
            RequestUri,
            RetrievedAtUtc,
            RawJson,
            expires,
            lastModified);

        var raw = await service.SaveResultAsync(result);

        Assert.Equal(expires, raw.ExpiresAtUtc);
        Assert.Equal(lastModified, raw.LastModifiedAtUtc);
    }

    [Fact]
    public void Constructor_DifferentSourceKeys_ThrowsArgumentException()
    {
        var apiClient = new FakeForecastApiClient();
        var rawRepository = new FakeRawRepository();

        var mapper = new FakeForecastSnapshotMapper
        {
            SourceKey = "met-norway"
        };

        var forecastRepository = new FakeForecastRepository();

        Assert.Throws<ArgumentException>(
            () => CreateService(
                apiClient,
                rawRepository,
                mapper,
                forecastRepository));
    }

    private static CollectForecastsService CreateService(
        IForecastApiClient apiClient,
        IRawWeatherApiResponseRepository rawRepository,
        IForecastSnapshotMapper mapper,
        IForecastRepository forecastRepository)
    {
        return new CollectForecastsService(
            apiClient,
            rawRepository,
            mapper,
            forecastRepository);
    }

    // Simulerar ett API-anrop utan nätverksanslutning
    private class FakeForecastApiClient : IForecastApiClient
    {
        public string SourceKey => "smhi-snow";

        public Exception? ExceptionToThrow { get; init; }

        public CancellationToken ReceivedToken { get; private set; }

        public Task<ForecastApiResult> GetForecastAsync(
            double latitude,
            double longitude,
            CancellationToken cancellationToken = default)
        {
            ReceivedToken = cancellationToken;

            if (ExceptionToThrow is not null)
            {
                return Task.FromException<ForecastApiResult>(
                    ExceptionToThrow);
            }

            return Task.FromResult(
                new ForecastApiResult(
                    SourceKey,
                    latitude,
                    longitude,
                    RequestUri,
                    RetrievedAtUtc,
                    RawJson));
        }
    }

    // Simulerar lagring av råsvar
    private class FakeRawRepository : IRawWeatherApiResponseRepository
    {
        public List<RawWeatherApiResponse> SavedResponses { get; } = [];

        public Exception? ExceptionToThrow { get; init; }

        public CancellationToken ReceivedToken { get; private set; }

        public Task SaveAsync(
            RawWeatherApiResponse response,
            CancellationToken cancellationToken = default)
        {
            ReceivedToken = cancellationToken;

            if (ExceptionToThrow is not null)
            {
                return Task.FromException(ExceptionToThrow);
            }

            SavedResponses.Add(response);
            return Task.CompletedTask;
        }

        public Task<RawWeatherApiResponse?> GetByIdAsync(
            Guid id,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<RawWeatherApiResponse?>(null);
        }

        public Task<RawWeatherApiResponse?> GetLatestAsync(
            string sourceKey,
            double requestedLatitude,
            double requestedLongitude,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<RawWeatherApiResponse?>(null);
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
            return Task.CompletedTask;
        }
    }

    // Simulerar omvandlingen till ett prognossnapshot
    private class FakeForecastSnapshotMapper : IForecastSnapshotMapper
    {
        public string SourceKey { get; init; } = "smhi-snow";

        public Exception? ExceptionToThrow { get; init; }

        public int CallCount { get; private set; }

        public RawWeatherApiResponse? MappedRawResponse { get; private set; }

        public ForecastSnapshot Map(RawWeatherApiResponse rawResponse)
        {
            CallCount++;
            MappedRawResponse = rawResponse;

            if (ExceptionToThrow is not null)
            {
                throw ExceptionToThrow;
            }

            return new ForecastSnapshot(
                rawResponse.Id,
                rawResponse.SourceKey,
                new GeographicCoordinate(
                    rawResponse.RequestedLatitude,
                    rawResponse.RequestedLongitude),
                new GeographicCoordinate(
                    rawResponse.RequestedLatitude,
                    rawResponse.RequestedLongitude),
                rawResponse.RetrievedAtUtc,
                null,
                null,
                [
                    new ForecastTimePoint(
                        new DateTimeOffset(
                            2026, 10, 13, 12, 0, 0, TimeSpan.Zero),
                        null,
                        10.5,
                        4.2,
                        null)
                ]);
        }
    }

    // Simulerar lagring av strukturerade prognoser
    private class FakeForecastRepository : IForecastRepository
    {
        public List<ForecastSnapshot> SavedSnapshots { get; } = [];

        public Exception? ExceptionToThrow { get; init; }

        public CancellationToken ReceivedToken { get; private set; }

        public Task SaveAsync(
            ForecastSnapshot snapshot,
            CancellationToken cancellationToken = default)
        {
            ReceivedToken = cancellationToken;

            if (ExceptionToThrow is not null)
            {
                return Task.FromException(ExceptionToThrow);
            }

            SavedSnapshots.Add(snapshot);
            return Task.CompletedTask;
        }

        public Task<ForecastSnapshot?> GetByIdAsync(
            Guid id,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<ForecastSnapshot?>(null);
        }

        public Task<ForecastSnapshot?> GetByRawResponseIdAsync(
            Guid rawWeatherApiResponseId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<ForecastSnapshot?>(null);
        }

        public Task<ForecastSnapshot?> GetLatestAsync(
            string sourceKey,
            double requestedLatitude,
            double requestedLongitude,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<ForecastSnapshot?>(null);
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
}
