using Clarus.Application.Interfaces.Persistence;
using Clarus.Domain.DataCollection;
using Clarus.Infrastructure.Persistence.MongoDb.Documents;
using MongoDB.Driver;

namespace Clarus.Infrastructure.Persistence.MongoDb.Repositories;

// Hanterar lagring och hämtning av råa väder-API-svar i MongoDB
public class MongoRawWeatherApiResponseRepository : IRawWeatherApiResponseRepository
{
    private readonly IMongoCollection<RawWeatherApiResponseDocument> _collection;

    public MongoRawWeatherApiResponseRepository(ClarusMongoDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);

        _collection =
            database.GetCollection<RawWeatherApiResponseDocument>(
                RawWeatherApiResponseDocument.CollectionName);
    }

    // Sparar varje API-svar som en ny historikpost utan att skriva över tidigare data
    public async Task SaveAsync(
        RawWeatherApiResponse response,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(response);

        var document = ToDocument(response);

        await _collection.InsertOneAsync(
            document,
            cancellationToken: cancellationToken);
    }

    // Hämtar en specifik rådatapost via dess unika id
    public async Task<RawWeatherApiResponse?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException(
                "Id cannot be empty.",
                nameof(id));
        }

        var document = await _collection
            .Find(x => x.Id == id)
            .FirstOrDefaultAsync(cancellationToken);

        return document is null
            ? null
            : ToDomain(document);
    }

    // Hämtar den senast insamlade rådataposten för en viss källa och plats
    public async Task<RawWeatherApiResponse?> GetLatestAsync(
        string sourceKey,
        double requestedLatitude,
        double requestedLongitude,
        CancellationToken cancellationToken = default)
    {
        ValidateSourceAndCoordinates(
            sourceKey,
            requestedLatitude,
            requestedLongitude);

        var filter = Builders<RawWeatherApiResponseDocument>.Filter.And(
            Builders<RawWeatherApiResponseDocument>.Filter.Eq(
                x => x.SourceKey,
                sourceKey.Trim()),
            Builders<RawWeatherApiResponseDocument>.Filter.Eq(
                x => x.RequestedLatitude,
                requestedLatitude),
            Builders<RawWeatherApiResponseDocument>.Filter.Eq(
                x => x.RequestedLongitude,
                requestedLongitude));

        var document = await _collection
            .Find(filter)
            .SortByDescending(x => x.RetrievedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);

        return document is null
            ? null
            : ToDomain(document);
    }

    // Hämtar historiska råsvar inom ett visst tidsintervall i kronologisk ordning
    public async Task<IReadOnlyList<RawWeatherApiResponse>> GetHistoryAsync(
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

        var filter = Builders<RawWeatherApiResponseDocument>.Filter.And(
            Builders<RawWeatherApiResponseDocument>.Filter.Eq(
                x => x.SourceKey,
                sourceKey.Trim()),
            Builders<RawWeatherApiResponseDocument>.Filter.Eq(
                x => x.RequestedLatitude,
                requestedLatitude),
            Builders<RawWeatherApiResponseDocument>.Filter.Eq(
                x => x.RequestedLongitude,
                requestedLongitude),
            Builders<RawWeatherApiResponseDocument>.Filter.Gte(
                x => x.RetrievedAtUtc,
                fromUtc.UtcDateTime),
            Builders<RawWeatherApiResponseDocument>.Filter.Lte(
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

    // Förlänger cachens giltighet utan att skapa ett nytt råsvar
    public async Task UpdateExpiresAtUtcAsync(
        Guid id,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException(
                "Id cannot be empty.",
                nameof(id));
        }

        if (expiresAtUtc == default)
        {
            throw new ArgumentException(
                "Expiration time is required.",
                nameof(expiresAtUtc));
        }

        var update = Builders<RawWeatherApiResponseDocument>
            .Update.Set(
                x => x.ExpiresAtUtc,
                expiresAtUtc.UtcDateTime);

        var result = await _collection.UpdateOneAsync(
            x => x.Id == id,
            update,
            cancellationToken: cancellationToken);

        if (result.MatchedCount == 0)
        {
            throw new InvalidOperationException(
                "Cached raw response was not found.");
        }
    }

    // Översätter domänmodellen till MongoDB:s lagringsmodell
    private static RawWeatherApiResponseDocument ToDocument(
        RawWeatherApiResponse response)
    {
        return new RawWeatherApiResponseDocument
        {
            Id = response.Id,
            SourceKey = response.SourceKey,
            RequestedLatitude = response.RequestedLatitude,
            RequestedLongitude = response.RequestedLongitude,
            RequestUri = response.RequestUri.ToString(),
            RetrievedAtUtc = response.RetrievedAtUtc.UtcDateTime,
            RawJson = response.RawJson,
            ExpiresAtUtc = response.ExpiresAtUtc?.UtcDateTime,
            LastModifiedAtUtc = response.LastModifiedAtUtc?.UtcDateTime
        };
    }

    // Återskapar domänmodellen från det lagrade MongoDB-dokumentet
    private static RawWeatherApiResponse ToDomain(
        RawWeatherApiResponseDocument document)
    {
        return new RawWeatherApiResponse(
            document.Id,
            document.SourceKey,
            document.RequestedLatitude,
            document.RequestedLongitude,
            new Uri(document.RequestUri, UriKind.Absolute),
            new DateTimeOffset(
                DateTime.SpecifyKind(
                    document.RetrievedAtUtc,
                    DateTimeKind.Utc)),
            document.RawJson,
            ToUtcOffset(document.ExpiresAtUtc),
            ToUtcOffset(document.LastModifiedAtUtc));
    }

    // Återskapar HTTP-tidsstämplar i UTC
    private static DateTimeOffset? ToUtcOffset(DateTime? value)
    {
        if (!value.HasValue)
        {
            return null;
        }

        return new DateTimeOffset(
            DateTime.SpecifyKind(value.Value, DateTimeKind.Utc));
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

        // Säkerställer att koordinaterna är giltiga geografiska värden
        if (!double.IsFinite(requestedLatitude) ||
            requestedLatitude is < -90 or > 90)
        {
            throw new ArgumentOutOfRangeException(
                nameof(requestedLatitude),
                "Latitude must be between -90 and 90.");
        }

        if (!double.IsFinite(requestedLongitude) ||
            requestedLongitude is < -180 or > 180)
        {
            throw new ArgumentOutOfRangeException(
                nameof(requestedLongitude),
                "Longitude must be between -180 and 180.");
        }
    }
}
