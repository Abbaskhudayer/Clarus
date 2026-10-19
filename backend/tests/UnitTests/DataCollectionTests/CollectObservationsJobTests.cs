using Clarus.Application.DataCollection;
using Clarus.Application.Interfaces.Persistence;
using Clarus.Application.Interfaces.WeatherApis;
using Clarus.Domain.DataCollection;
using Clarus.Domain.Locations;
using Clarus.Domain.Observations;
using Clarus.Infrastructure.Configuration;
using Clarus.Worker.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Clarus.UnitTests.DataCollectionTests;

// Verifierar observationsjobbets flöde utan externa anslutningar
public class CollectObservationsJobTests
{
    private static readonly DateTimeOffset ObservedAtUtc =
        new(2026, 10, 18, 8, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset RetrievedAtUtc =
        new(2026, 10, 19, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task RunAsync_TwoStations_CollectsAllSixCombinations()
    {
        using var fixture = new JobFixture(
            CreateMalmo(),
            CreateHelsingborg());

        var result = await fixture.Job.RunAsync();

        Assert.Equal(6, result.Succeeded);
        Assert.Equal(0, result.Failed);
        Assert.Equal(0, result.Skipped);

        Assert.Equal(6, fixture.ApiClient.Requests.Count);
        Assert.Equal(6, fixture.RawRepository.SavedResponses.Count);
        Assert.Equal(
            6,
            fixture.ObservationRepository.SavedObservations.Count);

        foreach (var stationId in new[] { "52350", "62040" })
        {
            foreach (var parameterId in new[] { 1, 4, 7 })
            {
                Assert.Contains(
                    fixture.ApiClient.Requests,
                    request =>
                        request.StationId == stationId &&
                        request.ParameterId == parameterId);

                Assert.Contains(
                    fixture.ObservationRepository.SavedObservations,
                    observation =>
                        observation.StationId == stationId &&
                        observation.ParameterId == parameterId);
            }
        }

        Assert.All(
            fixture.RawRepository.SavedResponses,
            response => Assert.Equal("smhi-metobs", response.SourceKey));
    }

    [Fact]
    public async Task RunAsync_OneApiFailure_ContinuesOtherCollections()
    {
        using var fixture = new JobFixture(
            CreateMalmo(),
            CreateHelsingborg());

        // Simulerar att nederbörden för Malmö inte kan hämtas
        fixture.ApiClient.Failure = ("52350", 7);

        var result = await fixture.Job.RunAsync();

        Assert.Equal(5, result.Succeeded);
        Assert.Equal(1, result.Failed);
        Assert.Equal(0, result.Skipped);

        // Alla sex kombinationer ska fortfarande ha försökts
        Assert.Equal(6, fixture.ApiClient.Requests.Count);

        Assert.Equal(5, fixture.RawRepository.SavedResponses.Count);
        Assert.Equal(
            5,
            fixture.ObservationRepository.SavedObservations.Count);

        Assert.DoesNotContain(
            fixture.ObservationRepository.SavedObservations,
            observation =>
                observation.StationId == "52350" &&
                observation.ParameterId == 7);

        Assert.Contains(
            fixture.ObservationRepository.SavedObservations,
            observation =>
                observation.StationId == "62040" &&
                observation.ParameterId == 7);
    }

    [Fact]
    public async Task RunAsync_CancelledBeforeStart_DoesNotCollect()
    {
        using var fixture = new JobFixture(
            CreateMalmo(),
            CreateHelsingborg());

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => fixture.Job.RunAsync(cancellation.Token));

        Assert.Empty(fixture.ApiClient.Requests);
        Assert.Empty(fixture.RawRepository.SavedResponses);
        Assert.Empty(fixture.ObservationRepository.SavedObservations);
    }

    private static SmhiObservationStationOptions CreateMalmo()
    {
        return new SmhiObservationStationOptions
        {
            Name = "Malmö",
            StationId = "52350",
            Latitude = 55.5715,
            Longitude = 13.0708
        };
    }

    private static SmhiObservationStationOptions CreateHelsingborg()
    {
        return new SmhiObservationStationOptions
        {
            Name = "Helsingborg",
            StationId = "62040",
            Latitude = 56.0304,
            Longitude = 12.7628
        };
    }

    // Bygger ett observationsjobb med simulerade beroenden
    private sealed class JobFixture : IDisposable
    {
        private readonly ServiceProvider _provider;

        public JobFixture(
            params SmhiObservationStationOptions[] stations)
        {
            ApiClient = new FakeObservationApiClient();
            RawRepository = new FakeRawRepository();
            ObservationRepository = new FakeObservationRepository();

            var services = new ServiceCollection();

            services.AddSingleton<IObservationApiClient>(ApiClient);

            services.AddSingleton<IRawWeatherApiResponseRepository>(
                RawRepository);

            services.AddSingleton<IObservationMapper>(
                new FakeObservationMapper());

            services.AddSingleton<IObservationRepository>(
                ObservationRepository);

            services.AddTransient<CollectObservationsService>();

            _provider = services.BuildServiceProvider();

            Job = new CollectObservationsJob(
                _provider.GetRequiredService<IServiceScopeFactory>(),
                stations,
                NullLogger<CollectObservationsJob>.Instance);
        }

        public CollectObservationsJob Job { get; }

        public FakeObservationApiClient ApiClient { get; }

        public FakeRawRepository RawRepository { get; }

        public FakeObservationRepository ObservationRepository { get; }

        public void Dispose()
        {
            _provider.Dispose();
        }
    }

    // Registrerar API-anrop och kan simulera ett enskilt fel
    private sealed class FakeObservationApiClient : IObservationApiClient
    {
        public string SourceKey => "smhi-metobs";

        public List<(string StationId, int ParameterId)> Requests
        {
            get;
        } = [];

        public (string StationId, int ParameterId)? Failure { get; set; }

        public Task<RawWeatherApiResponse> GetObservationsAsync(
            string stationId,
            int parameterId,
            double latitude,
            double longitude,
            CancellationToken cancellationToken = default)
        {
            Requests.Add((stationId, parameterId));

            if (Failure is { } failure &&
                failure.StationId == stationId &&
                failure.ParameterId == parameterId)
            {
                return Task.FromException<RawWeatherApiResponse>(
                    new HttpRequestException(
                        "Simulated SMHI API failure."));
            }

            return Task.FromResult(new RawWeatherApiResponse(
                SourceKey,
                latitude,
                longitude,
                new Uri(
                    $"https://example.com/observations/{stationId}/{parameterId}"),
                RetrievedAtUtc,
                """{"test":"observation"}"""));
        }
    }

    // Simulerar lagring av råa API-svar
    private sealed class FakeRawRepository : IRawWeatherApiResponseRepository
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
            throw new NotSupportedException();
        }

        public Task<RawWeatherApiResponse?> GetLatestAsync(
            string sourceKey,
            double requestedLatitude,
            double requestedLongitude,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<IReadOnlyList<RawWeatherApiResponse>> GetHistoryAsync(
            string sourceKey,
            double requestedLatitude,
            double requestedLongitude,
            DateTimeOffset fromUtc,
            DateTimeOffset toUtc,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task UpdateExpiresAtUtcAsync(
            Guid id,
            DateTimeOffset expiresAtUtc,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }
    }

    // Skapar en observation för varje lyckad API-hämtning
    private sealed class FakeObservationMapper : IObservationMapper
    {
        public string SourceKey => "smhi-metobs";

        public IReadOnlyList<WeatherObservation> Map(
            RawWeatherApiResponse rawResponse,
            string locationName,
            string stationId,
            int parameterId)
        {
            var unit = parameterId switch
            {
                1 => "celsius",
                4 => "meter per sekund",
                7 => "millimeter",
                _ => throw new ArgumentOutOfRangeException(
                    nameof(parameterId))
            };

            return
            [
                new WeatherObservation(
                    rawWeatherApiResponseId: rawResponse.Id,
                    sourceKey: rawResponse.SourceKey,
                    locationName: locationName,
                    stationId: stationId,
                    stationName: stationId == "52350"
                        ? "Malmö A"
                        : "Helsingborg A",
                    stationCoordinate: new GeographicCoordinate(
                        rawResponse.RequestedLatitude,
                        rawResponse.RequestedLongitude),
                    parameterId: parameterId,
                    observedAtUtc: ObservedAtUtc,
                    intervalStartUtc: parameterId == 7
                        ? ObservedAtUtc.AddHours(-1)
                        : null,
                    value: parameterId == 7 ? 0.5 : 6.8,
                    unit: unit,
                    quality: "G",
                    retrievedAtUtc: rawResponse.RetrievedAtUtc)
            ];
        }
    }

    // Registrerar de observationer som jobbet försöker spara
    private sealed class FakeObservationRepository : IObservationRepository
    {
        public List<WeatherObservation> SavedObservations { get; } = [];

        public Task UpsertAsync(
            IReadOnlyList<WeatherObservation> observations,
            CancellationToken cancellationToken = default)
        {
            SavedObservations.AddRange(observations);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<WeatherObservation>> GetHistoryAsync(
            string stationId,
            int parameterId,
            DateTimeOffset fromUtc,
            DateTimeOffset toUtc,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }
    }
}
