using Clarus.Domain.DataCollection;
using Clarus.Domain.Observations;

namespace Clarus.Application.Interfaces.WeatherApis;

// Omvandlar ett råsvar till strukturerade observationer
public interface IObservationMapper
{
    string SourceKey { get; }

    IReadOnlyList<WeatherObservation> Map(
        RawWeatherApiResponse rawResponse,
        string locationName,
        string stationId,
        int parameterId);
}
