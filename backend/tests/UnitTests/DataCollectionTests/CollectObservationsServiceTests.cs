using Clarus.Application.DataCollection;
using Clarus.Application.Interfaces.Persistence;
using Clarus.Application.Interfaces.WeatherApis;
using Clarus.Domain.DataCollection;
using Clarus.Domain.Locations;
using Clarus.Domain.Observations;

namespace Clarus.UnitTests.DataCollectionTests;

// Verifierar observationsinsamlingen utan riktiga API- eller databasanrop
public class CollectObservationsServiceTests
{
    private const string LocationName = "Malmö";
    private const string StationId = "52350";
    private const int ParameterId = 1;
    private const double Latitude = 55.5715;
    private const double Longitude = 13.0708;

    private static readonly DateTimeOffset RetrievedAtUtc =
        new(2026, 10, 19, 8, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset ObservedAtUtc =
        new(2026, 10, 18, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CollectAsync_SavesRawResponseAndLinkedObservation()
    {
        var client = new FakeObservationApiClient();
        var rawRepository = new FakeRawRepository();
        var mapper = new FakeObservationMapper();
        var observationRepository = new FakeObservationRepository();

        var service = new CollectObservationsService(
            client,
            rawRepository,
            mapper,
            observationRepository);

        var response = await service.CollectAsync(
            LocationName,
            StationId,
            ParameterId,
            Latitude,
            Longitude);

        var savedRaw = Assert.Single(rawRepository.SavedResponses);
        var observation = Assert.Single(
            observationRepository.SavedObservations);

        Assert.Same(response, savedRaw);
        Assert.Same(response, mapper.MappedResponse);
        Assert.Equal(response.Id, observation.RawWeatherApiResponseId);
        Assert.Equal(response.SourceKey, observation.SourceKey);
        Assert.Equal(StationId, observation.StationId);
        Assert.Equal(LocationName, observation.LocationName);
        Assert.Equal(ParameterId, observation.ParameterId);

        Assert.Equal(1, client.CallCount);
        Assert.Equal(1, mapper.CallCount);
        Assert.Equal(1, observationRepository.CallCount);
    }

    [Fact]
    public async Task CollectAsync_ForwardsCancellationToken()
    {
        var client = new FakeObservationApiClient();
        var rawRepository = new FakeRawRepository();
        var mapper = new FakeObservationMapper();
        var observationRepository = new FakeObservationRepository();

        var service = new CollectObservationsService(
            client,
            rawRepository,
            mapper,
            observationRepository);

        using var cancellation = new CancellationTokenSource();

        await service.CollectAsync(
            LocationName,
            StationId,
            ParameterId,
            Latitude,
            Longitude,
            cancellation.Token);

        Assert.Equal(cancellation.Token, client.ReceivedToken);
        Assert.Equal(cancellation.Token, rawRepository.ReceivedToken);
        Assert.Equal(
            cancellation.Token,
            observationRepository.ReceivedToken);
    }

    [Fact]
    public async Task CollectAsync_WhenApiFails_DoesNotSave()
    {
        var client = new FakeObservationApiClient
        {
            ExceptionToThrow = new HttpRequestException(
                "SMHI unavailable")
        };

        var rawRepository = new FakeRawRepository();
        var mapper = new FakeObservationMapper();
        var observationRepository = new FakeObservationRepository();

        var service = new CollectObservationsService(
            client,
            rawRepository,
            mapper,
            observationRepository);

        await Assert.ThrowsAsync<HttpRequestException>(
            () => service.CollectAsync(
                LocationName,
                StationId,
                ParameterId,
                Latitude,
                Longitude));

        Assert.Empty(rawRepository.SavedResponses);
        Assert.Empty(observationRepository.SavedObservations);
        Assert.Equal(0, mapper.CallCount);
    }

    [Fact]
    public async Task CollectAsync_WhenRawSaveFails_DoesNotMap()
    {
        var client = new FakeObservationApiClient();
        var rawRepository = new FakeRawRepository
        {
            ExceptionToThrow = new InvalidOperationException(
                "Raw storage unavailable")
        };

        var mapper = new FakeObservationMapper();
        var observationRepository = new FakeObservationRepository();

        var service = new CollectObservationsService(
            client,
            rawRepository,
            mapper,
            observationRepository);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.CollectAsync(
                LocationName,
                StationId,
                ParameterId,
                Latitude,
                Longitude));

        Assert.Equal(0, mapper.CallCount);
        Assert.Empty(observationRepository.SavedObservations);
    }

    [Fact]
    public async Task CollectAsync_WhenMappingFails_PreservesRawResponse()
    {
        var client = new FakeObservationApiClient();
        var rawRepository = new FakeRawRepository();
        var mapper = new FakeObservationMapper
        {
            ExceptionToThrow = new InvalidDataException(
                "Invalid SMHI response")
        };

        var observationRepository = new FakeObservationRepository();

        var service = new CollectObservationsService(
            client,
            rawRepository,
            mapper,
            observationRepository);

        await Assert.ThrowsAsync<InvalidDataException>(
            () => service.CollectAsync(
                LocationName,
                StationId,
                ParameterId,
                Latitude,
                Longitude));

        Assert.Single(rawRepository.SavedResponses);
        Assert.Empty(observationRepository.SavedObservations);
    }

    [Fact]
    public async Task CollectAsync_WhenObservationSaveFails_PreservesRaw()
    {
        var client = new FakeObservationApiClient();
        var rawRepository = new FakeRawRepository();
        var mapper = new FakeObservationMapper();
        var observationRepository = new FakeObservationRepository
        {
            ExceptionToThrow = new InvalidOperationException(
                "Observation storage unavailable")
        };

        var service = new CollectObservationsService(
            client,
            rawRepository,
            mapper,
            observationRepository);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.CollectAsync(
                LocationName,
                StationId,
                ParameterId,
                Latitude,
                Longitude));

        Assert.Single(rawRepository.SavedResponses);
        Assert.Equal(1, mapper.CallCount);
        Assert.Empty(observationRepository.SavedObservations);
    }

    [Fact]
    public void Constructor_DifferentSourceKeys_ThrowsArgumentException()
    {
        var mapper = new FakeObservationMapper
        {
            SourceKey = "different-source"
        };

        Assert.Throws<ArgumentException>(
            () => new CollectObservationsService(
                new FakeObservationApiClient(),
                new FakeRawRepository(),
                mapper,
                new FakeObservationRepository()));
    }

    // Simulerar hämtning av observationer
    private class FakeObservationApiClient : IObservationApiClient
    {
        public string SourceKey => "smhi-metobs";

        public int CallCount { get; private set; }

        public CancellationToken ReceivedToken { get; private set; }

        public Exception? ExceptionToThrow { get; init; }

        public Task<RawWeatherApiResponse> GetObservationsAsync(
            string stationId,
            int parameterId,
            double latitude,
            double longitude,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            ReceivedToken = cancellationToken;

            if (ExceptionToThrow is not null)
            {
                return Task.FromException<RawWeatherApiResponse>(
                    ExceptionToThrow);
            }

            return Task.FromResult(new RawWeatherApiResponse(
                SourceKey,
                latitude,
                longitude,
                new Uri("https://example.com/observations"),
                RetrievedAtUtc,
                """{"test":"observation"}"""));
        }
    }

    // Simulerar lagring av rådata
    private class FakeRawRepository : IRawWeatherApiResponseRepository
    {
        public List<RawWeatherApiResponse> SavedResponses { get; } = [];

        public CancellationToken ReceivedToken { get; private set; }

        public Exception? ExceptionToThrow { get; init; }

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

    // Simulerar omvandling till strukturerade observationer
    private class FakeObservationMapper : IObservationMapper
    {
        public string SourceKey { get; init; } = "smhi-metobs";

        public int CallCount { get; private set; }

        public RawWeatherApiResponse? MappedResponse { get; private set; }

        public Exception? ExceptionToThrow { get; init; }

        public IReadOnlyList<WeatherObservation> Map(
            RawWeatherApiResponse rawResponse,
            string locationName,
            string stationId,
            int parameterId)
        {
            CallCount++;
            MappedResponse = rawResponse;

            if (ExceptionToThrow is not null)
            {
                throw ExceptionToThrow;
            }

            return
            [
                new WeatherObservation(
                    rawResponse.Id,
                    rawResponse.SourceKey,
                    locationName,
                    stationId,
                    "Malmö A",
                    new GeographicCoordinate(Latitude, Longitude),
                    parameterId,
                    ObservedAtUtc,
                    parameterId == 7
                        ? ObservedAtUtc.AddHours(-1)
                        : null,
                    6.8,
                    "celsius",
                    "G",
                    rawResponse.RetrievedAtUtc)
            ];
        }
    }

    // Simulerar lagring av bearbetade observationer
    private class FakeObservationRepository : IObservationRepository
    {
        public List<WeatherObservation> SavedObservations { get; } = [];

        public int CallCount { get; private set; }

        public CancellationToken ReceivedToken { get; private set; }

        public Exception? ExceptionToThrow { get; init; }

        public Task UpsertAsync(
            IReadOnlyList<WeatherObservation> observations,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            ReceivedToken = cancellationToken;

            if (ExceptionToThrow is not null)
            {
                return Task.FromException(ExceptionToThrow);
            }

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
