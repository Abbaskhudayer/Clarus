using System.Globalization;
using Clarus.Application.Evaluation;
using Clarus.Application.Interfaces.Persistence;
using Clarus.Application.Models;
using Clarus.Infrastructure.Persistence.MongoDb.Documents;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Clarus.Infrastructure.Persistence.MongoDb.Repositories;

public class MongoForecastAccuracyRepository : IForecastAccuracyRepository
{
    private static readonly string[] SourceKeys =
        ["smhi-snow", "met-norway", "dwd-icon"];

    private readonly IMongoCollection<ForecastAccuracyDocument> _results;
    private readonly IMongoCollection<EvaluationPublicationDocument> _publications;
    private readonly IMongoCollection<ForecastComparisonDocument> _comparisons;

    public MongoForecastAccuracyRepository(ClarusMongoDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);

        _results = database.GetCollection<ForecastAccuracyDocument>(
            ForecastAccuracyDocument.CollectionName);

        _publications = database.GetCollection<EvaluationPublicationDocument>(
            ForecastAccuracyDocument.CollectionName);

        _comparisons = database.GetCollection<ForecastComparisonDocument>(
            ForecastComparisonDocument.CollectionName);
    }

    public async Task StageAsync(
        ForecastAccuracySnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        ValidateSnapshot(snapshot);

        var filter = SnapshotFilter(
            snapshot.LocationName,
            snapshot.StationId,
            snapshot.WindowEndDate,
            snapshot.Revision);

        var existing = await _results.Find(filter)
            .FirstOrDefaultAsync(cancellationToken);

        var document = ToDocument(snapshot, existing?.Id ?? Guid.NewGuid());

        if (existing is not null)
        {
            if (!existing.ToBsonDocument().Equals(document.ToBsonDocument()))
            {
                throw new InvalidOperationException(
                    "An existing accuracy revision cannot be changed.");
            }

            return;
        }

        try
        {
            await _results.InsertOneAsync(
                document,
                cancellationToken: cancellationToken);
        }
        catch (MongoWriteException exception)
            when (exception.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            var concurrent = await _results.Find(filter)
                .FirstOrDefaultAsync(cancellationToken);

            if (concurrent is null ||
                !concurrent.ToBsonDocument().Equals(
                    ToDocument(snapshot, concurrent.Id).ToBsonDocument()))
            {
                throw;
            }
        }
    }

    public async Task<IReadOnlyList<ForecastAccuracySnapshot>> GetSnapshotsAsync(
        string locationName,
        string stationId,
        IReadOnlyDictionary<DateOnly, Guid> revisions,
        CancellationToken cancellationToken = default)
    {
        ValidateIdentity(locationName, stationId);
        ArgumentNullException.ThrowIfNull(revisions);

        if (revisions.Count == 0)
        {
            return [];
        }

        var filters = revisions.Select(pair =>
            SnapshotFilter(locationName, stationId, pair.Key, pair.Value));

        var documents = await _results
            .Find(Builders<ForecastAccuracyDocument>.Filter.Or(filters))
            .SortBy(x => x.WindowEndDate)
            .ToListAsync(cancellationToken);

        return documents.Select(ToSnapshot).ToArray();
    }

    public async Task<EvaluationPublication?> GetPublicationAsync(
        string locationName,
        string stationId,
        CancellationToken cancellationToken = default)
    {
        ValidateIdentity(locationName, stationId);

        var document = await _publications
            .Find(x => x.Id == PublicationId(locationName, stationId, true))
            .FirstOrDefaultAsync(cancellationToken);

        document ??= await _publications
            .Find(x => x.Id == PublicationId(locationName, stationId, false))
            .FirstOrDefaultAsync(cancellationToken);

        return document is null ? null : ToPublication(document);
    }

    public async Task<bool> PublishAsync(
        EvaluationPublication publication,
        Guid? expectedRevision,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(publication);
        ValidateIdentity(publication.LocationName, publication.StationId);

        if (publication.Revision == Guid.Empty ||
            publication.Revision == expectedRevision ||
            string.IsNullOrWhiteSpace(publication.MethodVersion) ||
            (publication.AccuracyRevisions.Count == 0 &&
             publication.ComparisonRevisions.Count == 0 &&
             publication.ContextRevisions.Count == 0))
        {
            throw new ArgumentException(
                "A new publication revision is required.",
                nameof(publication));
        }

        if (publication.MethodVersion == ForecastEvaluationService.MethodVersion)
        {
            var expected = new[] { "ranking", "history-7", "history-14",
                "history-21", "history-30" };
            var contextDates = publication.ContextRevisions.Keys
                .Select(key => key.Split(':', 2))
                .ToArray();
            if (contextDates.Length != expected.Length ||
                contextDates.Any(parts => parts.Length != 2) ||
                !expected.All(context => contextDates.Any(parts =>
                    parts[0] == context)) ||
                contextDates.Select(parts => parts[1]).Distinct().Count() != 1 ||
                (publication.PreviousContextRevisions.Count != 0 &&
                 publication.PreviousContextRevisions.Count != expected.Length))
            {
                throw new ArgumentException(
                    "A complete context publication is required.",
                    nameof(publication));
            }
        }

        var current = await GetPublicationAsync(
            publication.LocationName,
            publication.StationId,
            cancellationToken);

        if (current?.Revision != expectedRevision)
        {
            return false;
        }

        if (publication.MethodVersion == ForecastEvaluationService.MethodVersion &&
            (current?.MethodVersion == publication.MethodVersion
                ? publication.PreviousContextRevisions.Count !=
                    current.ContextRevisions.Count ||
                  current.ContextRevisions.Any(pair =>
                      !publication.PreviousContextRevisions.TryGetValue(
                          pair.Key, out var revision) || revision != pair.Value)
                : publication.PreviousContextRevisions.Count != 0))
        {
            throw new ArgumentException(
                "The previous context revision must match the current publication.",
                nameof(publication));
        }

        foreach (var pair in current?.MethodVersion == publication.MethodVersion
            ? current.AccuracyRevisions
            : new Dictionary<DateOnly, Guid>())
        {
            if (!publication.AccuracyRevisions.ContainsKey(pair.Key))
            {
                throw new ArgumentException(
                    "Published accuracy dates cannot be removed.",
                    nameof(publication));
            }
        }

        foreach (var pair in current?.MethodVersion == publication.MethodVersion
            ? current.ComparisonRevisions
            : new Dictionary<DateOnly, Guid>())
        {
            if (!publication.ComparisonRevisions.ContainsKey(pair.Key))
            {
                throw new ArgumentException(
                    "Published comparison dates cannot be removed.",
                    nameof(publication));
            }
        }

        foreach (var pair in publication.AccuracyRevisions)
        {
            if (pair.Value == Guid.Empty)
            {
                throw new ArgumentException("An accuracy revision is empty.", nameof(publication));
            }

            if (current?.AccuracyRevisions.TryGetValue(pair.Key, out var oldRevision) == true &&
                oldRevision == pair.Value &&
                current.MethodVersion == publication.MethodVersion)
            {
                continue;
            }

            var count = await _results.CountDocumentsAsync(
                Builders<ForecastAccuracyDocument>.Filter.And(
                    SnapshotFilter(
                    publication.LocationName,
                    publication.StationId,
                    pair.Key,
                    pair.Value),
                    Builders<ForecastAccuracyDocument>.Filter.Eq(
                        x => x.MethodVersion, publication.MethodVersion),
                    Builders<ForecastAccuracyDocument>.Filter.Eq(
                        x => x.RetiredAtUtc, null)),
                cancellationToken: cancellationToken);

            if (count != 1)
            {
                throw new InvalidOperationException(
                    "The accuracy revision is not completely staged.");
            }
        }

        foreach (var pair in publication.ContextRevisions)
        {
            var separator = pair.Key.LastIndexOf(':');
            if (separator <= 0 ||
                !DateOnly.TryParseExact(pair.Key.AsSpan(separator + 1),
                    "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date) ||
                pair.Value == Guid.Empty)
            {
                throw new ArgumentException("The context key is invalid.", nameof(publication));
            }

            var context = pair.Key[..separator];
            var count = await _results.CountDocumentsAsync(
                Builders<ForecastAccuracyDocument>.Filter.And(
                    SnapshotFilter(publication.LocationName,
                        publication.StationId, date, pair.Value),
                    Builders<ForecastAccuracyDocument>.Filter.Eq(
                        x => x.Context, context),
                    Builders<ForecastAccuracyDocument>.Filter.Eq(
                        x => x.MethodVersion, publication.MethodVersion),
                    Builders<ForecastAccuracyDocument>.Filter.Eq(
                        x => x.RetiredAtUtc, null)),
                cancellationToken: cancellationToken);
            if (count != 1)
            {
                throw new InvalidOperationException(
                    "The context revision is not completely staged.");
            }
        }

        foreach (var pair in publication.ComparisonRevisions)
        {
            if (pair.Value == Guid.Empty)
            {
                throw new ArgumentException("A comparison revision is empty.", nameof(publication));
            }

            if (current?.ComparisonRevisions.TryGetValue(pair.Key, out var oldRevision) == true &&
                oldRevision == pair.Value &&
                current.MethodVersion == publication.MethodVersion)
            {
                continue;
            }

            for (var horizon = 1; horizon <= 7; horizon++)
            {
                var count = await _comparisons.CountDocumentsAsync(
                    Builders<ForecastComparisonDocument>.Filter.And(
                        Builders<ForecastComparisonDocument>.Filter.Eq(
                            x => x.LocationName, publication.LocationName),
                        Builders<ForecastComparisonDocument>.Filter.Eq(
                            x => x.StationId, publication.StationId),
                        Builders<ForecastComparisonDocument>.Filter.Eq(
                            x => x.WeatherDate, FormatDate(pair.Key)),
                        Builders<ForecastComparisonDocument>.Filter.Eq(
                            x => x.ForecastHorizonDays, horizon),
                        Builders<ForecastComparisonDocument>.Filter.Eq(
                            x => x.Revision, pair.Value),
                        Builders<ForecastComparisonDocument>.Filter.Eq(
                            x => x.MethodVersion, publication.MethodVersion),
                        Builders<ForecastComparisonDocument>.Filter.Eq(
                            x => x.RetiredAtUtc, null)),
                    cancellationToken: cancellationToken);

                if (count != 1)
                {
                    throw new InvalidOperationException(
                        "The comparison revision is not completely staged.");
                }
            }
        }

        var document = ToDocument(publication);

        var target = await _publications
            .Find(x => x.Id == document.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (target is null)
        {
            try
            {
                await _publications.InsertOneAsync(
                    document,
                    cancellationToken: cancellationToken);
                return true;
            }
            catch (MongoWriteException exception)
                when (exception.WriteError.Category == ServerErrorCategory.DuplicateKey)
            {
                return false;
            }
        }

        var result = await _publications.ReplaceOneAsync(
            x => x.Id == document.Id && x.Revision == expectedRevision,
            document,
            cancellationToken: cancellationToken);

        return result.MatchedCount == 1;
    }

    public async Task CleanupAsync(
        EvaluationPublication publication,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        var latest = await GetPublicationAsync(
            publication.LocationName, publication.StationId, cancellationToken);
        if (latest?.Revision != publication.Revision ||
            latest.MethodVersion != ForecastEvaluationService.MethodVersion)
        {
            return;
        }

        // Tio dygn räknas från första rensningen efter att revisionen ersatts.
        var cutoffUtc = nowUtc.AddDays(-10).UtcDateTime;
        var protectedRevisions = publication.ContextRevisions.Values
            .Concat(publication.PreviousContextRevisions.Values)
            .Distinct().ToArray();
        var obsoleteAccuracy = Builders<ForecastAccuracyDocument>.Filter.And(
            Builders<ForecastAccuracyDocument>.Filter.Eq(
                x => x.DocumentType, ForecastAccuracyDocument.ResultType),
            Builders<ForecastAccuracyDocument>.Filter.Eq(
                x => x.LocationName, publication.LocationName),
            Builders<ForecastAccuracyDocument>.Filter.Eq(
                x => x.StationId, publication.StationId),
            Builders<ForecastAccuracyDocument>.Filter.Eq(
                x => x.MethodVersion, ForecastEvaluationService.MethodVersion),
            Builders<ForecastAccuracyDocument>.Filter.Nin(
                x => x.Revision, protectedRevisions));
        await _results.UpdateManyAsync(
            Builders<ForecastAccuracyDocument>.Filter.And(
                obsoleteAccuracy,
                Builders<ForecastAccuracyDocument>.Filter.Eq(
                    x => x.RetiredAtUtc, null)),
            Builders<ForecastAccuracyDocument>.Update.Set(
                x => x.RetiredAtUtc, nowUtc.UtcDateTime),
            cancellationToken: cancellationToken);
        await _results.DeleteManyAsync(
            Builders<ForecastAccuracyDocument>.Filter.And(
                obsoleteAccuracy,
                Builders<ForecastAccuracyDocument>.Filter.Lt(
                    x => x.RetiredAtUtc, cutoffUtc)),
            cancellationToken);

        var comparisonCandidates = await _comparisons.Find(
            Builders<ForecastComparisonDocument>.Filter.And(
                Builders<ForecastComparisonDocument>.Filter.Eq(
                    x => x.LocationName, publication.LocationName),
                Builders<ForecastComparisonDocument>.Filter.Eq(
                    x => x.StationId, publication.StationId),
                Builders<ForecastComparisonDocument>.Filter.Eq(
                    x => x.MethodVersion,
                    ForecastEvaluationService.MethodVersion)))
            .Project(x => new
            {
                x.Id, x.WeatherDate, x.Revision, x.RetiredAtUtc
            })
            .ToListAsync(cancellationToken);
        var obsolete = comparisonCandidates
            .Where(item => !DateOnly.TryParseExact(item.WeatherDate,
                "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date) ||
                !publication.ComparisonRevisions.TryGetValue(
                    date, out var revision) ||
                revision != item.Revision)
            .ToArray();
        var unretiredIds = obsolete
            .Where(item => !item.RetiredAtUtc.HasValue)
            .Select(item => item.Id).ToArray();
        if (unretiredIds.Length > 0)
        {
            await _comparisons.UpdateManyAsync(
                Builders<ForecastComparisonDocument>.Filter.In(
                    x => x.Id, unretiredIds) &
                Builders<ForecastComparisonDocument>.Filter.Eq(
                    x => x.RetiredAtUtc, null),
                Builders<ForecastComparisonDocument>.Update.Set(
                    x => x.RetiredAtUtc, nowUtc.UtcDateTime),
                cancellationToken: cancellationToken);
        }
        var expiredIds = obsolete
            .Where(item => item.RetiredAtUtc < cutoffUtc)
            .Select(item => item.Id).ToArray();
        if (expiredIds.Length > 0)
        {
            await _comparisons.DeleteManyAsync(
                Builders<ForecastComparisonDocument>.Filter.In(
                    x => x.Id, expiredIds) &
                Builders<ForecastComparisonDocument>.Filter.Lt(
                    x => x.RetiredAtUtc, cutoffUtc),
                cancellationToken);
        }
    }

    private static void ValidateSnapshot(ForecastAccuracySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ValidateIdentity(snapshot.LocationName, snapshot.StationId);
        ArgumentNullException.ThrowIfNull(snapshot.Results);

        var days = 0;
        var history = snapshot.Context.StartsWith(
            "history-", StringComparison.Ordinal) &&
            int.TryParse(snapshot.Context.AsSpan("history-".Length), out days) &&
            days is 7 or 14 or 21 or 30;
        var expectedCount = history ? days * 21 :
            snapshot.Context is "ranking" or "legacy" ? 21 : -1;

        if (snapshot.WindowEndDate == default ||
            snapshot.Revision == Guid.Empty ||
            string.IsNullOrWhiteSpace(snapshot.MethodVersion) ||
            snapshot.CalculatedAtUtc.Offset != TimeSpan.Zero ||
            snapshot.Results.Count != expectedCount)
        {
            throw new ArgumentException("The accuracy snapshot is incomplete.", nameof(snapshot));
        }

        foreach (var result in snapshot.Results)
        {
            if (result is null ||
                result.LocationName != snapshot.LocationName ||
                result.StationId != snapshot.StationId ||
                result.FirstObservationDate != result.LastObservationDate.AddDays(-29) ||
                result.LastObservationDate > snapshot.WindowEndDate ||
                (history && result.LastObservationDate <
                    snapshot.WindowEndDate.AddDays(-(days - 1))) ||
                (snapshot.Context == "ranking" &&
                 result.LastObservationDate != snapshot.WindowEndDate) ||
                (snapshot.Context == "legacy" &&
                 result.LastObservationDate != snapshot.WindowEndDate) ||
                result.ForecastHorizonDays is < 1 or > 7 ||
                !SourceKeys.Contains(result.SourceKey) ||
                result.Temperature is null ||
                result.Wind is null ||
                result.Precipitation is null)
            {
                throw new ArgumentException("The accuracy snapshot is inconsistent.", nameof(snapshot));
            }
        }

        if (snapshot.Results
            .Select(x => (x.LastObservationDate, x.SourceKey, x.ForecastHorizonDays))
            .Distinct()
            .Count() != snapshot.Results.Count)
        {
            throw new ArgumentException("The accuracy snapshot contains duplicate results.", nameof(snapshot));
        }
    }

    private static void ValidateIdentity(string locationName, string stationId)
    {
        if (string.IsNullOrWhiteSpace(locationName) ||
            string.IsNullOrWhiteSpace(stationId))
        {
            throw new ArgumentException("Location and station are required.");
        }
    }

    private static FilterDefinition<ForecastAccuracyDocument> SnapshotFilter(
        string locationName, string stationId, DateOnly date, Guid revision) =>
        Builders<ForecastAccuracyDocument>.Filter.And(
            Builders<ForecastAccuracyDocument>.Filter.Eq(x => x.DocumentType,
                ForecastAccuracyDocument.ResultType),
            Builders<ForecastAccuracyDocument>.Filter.Eq(x => x.LocationName, locationName),
            Builders<ForecastAccuracyDocument>.Filter.Eq(x => x.StationId, stationId),
            Builders<ForecastAccuracyDocument>.Filter.Eq(x => x.WindowEndDate, FormatDate(date)),
            Builders<ForecastAccuracyDocument>.Filter.Eq(x => x.Revision, revision));

    private static ForecastAccuracyDocument ToDocument(
        ForecastAccuracySnapshot snapshot, Guid id) => new()
    {
        Id = id,
        LocationName = snapshot.LocationName,
        StationId = snapshot.StationId,
        WindowEndDate = FormatDate(snapshot.WindowEndDate),
        Context = snapshot.Context == "legacy" ? null : snapshot.Context,
        Revision = snapshot.Revision,
        MethodVersion = snapshot.MethodVersion,
        CalculatedAtUtc = snapshot.CalculatedAtUtc.UtcDateTime,
        Results = snapshot.Results.Select(result => new ForecastAccuracyEntryDocument
        {
            WindowEndDate = snapshot.Context == "legacy"
                ? null : FormatDate(result.LastObservationDate),
            SourceKey = result.SourceKey,
            ForecastHorizonDays = result.ForecastHorizonDays,
            Temperature = result.Temperature,
            Wind = result.Wind,
            Precipitation = result.Precipitation,
            TotalScore = result.TotalScore,
            TotalScoreUnavailableReason = result.TotalScoreUnavailableReason
        }).ToList()
    };

    private static ForecastAccuracySnapshot ToSnapshot(
        ForecastAccuracyDocument document)
    {
        var date = DateOnly.ParseExact(
            document.WindowEndDate, "yyyy-MM-dd", CultureInfo.InvariantCulture);

        return new ForecastAccuracySnapshot(
            document.LocationName,
            document.StationId,
            date,
            document.Revision,
            document.MethodVersion,
            new DateTimeOffset(DateTime.SpecifyKind(
                document.CalculatedAtUtc, DateTimeKind.Utc)),
            document.Results.Select(result =>
            {
                var resultDate = string.IsNullOrEmpty(result.WindowEndDate)
                    ? date
                    : DateOnly.ParseExact(result.WindowEndDate,
                        "yyyy-MM-dd", CultureInfo.InvariantCulture);
                return new ForecastAccuracyResult
                {
                    SourceKey = result.SourceKey,
                    LocationName = document.LocationName,
                    StationId = document.StationId,
                    ForecastHorizonDays = result.ForecastHorizonDays,
                    FirstObservationDate = resultDate.AddDays(-29),
                    LastObservationDate = resultDate,
                    Temperature = result.Temperature,
                    Wind = result.Wind,
                    Precipitation = result.Precipitation,
                    TotalScore = result.TotalScore,
                    TotalScoreUnavailableReason = result.TotalScoreUnavailableReason
                };
            }).ToArray()) { Context = document.Context ?? "legacy" };
    }

    private static EvaluationPublication ToPublication(
        EvaluationPublicationDocument document) => new(
            document.LocationName,
            document.StationId,
            document.Revision,
            document.MethodVersion,
            document.AccuracyRevisions.ToDictionary(
                pair => DateOnly.ParseExact(pair.Key, "yyyy-MM-dd", CultureInfo.InvariantCulture),
                pair => Guid.Parse(pair.Value)),
            document.ComparisonRevisions.ToDictionary(
                pair => DateOnly.ParseExact(pair.Key, "yyyy-MM-dd", CultureInfo.InvariantCulture),
                pair => Guid.Parse(pair.Value)))
        {
            ContextRevisions = document.ContextRevisions?.ToDictionary(
                pair => pair.Key, pair => Guid.Parse(pair.Value))
                ?? new Dictionary<string, Guid>(),
            PreviousContextRevisions = document.PreviousContextRevisions?.ToDictionary(
                pair => pair.Key, pair => Guid.Parse(pair.Value))
                ?? new Dictionary<string, Guid>()
        };

    private static EvaluationPublicationDocument ToDocument(
        EvaluationPublication publication) => new()
    {
        Id = PublicationId(publication.LocationName, publication.StationId,
            publication.MethodVersion == ForecastEvaluationService.MethodVersion),
        LocationName = publication.LocationName,
        StationId = publication.StationId,
        Revision = publication.Revision,
        MethodVersion = publication.MethodVersion,
        AccuracyRevisions = publication.AccuracyRevisions.ToDictionary(
            pair => FormatDate(pair.Key),
            pair => pair.Value.ToString("D")),
        ComparisonRevisions = publication.ComparisonRevisions.ToDictionary(
            pair => FormatDate(pair.Key),
            pair => pair.Value.ToString("D")),
        ContextRevisions = publication.MethodVersion ==
            ForecastEvaluationService.MethodVersion
            ? publication.ContextRevisions.ToDictionary(
                pair => pair.Key, pair => pair.Value.ToString("D"))
            : null,
        PreviousContextRevisions = publication.MethodVersion ==
            ForecastEvaluationService.MethodVersion
            ? publication.PreviousContextRevisions.ToDictionary(
                pair => pair.Key, pair => pair.Value.ToString("D"))
            : null
    };

    private static string PublicationId(
        string locationName, string stationId, bool currentVersion) =>
        currentVersion
            ? $"publication-v2:{locationName.Length}:{locationName}:{stationId}"
            : $"publication:{locationName.Length}:{locationName}:{stationId}";

    private static string FormatDate(DateOnly date) =>
        date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
