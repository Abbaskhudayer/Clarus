using Clarus.Domain.Forecasts;

namespace Clarus.Application.Interfaces.Persistence;

// Definierar hur kompletta prognossnapshots sparas och hämtas
public interface IForecastRepository
{
    // Sparar ett nytt snapshot utan att skriva över historik
    Task SaveAsync(
        ForecastSnapshot snapshot,
        CancellationToken cancellationToken = default);

    // Hämtar ett snapshot via dess unika id
    Task<ForecastSnapshot?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    // Hämtar snapshotet som skapats från ett specifikt råsvar
    Task<ForecastSnapshot?> GetByRawResponseIdAsync(
        Guid rawWeatherApiResponseId,
        CancellationToken cancellationToken = default);

    // Hämtar den senast insamlade prognosen för en källa och plats
    Task<ForecastSnapshot?> GetLatestAsync(
        string sourceKey,
        double requestedLatitude,
        double requestedLongitude,
        CancellationToken cancellationToken = default);

    // Hämtar sparade prognoser inom ett visst tidsintervall
    Task<IReadOnlyList<ForecastSnapshot>> GetHistoryAsync(
        string sourceKey,
        double requestedLatitude,
        double requestedLongitude,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        CancellationToken cancellationToken = default);
}
