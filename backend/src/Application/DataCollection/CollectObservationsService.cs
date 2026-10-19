using Clarus.Application.Interfaces.Persistence;
using Clarus.Application.Interfaces.WeatherApis;
using Clarus.Domain.DataCollection;

namespace Clarus.Application.DataCollection;

// Hämtar observationer och sparar både rådata och mätvärden
public class CollectObservationsService
{
    private readonly IObservationApiClient _observationApiClient;
    private readonly IRawWeatherApiResponseRepository _rawRepository;
    private readonly IObservationMapper _observationMapper;
    private readonly IObservationRepository _observationRepository;

    public CollectObservationsService(
        IObservationApiClient observationApiClient,
        IRawWeatherApiResponseRepository rawRepository,
        IObservationMapper observationMapper,
        IObservationRepository observationRepository)
    {
        _observationApiClient = observationApiClient
            ?? throw new ArgumentNullException(nameof(observationApiClient));

        _rawRepository = rawRepository
            ?? throw new ArgumentNullException(nameof(rawRepository));

        _observationMapper = observationMapper
            ?? throw new ArgumentNullException(nameof(observationMapper));

        _observationRepository = observationRepository
            ?? throw new ArgumentNullException(nameof(observationRepository));

        if (!string.Equals(
            _observationApiClient.SourceKey,
            _observationMapper.SourceKey,
            StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Observation client and mapper must use the same source key.",
                nameof(observationMapper));
        }
    }

    // Hämtar och lagrar en parameter för en observationsstation
    public async Task<RawWeatherApiResponse> CollectAsync(
        string locationName,
        string stationId,
        int parameterId,
        double latitude,
        double longitude,
        CancellationToken cancellationToken = default)
    {
        var rawResponse =
            await _observationApiClient.GetObservationsAsync(
                stationId,
                parameterId,
                latitude,
                longitude,
                cancellationToken);

        // Originalsvaret sparas innan mätvärdena bearbetas
        await _rawRepository.SaveAsync(
            rawResponse,
            cancellationToken);

        var observations = _observationMapper.Map(
            rawResponse,
            locationName,
            stationId,
            parameterId);

        await _observationRepository.UpsertAsync(
            observations,
            cancellationToken);

        return rawResponse;
    }
}
