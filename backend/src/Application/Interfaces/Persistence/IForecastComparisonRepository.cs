using Clarus.Application.Models;

namespace Clarus.Application.Interfaces.Persistence;

public interface IForecastComparisonRepository
{
    Task StageAsync(
        ForecastComparisonSnapshot snapshot,
        CancellationToken cancellationToken = default);

    Task<ForecastComparisonSnapshot?> GetSnapshotAsync(
        string locationName,
        string stationId,
        DateOnly weatherDate,
        int forecastHorizonDays,
        Guid revision,
        CancellationToken cancellationToken = default);
}
