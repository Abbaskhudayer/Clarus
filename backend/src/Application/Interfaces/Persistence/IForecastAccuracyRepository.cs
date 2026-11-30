using Clarus.Application.Models;

namespace Clarus.Application.Interfaces.Persistence;

public interface IForecastAccuracyRepository
{
    Task StageAsync(
        ForecastAccuracySnapshot snapshot,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ForecastAccuracySnapshot>> GetSnapshotsAsync(
        string locationName,
        string stationId,
        IReadOnlyDictionary<DateOnly, Guid> revisions,
        CancellationToken cancellationToken = default);

    Task<EvaluationPublication?> GetPublicationAsync(
        string locationName,
        string stationId,
        CancellationToken cancellationToken = default);

    Task<bool> PublishAsync(
        EvaluationPublication publication,
        Guid? expectedRevision,
        CancellationToken cancellationToken = default);

    Task CleanupAsync(
        EvaluationPublication publication,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default);
}
