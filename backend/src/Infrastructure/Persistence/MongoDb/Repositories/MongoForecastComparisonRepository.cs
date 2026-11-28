using System.Globalization;
using Clarus.Application.Interfaces.Persistence;
using Clarus.Application.Models;
using Clarus.Infrastructure.Persistence.MongoDb.Documents;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Clarus.Infrastructure.Persistence.MongoDb.Repositories;

public class MongoForecastComparisonRepository : IForecastComparisonRepository
{
    private static readonly string[] SourceKeys =
        ["smhi-snow", "met-norway", "dwd-icon"];

    private static readonly TimeZoneInfo SwedishTimeZone =
        TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");

    private readonly IMongoCollection<ForecastComparisonDocument> _collection;

    public MongoForecastComparisonRepository(ClarusMongoDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _collection = database.GetCollection<ForecastComparisonDocument>(
            ForecastComparisonDocument.CollectionName);
    }

    public async Task StageAsync(
        ForecastComparisonSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        ValidateSnapshot(snapshot);

        var filter = SnapshotFilter(
            snapshot.LocationName,
            snapshot.StationId,
            snapshot.WeatherDate,
            snapshot.ForecastHorizonDays,
            snapshot.Revision);

        var existing = await _collection.Find(filter)
            .FirstOrDefaultAsync(cancellationToken);

        var document = ToDocument(snapshot, existing?.Id ?? Guid.NewGuid());

        if (existing is not null)
        {
            if (!existing.ToBsonDocument().Equals(document.ToBsonDocument()))
            {
                throw new InvalidOperationException(
                    "An existing comparison revision cannot be changed.");
            }

            return;
        }

        try
        {
            await _collection.InsertOneAsync(
                document,
                cancellationToken: cancellationToken);
        }
        catch (MongoWriteException exception)
            when (exception.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            var concurrent = await _collection.Find(filter)
                .FirstOrDefaultAsync(cancellationToken);

            if (concurrent is null ||
                !concurrent.ToBsonDocument().Equals(
                    ToDocument(snapshot, concurrent.Id).ToBsonDocument()))
            {
                throw;
            }
        }
    }

    public async Task<ForecastComparisonSnapshot?> GetSnapshotAsync(
        string locationName,
        string stationId,
        DateOnly weatherDate,
        int forecastHorizonDays,
        Guid revision,
        CancellationToken cancellationToken = default)
    {
        ValidateIdentity(locationName, stationId);

        if (weatherDate == default ||
            forecastHorizonDays is < 1 or > 7 ||
            revision == Guid.Empty)
        {
            throw new ArgumentException("A valid comparison key is required.");
        }

        var document = await _collection
            .Find(SnapshotFilter(
                locationName, stationId, weatherDate,
                forecastHorizonDays, revision))
            .FirstOrDefaultAsync(cancellationToken);

        return document is null ? null : ToSnapshot(document);
    }

    private static void ValidateSnapshot(ForecastComparisonSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ValidateIdentity(snapshot.LocationName, snapshot.StationId);
        ArgumentNullException.ThrowIfNull(snapshot.Matches);

        if (snapshot.WeatherDate == default ||
            snapshot.ForecastHorizonDays is < 1 or > 7 ||
            snapshot.Revision == Guid.Empty ||
            string.IsNullOrWhiteSpace(snapshot.MethodVersion) ||
            snapshot.CalculatedAtUtc.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("The comparison snapshot is incomplete.", nameof(snapshot));
        }

        foreach (var match in snapshot.Matches)
        {
            if (match is null ||
                match.LocationName != snapshot.LocationName ||
                match.StationId != snapshot.StationId ||
                match.ForecastHorizonDays != snapshot.ForecastHorizonDays ||
                !SourceKeys.Contains(match.SourceKey) ||
                match.ParameterId is not (1 or 4 or 7) ||
                match.ForecastSnapshotId == Guid.Empty ||
                match.ObservationIds.Count == 0 ||
                !double.IsFinite(match.ForecastValue) ||
                !double.IsFinite(match.ObservedValue) ||
                (match.ParameterId == 7 &&
                 (!match.IntervalStartUtc.HasValue ||
                  match.ForecastValue < 0 ||
                  match.ObservedValue < 0)) ||
                (match.ParameterId != 7 &&
                 (match.IntervalStartUtc.HasValue ||
                  match.ObservationIds.Count != 1)))
            {
                throw new ArgumentException("The comparison snapshot is inconsistent.", nameof(snapshot));
            }

            var start = match.IntervalStartUtc ?? match.ObservedAtUtc;
            if (match.ForecastRetrievedAtUtc >= start)
            {
                throw new ArgumentException("The forecast must precede its comparison.", nameof(snapshot));
            }

            if (match.ParameterId == 7)
            {
                var duration = match.ObservedAtUtc - start;
                if (duration <= TimeSpan.Zero ||
                    duration.Ticks % TimeSpan.TicksPerHour != 0 ||
                    duration.TotalHours != match.ObservationIds.Count)
                {
                    throw new ArgumentException("The precipitation interval is incomplete.", nameof(snapshot));
                }
            }

            var localDate = DateOnly.FromDateTime(
                TimeZoneInfo.ConvertTime(start, SwedishTimeZone).DateTime);

            if (localDate != snapshot.WeatherDate)
            {
                throw new ArgumentException("The comparison belongs to another weather date.", nameof(snapshot));
            }
        }

        foreach (var group in snapshot.Matches.GroupBy(match => new
        {
            match.ParameterId,
            match.IntervalStartUtc,
            match.ObservedAtUtc
        }))
        {
            var matches = group.ToArray();
            if (matches.Length != 3 ||
                matches.Select(x => x.SourceKey).Distinct().Count() != 3 ||
                matches.Any(x =>
                    x.ObservedValue != matches[0].ObservedValue ||
                    !x.ObservationIds.SequenceEqual(matches[0].ObservationIds)))
            {
                throw new ArgumentException(
                    "Every comparison requires the same observations for all sources.",
                    nameof(snapshot));
            }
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

    private static FilterDefinition<ForecastComparisonDocument> SnapshotFilter(
        string locationName, string stationId, DateOnly weatherDate,
        int horizonDays, Guid revision) =>
        Builders<ForecastComparisonDocument>.Filter.And(
            Builders<ForecastComparisonDocument>.Filter.Eq(
                x => x.LocationName, locationName),
            Builders<ForecastComparisonDocument>.Filter.Eq(
                x => x.StationId, stationId),
            Builders<ForecastComparisonDocument>.Filter.Eq(
                x => x.WeatherDate, FormatDate(weatherDate)),
            Builders<ForecastComparisonDocument>.Filter.Eq(
                x => x.ForecastHorizonDays, horizonDays),
            Builders<ForecastComparisonDocument>.Filter.Eq(
                x => x.Revision, revision));

    private static ForecastComparisonDocument ToDocument(
        ForecastComparisonSnapshot snapshot, Guid id) => new()
    {
        Id = id,
        LocationName = snapshot.LocationName,
        StationId = snapshot.StationId,
        WeatherDate = FormatDate(snapshot.WeatherDate),
        ForecastHorizonDays = snapshot.ForecastHorizonDays,
        Revision = snapshot.Revision,
        MethodVersion = snapshot.MethodVersion,
        CalculatedAtUtc = snapshot.CalculatedAtUtc.UtcDateTime,
        Matches = snapshot.Matches.Select(match => new ForecastComparisonEntryDocument
        {
            ForecastSnapshotId = match.ForecastSnapshotId.ToString("D"),
            ObservationIds = match.ObservationIds.Select(id => id.ToString("D")).ToList(),
            SourceKey = match.SourceKey,
            ParameterId = match.ParameterId,
            ForecastRetrievedAtUtc = match.ForecastRetrievedAtUtc.UtcDateTime,
            ObservedAtUtc = match.ObservedAtUtc.UtcDateTime,
            IntervalStartUtc = match.IntervalStartUtc?.UtcDateTime,
            ForecastValue = match.ForecastValue,
            ObservedValue = match.ObservedValue
        }).ToList()
    };

    private static ForecastComparisonSnapshot ToSnapshot(
        ForecastComparisonDocument document) => new(
            document.LocationName,
            document.StationId,
            DateOnly.ParseExact(document.WeatherDate, "yyyy-MM-dd", CultureInfo.InvariantCulture),
            document.ForecastHorizonDays,
            document.Revision,
            document.MethodVersion,
            new DateTimeOffset(DateTime.SpecifyKind(
                document.CalculatedAtUtc, DateTimeKind.Utc)),
            document.Matches.Select(match => new ForecastObservationMatch(
                Guid.Parse(match.ForecastSnapshotId),
                match.ObservationIds.Select(Guid.Parse).ToArray(),
                match.SourceKey,
                document.LocationName,
                document.StationId,
                match.ParameterId,
                new DateTimeOffset(DateTime.SpecifyKind(
                    match.ForecastRetrievedAtUtc, DateTimeKind.Utc)),
                new DateTimeOffset(DateTime.SpecifyKind(
                    match.ObservedAtUtc, DateTimeKind.Utc)),
                match.IntervalStartUtc.HasValue
                    ? new DateTimeOffset(DateTime.SpecifyKind(
                        match.IntervalStartUtc.Value, DateTimeKind.Utc))
                    : null,
                document.ForecastHorizonDays,
                match.ForecastValue,
                match.ObservedValue)).ToArray());

    private static string FormatDate(DateOnly date) =>
        date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
