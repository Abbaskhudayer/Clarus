using Clarus.Application.Models;

// Gemensamt kontrakt för alla prognoskällor vid hämtning av väderdata
public interface IForecastApiClient
{
    string SourceKey { get; }

    Task<ForecastApiResult> GetForecastAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken = default);
}