using Clarus.Domain.DataCollection;

namespace Clarus.Application.Interfaces.Persistence;

// Definierar hur råa väder-API-svar kan sparas och hämtas utan koppling till en specifik databas
public interface IRawWeatherApiResponseRepository
{
    // Sparar en ny rådatapost utan att skriva över tidigare historik
    Task SaveAsync(
        RawWeatherApiResponse response,
        CancellationToken cancellationToken = default);

    // Hämtar en specifik rådatapost via dess unika id
    Task<RawWeatherApiResponse?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    // Hämtar det senast sparade råsvaret för en källa och plats
    Task<RawWeatherApiResponse?> GetLatestAsync(
        string sourceKey,
        double requestedLatitude,
        double requestedLongitude,
        CancellationToken cancellationToken = default);

    // Hämtar råhistorik för en källa och plats inom ett angivet tidsintervall
    Task<IReadOnlyList<RawWeatherApiResponse>> GetHistoryAsync(
        string sourceKey,
        double requestedLatitude,
        double requestedLongitude,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        CancellationToken cancellationToken = default);

    // Uppdaterar giltighetstiden när API:et bekräftar oförändrad data
    Task UpdateExpiresAtUtcAsync(
        Guid id,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken = default);
}
