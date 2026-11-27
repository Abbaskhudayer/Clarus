using Clarus.Application.Interfaces.Persistence;
using Clarus.Application.Models;

namespace Clarus.Application.Evaluation;

// Läser enbart revisioner som pekas ut av den publicerade markören
public class PublishedEvaluationReader
{
    private readonly IForecastAccuracyRepository _accuracy;
    private readonly IForecastComparisonRepository _comparisons;
    private readonly TimeProvider _timeProvider;
    private readonly TimeZoneInfo _timeZone;

    public PublishedEvaluationReader(
        IForecastAccuracyRepository accuracy,
        IForecastComparisonRepository comparisons,
        TimeProvider timeProvider,
        TimeZoneInfo timeZone)
    {
        _accuracy = accuracy;
        _comparisons = comparisons;
        _timeProvider = timeProvider;
        _timeZone = timeZone;
    }

    public DateOnly LastCompletedDate => DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTime(_timeProvider.GetUtcNow(), _timeZone).DateTime)
        .AddDays(-1);

    public async Task<ForecastAccuracySnapshot?> GetAccuracyAsync(
        string location, string station, DateOnly date,
        CancellationToken cancellationToken)
    {
        var publication = await _accuracy.GetPublicationAsync(
            location, station, cancellationToken);
        if (publication is null ||
            publication.MethodVersion != ForecastEvaluationService.MethodVersion ||
            !publication.AccuracyRevisions.TryGetValue(date, out var revision))
        {
            return null;
        }

        var snapshots = await _accuracy.GetSnapshotsAsync(location, station,
            new Dictionary<DateOnly, Guid> { [date] = revision }, cancellationToken);
        if (snapshots.Count != 1 ||
            snapshots[0].WindowEndDate != date ||
            snapshots[0].Revision != revision ||
            snapshots[0].MethodVersion != publication.MethodVersion)
        {
            throw new InvalidOperationException("Published accuracy snapshot is missing or inconsistent.");
        }

        return snapshots[0];
    }

    public async Task<IReadOnlyList<ForecastAccuracySnapshot>?> GetAccuracyRangeAsync(
        string location, string station, DateOnly firstDate, DateOnly lastDate,
        CancellationToken cancellationToken)
    {
        var publication = await _accuracy.GetPublicationAsync(
            location, station, cancellationToken);
        if (publication is null ||
            publication.MethodVersion != ForecastEvaluationService.MethodVersion)
        {
            return null;
        }

        var revisions = new Dictionary<DateOnly, Guid>();
        for (var date = firstDate; date <= lastDate; date = date.AddDays(1))
        {
            if (!publication.AccuracyRevisions.TryGetValue(date, out var revision))
            {
                return null;
            }

            revisions.Add(date, revision);
        }

        var snapshots = await _accuracy.GetSnapshotsAsync(
            location, station, revisions, cancellationToken);
        if (snapshots.Count != revisions.Count || snapshots.Any(snapshot =>
            !revisions.TryGetValue(snapshot.WindowEndDate, out var revision) ||
            revision != snapshot.Revision ||
            snapshot.MethodVersion != publication.MethodVersion))
        {
            throw new InvalidOperationException("Published accuracy history is missing or inconsistent.");
        }

        return snapshots.OrderBy(snapshot => snapshot.WindowEndDate).ToArray();
    }

    public async Task<ForecastComparisonSnapshot?> GetComparisonAsync(
        string location, string station, DateOnly date, int horizonDays,
        CancellationToken cancellationToken)
    {
        var publication = await _accuracy.GetPublicationAsync(
            location, station, cancellationToken);
        if (publication is null ||
            publication.MethodVersion != ForecastEvaluationService.MethodVersion ||
            !publication.ComparisonRevisions.TryGetValue(date, out var revision))
        {
            return null;
        }

        var snapshot = await _comparisons.GetSnapshotAsync(
            location, station, date, horizonDays, revision, cancellationToken);
        if (snapshot is null || snapshot.WeatherDate != date ||
            snapshot.ForecastHorizonDays != horizonDays ||
            snapshot.Revision != revision ||
            snapshot.MethodVersion != publication.MethodVersion)
        {
            throw new InvalidOperationException("Published comparison snapshot is missing or inconsistent.");
        }

        return snapshot;
    }
}
