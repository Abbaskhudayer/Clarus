
using Clarus.Application.DataCollection;
using Clarus.Application.Interfaces.Persistence;
using Clarus.Application.Interfaces.WeatherApis;
using Clarus.Application.Models;
using Clarus.Domain.DataCollection;

namespace Clarus.UnitTests.DataCollectionTests;

public class CollectForecastsServiceTests
{
    private const double Latitude = 55.6050;
    private const double Longitude = 13.0038;
    private const string RawJson = """{"test":"forecast"}""";

    private static readonly DateTimeOffset RetrievedAtUtc =
        new(2026, 10, 11, 10, 0, 0, TimeSpan.Zero);

    private static readonly Uri RequestUri =
        new("https://example.com/forecast");

    [Fact]
    public async Task CollectAsync_SavesCompleteRawResponse()
    {
        var apiClient = new FakeForecastApiClient();
        var repository = new FakeRawRepository();

        var service = new CollectForecastsService(
            apiClient,
            repository);

        var result = await service.CollectAsync(
            Latitude,
            Longitude);

        Assert.NotNull(repository.SavedResponse);
        Assert.Same(result, repository.SavedResponse);
        Assert.NotEqual(Guid.Empty, result.Id);
        Assert.Equal("smhi-snow", result.SourceKey);
        Assert.Equal(Latitude, result.RequestedLatitude);
        Assert.Equal(Longitude, result.RequestedLongitude);
        Assert.Equal(RequestUri, result.RequestUri);
        Assert.Equal(RetrievedAtUtc, result.RetrievedAtUtc);
        Assert.Equal(RawJson, result.RawJson);
        Assert.Equal(1, repository.SaveCount);
    }

    [Fact]
    public async Task CollectAsync_ForwardsCancellationToken()
    {
        var apiClient = new FakeForecastApiClient();
        var repository = new FakeRawRepository();

        var service = new CollectForecastsService(
            apiClient,
            repository);

        using var cancellation = new CancellationTokenSource();

        await service.CollectAsync(
            Latitude,
            Longitude,
            cancellation.Token);

        Assert.Equal(cancellation.Token, apiClient.ReceivedToken);
        Assert.Equal(cancellation.Token, repository.ReceivedToken);
    }

    [Fact]
    public async Task CollectAsync_WhenApiFails_DoesNotSave()
    {
        var apiClient = new FakeForecastApiClient
        {
            ExceptionToThrow = new HttpRequestException(
                "API unavailable")
        };

        var repository = new FakeRawRepository();

        var service = new CollectForecastsService(
            apiClient,
            repository);

        await Assert.ThrowsAsync<HttpRequestException>(
            () => service.CollectAsync(Latitude, Longitude));

        Assert.Equal(0, repository.SaveCount);
    }

    [Fact]
    public async Task CollectAsync_WhenSaveFails_PropagatesException()
    {
        var apiClient = new FakeForecastApiClient();

        var repository = new FakeRawRepository
        {
            ExceptionToThrow = new InvalidOperationException(
                "Database unavailable")
        };

        var service = new CollectForecastsService(
            apiClient,
            repository);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.CollectAsync(Latitude, Longitude));

        Assert.Equal(1, repository.SaveCount);
    }

    [Fact]
    public async Task CollectAsync_WhenCalledTwice_CreatesDistinctRecords()
    {
        var apiClient = new FakeForecastApiClient();
        var repository = new FakeRawRepository();

        var service = new CollectForecastsService(
            apiClient,
            repository);

        var first = await service.CollectAsync(
            Latitude,
            Longitude);

        var second = await service.CollectAsync(
            Latitude,
            Longitude);

        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(2, repository.SaveCount);
    }

    // Simulerar prognosklienten utan externa HTTP-anrop
    private sealed class FakeForecastApiClient : IForecastApiClient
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

    // Simulerar databasen och registrerar sparade råsvar
    private sealed class FakeRawRepository
        : IRawWeatherApiResponseRepository
    {
        public RawWeatherApiResponse? SavedResponse { get; private set; }

        public int SaveCount { get; private set; }

        public CancellationToken ReceivedToken { get; private set; }

        public Exception? ExceptionToThrow { get; init; }

        public Task SaveAsync(
            RawWeatherApiResponse response,
            CancellationToken cancellationToken = default)
        {
            SaveCount++;
            ReceivedToken = cancellationToken;

            if (ExceptionToThrow is not null)
            {
                return Task.FromException(ExceptionToThrow);
            }

            SavedResponse = response;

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
    }
}
