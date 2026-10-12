
using Clarus.Domain.DataCollection;
using Clarus.Domain.Forecasts;

namespace Clarus.Application.Interfaces.WeatherApis;

// Definierar omvandling från ett råsvar till en gemensam prognosmodell
public interface IForecastSnapshotMapper
{
    string SourceKey { get; }

    ForecastSnapshot Map(RawWeatherApiResponse rawResponse);
}
