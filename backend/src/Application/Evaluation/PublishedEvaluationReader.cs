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
        var key = $"ranking:{date:yyyy-MM-dd}";
        if (publication is null ||
            publication.MethodVersion != ForecastEvaluationService.MethodVersion ||
            !publication.ContextRevisions.TryGetValue(key, out var revision))
        {
            return null;
        }

        var snapshots = await _accuracy.GetSnapshotsAsync(location, station,
            new Dictionary<DateOnly, Guid> { [date] = revision }, cancellationToken);
        if (snapshots.Count != 1 || snapshots[0].Context != "ranking" ||
            snapshots[0].WindowEndDate != date ||
            snapshots[0].Revision != revision ||
            snapshots[0].MethodVersion != publication.MethodVersion ||
            snapshots[0].Results.Count != 21 ||
            snapshots[0].Results.Any(result =>
                result.LastObservationDate != date))
        {
            throw new InvalidOperationException("Published accuracy snapshot is missing or inconsistent.");
        }

        return snapshots[0];
    }

    public async Task<ForecastAccuracySnapshot?> GetHistoryAsync(
        string location, string station, int days, DateOnly lastDate,
        CancellationToken cancellationToken)
    {
        if (days is not (7 or 14 or 21 or 30))
        {
            throw new ArgumentOutOfRangeException(nameof(days));
        }

        var publication = await _accuracy.GetPublicationAsync(
            location, station, cancellationToken);
        var context = $"history-{days}";
        var key = $"{context}:{lastDate:yyyy-MM-dd}";
        if (publication is null ||
            publication.MethodVersion != ForecastEvaluationService.MethodVersion ||
            !publication.ContextRevisions.TryGetValue(key, out var revision))
        {
            return null;
        }

        var snapshots = await _accuracy.GetSnapshotsAsync(location, station,
            new Dictionary<DateOnly, Guid> { [lastDate] = revision },
            cancellationToken);
        if (snapshots.Count != 1 || snapshots[0].Context != context ||
            snapshots[0].WindowEndDate != lastDate ||
            snapshots[0].Revision != revision ||
            snapshots[0].MethodVersion != publication.MethodVersion ||
            snapshots[0].Results.Count != days * 21 ||
            snapshots[0].Results.Any(result =>
                result.LastObservationDate < lastDate.AddDays(-(days - 1)) ||
                result.LastObservationDate > lastDate) ||
            snapshots[0].Results.GroupBy(result =>
                (result.LastObservationDate, result.ForecastHorizonDays,
                    result.SourceKey)).Count() != days * 21)
        {
            throw new InvalidOperationException(
                "Published history context is missing or inconsistent.");
        }

        return snapshots[0];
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
