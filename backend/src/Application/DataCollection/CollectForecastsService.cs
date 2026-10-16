using Clarus.Application.Interfaces.Persistence;
using Clarus.Application.Interfaces.WeatherApis;
using Clarus.Application.Models;
using Clarus.Domain.DataCollection;

namespace Clarus.Application.DataCollection;

// Hämtar prognoser och sparar både rådata och strukturerade snapshots
public class CollectForecastsService
{
    private readonly IForecastApiClient _forecastApiClient;
    private readonly IRawWeatherApiResponseRepository _rawRepository;
    private readonly IForecastSnapshotMapper _forecastMapper;
    private readonly IForecastRepository _forecastRepository;

    public CollectForecastsService(
        IForecastApiClient forecastApiClient,
        IRawWeatherApiResponseRepository rawRepository,
        IForecastSnapshotMapper forecastMapper,
        IForecastRepository forecastRepository)
    {
        _forecastApiClient = forecastApiClient
            ?? throw new ArgumentNullException(nameof(forecastApiClient));

        _rawRepository = rawRepository
            ?? throw new ArgumentNullException(nameof(rawRepository));

        _forecastMapper = forecastMapper
            ?? throw new ArgumentNullException(nameof(forecastMapper));

        _forecastRepository = forecastRepository
            ?? throw new ArgumentNullException(nameof(forecastRepository));

        // Säkerställer att klienten och mappern använder samma prognoskälla
        if (!string.Equals(
            _forecastApiClient.SourceKey,
            _forecastMapper.SourceKey,
            StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Forecast client and mapper must use the same source key.",
                nameof(forecastMapper));
        }
    }

    // Hämtar och sparar en komplett prognos för angivna koordinater
    public async Task<RawWeatherApiResponse> CollectAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken = default)
    {
        var result = await _forecastApiClient.GetForecastAsync(
            latitude,
            longitude,
            cancellationToken);

        return await SaveResultAsync(result, cancellationToken);
    }

    // Sparar ett redan hämtat svar utan att göra ett nytt API-anrop
    public async Task<RawWeatherApiResponse> SaveResultAsync(
        ForecastApiResult result,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (!string.Equals(
            result.SourceKey,
            _forecastApiClient.SourceKey,
            StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Forecast result belongs to a different source.",
                nameof(result));
        }

        var rawResponse = new RawWeatherApiResponse(
            result.SourceKey,
            result.RequestedLatitude,
            result.RequestedLongitude,
            result.RequestUri,
            result.RetrievedAtUtc,
            result.RawJson,
            result.ExpiresAtUtc,
            result.LastModifiedAtUtc);

        // Sparar originalsvaret innan det bearbetas
        await _rawRepository.SaveAsync(
            rawResponse,
            cancellationToken);

        // Omvandlar samma råsvar till ett strukturerat snapshot
        var snapshot = _forecastMapper.Map(rawResponse);

        await _forecastRepository.SaveAsync(
            snapshot,
            cancellationToken);

        return rawResponse;
    }
}
