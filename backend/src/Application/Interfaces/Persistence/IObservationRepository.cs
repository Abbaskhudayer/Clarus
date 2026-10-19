using Clarus.Domain.Observations;

namespace Clarus.Application.Interfaces.Persistence;

// Definierar lagring och hämtning av observationer
public interface IObservationRepository
{
    // Sparar nya värden och uppdaterar redan kända mättidpunkter
    Task UpsertAsync(
        IReadOnlyList<WeatherObservation> observations,
        CancellationToken cancellationToken = default);

    // Hämtar observationshistorik för en station och parameter
    Task<IReadOnlyList<WeatherObservation>> GetHistoryAsync(
        string stationId,
        int parameterId,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        CancellationToken cancellationToken = default);
}
