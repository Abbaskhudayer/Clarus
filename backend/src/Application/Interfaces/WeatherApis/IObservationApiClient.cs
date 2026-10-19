using Clarus.Domain.DataCollection;

namespace Clarus.Application.Interfaces.WeatherApis;

// Definierar hämtning av observationer från en väderkälla
public interface IObservationApiClient
{
    string SourceKey { get; }

    Task<RawWeatherApiResponse> GetObservationsAsync(
        string stationId,
        int parameterId,
        double latitude,
        double longitude,
        CancellationToken cancellationToken = default);
}
