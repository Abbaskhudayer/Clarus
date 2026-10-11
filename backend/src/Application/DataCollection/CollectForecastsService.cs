
using Clarus.Application.Interfaces.Persistence;
using Clarus.Application.Interfaces.WeatherApis;
using Clarus.Domain.DataCollection;

namespace Clarus.Application.DataCollection;

// Hämtar och sparar råa prognossvar utan att ändra originaldatan
public class CollectForecastsService
{
    private readonly IForecastApiClient _forecastApiClient;
    private readonly IRawWeatherApiResponseRepository _rawRepository;

    public CollectForecastsService(
        IForecastApiClient forecastApiClient,
        IRawWeatherApiResponseRepository rawRepository)
    {
        _forecastApiClient = forecastApiClient
            ?? throw new ArgumentNullException(nameof(forecastApiClient));

        _rawRepository = rawRepository
            ?? throw new ArgumentNullException(nameof(rawRepository));
    }

    // Hämtar en prognos och sparar API-svaret som en ny historikpost
    public async Task<RawWeatherApiResponse> CollectAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken = default)
    {
        var result = await _forecastApiClient.GetForecastAsync(
            latitude,
            longitude,
            cancellationToken);

        // Bevarar källans JSON och ursprungliga hämtningstidpunkt
        var rawResponse = new RawWeatherApiResponse(
            result.SourceKey,
            result.RequestedLatitude,
            result.RequestedLongitude,
            result.RequestUri,
            result.RetrievedAtUtc,
            result.RawJson);

        await _rawRepository.SaveAsync(
            rawResponse,
            cancellationToken);

        return rawResponse;
    }
}
