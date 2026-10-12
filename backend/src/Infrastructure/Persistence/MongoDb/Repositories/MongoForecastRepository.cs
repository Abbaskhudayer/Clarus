using Clarus.Application.Interfaces.Persistence;
using Clarus.Domain.Forecasts;
using Clarus.Domain.Locations;
using Clarus.Infrastructure.Persistence.MongoDb.Documents;
using MongoDB.Driver;

namespace Clarus.Infrastructure.Persistence.MongoDb.Repositories;

// Hanterar lagring och hämtning av kompletta prognossnapshots
public class MongoForecastRepository : IForecastRepository
{
    private readonly IMongoCollection<ForecastSnapshotDocument> _collection;

    public MongoForecastRepository(ClarusMongoDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);

        _collection = database.GetCollection<ForecastSnapshotDocument>(
            ForecastSnapshotDocument.CollectionName);
    }

    // Sparar varje snapshot som en ny historikpost
    public async Task SaveAsync(
        ForecastSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var document = ToDocument(snapshot);

        await _collection.InsertOneAsync(
            document,
            cancellationToken: cancellationToken);
    }

    // Hämtar ett specifikt snapshot via dess id
    public async Task<ForecastSnapshot?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException(
                "Snapshot ID cannot be empty.",
                nameof(id));
        }

        var document = await _collection
            .Find(x => x.Id == id)
            .FirstOrDefaultAsync(cancellationToken);

        return document is null ? null : ToDomain(document);
    }

    // Hämtar snapshotet som hör till ett visst råsvar
    public async Task<ForecastSnapshot?> GetByRawResponseIdAsync(
        Guid rawWeatherApiResponseId,
        CancellationToken cancellationToken = default)
    {
        if (rawWeatherApiResponseId == Guid.Empty)
        {
            throw new ArgumentException(
                "Raw response ID cannot be empty.",
                nameof(rawWeatherApiResponseId));
        }

        var document = await _collection
            .Find(x =>
                x.RawWeatherApiResponseId == rawWeatherApiResponseId)
            .FirstOrDefaultAsync(cancellationToken);

        return document is null ? null : ToDomain(document);
    }

    // Hämtar det senast insamlade snapshotet för en källa och plats
    public async Task<ForecastSnapshot?> GetLatestAsync(
        string sourceKey,
        double requestedLatitude,
        double requestedLongitude,
        CancellationToken cancellationToken = default)
    {
        ValidateSourceAndCoordinates(
            sourceKey,
            requestedLatitude,
            requestedLongitude);

        var filter = CreateSourceLocationFilter(
            sourceKey,
            requestedLatitude,
            requestedLongitude);

        var document = await _collection
            .Find(filter)
            .SortByDescending(x => x.RetrievedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);

        return document is null ? null : ToDomain(document);
    }

    // Hämtar prognoshistorik i kronologisk ordning
    public async Task<IReadOnlyList<ForecastSnapshot>> GetHistoryAsync(
        string sourceKey,
        double requestedLatitude,
        double requestedLongitude,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        CancellationToken cancellationToken = default)
    {
        ValidateSourceAndCoordinates(
            sourceKey,
            requestedLatitude,
            requestedLongitude);

        if (fromUtc > toUtc)
        {
            throw new ArgumentException(
                "From time cannot be later than to time.",
                nameof(fromUtc));
        }

        var filter = Builders<ForecastSnapshotDocument>.Filter.And(
            CreateSourceLocationFilter(
                sourceKey,
                requestedLatitude,
                requestedLongitude),
            Builders<ForecastSnapshotDocument>.Filter.Gte(
                x => x.RetrievedAtUtc,
                fromUtc.UtcDateTime),
            Builders<ForecastSnapshotDocument>.Filter.Lte(
                x => x.RetrievedAtUtc,
                toUtc.UtcDateTime));

        var documents = await _collection
            .Find(filter)
            .SortBy(x => x.RetrievedAtUtc)
            .ToListAsync(cancellationToken);

        return documents
            .Select(ToDomain)
            .ToList();
    }

    // Bygger ett gemensamt filter för prognoskälla och plats
    private static FilterDefinition<ForecastSnapshotDocument>
        CreateSourceLocationFilter(
            string sourceKey,
            double requestedLatitude,
            double requestedLongitude)
    {
        return Builders<ForecastSnapshotDocument>.Filter.And(
            Builders<ForecastSnapshotDocument>.Filter.Eq(
                x => x.SourceKey,
                sourceKey.Trim()),
            Builders<ForecastSnapshotDocument>.Filter.Eq(
                x => x.RequestedLatitude,
                requestedLatitude),
            Builders<ForecastSnapshotDocument>.Filter.Eq(
                x => x.RequestedLongitude,
                requestedLongitude));
    }

    // Översätter domänmodellen till MongoDB:s dokumentstruktur
    private static ForecastSnapshotDocument ToDocument(
        ForecastSnapshot snapshot)
    {
        return new ForecastSnapshotDocument
        {
            Id = snapshot.Id,
            RawWeatherApiResponseId = snapshot.RawWeatherApiResponseId,
            SourceKey = snapshot.SourceKey,
            RequestedLatitude = snapshot.RequestedCoordinate.Latitude,
            RequestedLongitude = snapshot.RequestedCoordinate.Longitude,
            ForecastLatitude = snapshot.ForecastCoordinate.Latitude,
            ForecastLongitude = snapshot.ForecastCoordinate.Longitude,
            RetrievedAtUtc = snapshot.RetrievedAtUtc.UtcDateTime,
            ForecastCreatedAtUtc =
                snapshot.ForecastCreatedAtUtc?.UtcDateTime,
            ForecastReferenceTimeUtc =
                snapshot.ForecastReferenceTimeUtc?.UtcDateTime,
            Values = snapshot.Values
                .Select(value => new ForecastTimePointDocument
                {
                    ValidAtUtc = value.ValidAtUtc.UtcDateTime,
                    PrecipitationIntervalStartUtc =
                        value.PrecipitationIntervalStartUtc?.UtcDateTime,
                    TemperatureCelsius = value.TemperatureCelsius,
                    WindSpeedMetersPerSecond =
                        value.WindSpeedMetersPerSecond,
                    PrecipitationMillimeters =
                        value.PrecipitationMillimeters
                })
                .ToList()
        };
    }

    // Återskapar en komplett domänmodell från ett MongoDB-dokument
    private static ForecastSnapshot ToDomain(
        ForecastSnapshotDocument document)
    {
        var values = document.Values
            .Select(value => new ForecastTimePoint(
                new DateTimeOffset(
                    DateTime.SpecifyKind(
                        value.ValidAtUtc,
                        DateTimeKind.Utc)),
                ToUtcOffset(value.PrecipitationIntervalStartUtc),
                value.TemperatureCelsius,
                value.WindSpeedMetersPerSecond,
                value.PrecipitationMillimeters))
            .ToList();

        return new ForecastSnapshot(
            document.Id,
            document.RawWeatherApiResponseId,
            document.SourceKey,
            new GeographicCoordinate(
                document.RequestedLatitude,
                document.RequestedLongitude),
            new GeographicCoordinate(
                document.ForecastLatitude,
                document.ForecastLongitude),
            new DateTimeOffset(
                DateTime.SpecifyKind(
                    document.RetrievedAtUtc,
                    DateTimeKind.Utc)),
            ToUtcOffset(document.ForecastCreatedAtUtc),
            ToUtcOffset(document.ForecastReferenceTimeUtc),
            values);
    }

    // Återskapar en UTC-tid utan att ändra den lagrade tidpunkten
    private static DateTimeOffset? ToUtcOffset(DateTime? value)
    {
        if (!value.HasValue)
        {
            return null;
        }

        return new DateTimeOffset(
            DateTime.SpecifyKind(
                value.Value,
                DateTimeKind.Utc));
    }

    private static void ValidateSourceAndCoordinates(
        string sourceKey,
        double requestedLatitude,
        double requestedLongitude)
    {
        if (string.IsNullOrWhiteSpace(sourceKey))
        {
            throw new ArgumentException(
                "Source key is required.",
                nameof(sourceKey));
        }

        _ = new GeographicCoordinate(
            requestedLatitude,
            requestedLongitude);
    }
}
