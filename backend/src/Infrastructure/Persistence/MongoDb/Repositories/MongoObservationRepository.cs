using Clarus.Application.Interfaces.Persistence;
using Clarus.Domain.Locations;
using Clarus.Domain.Observations;
using Clarus.Infrastructure.Persistence.MongoDb.Documents;
using MongoDB.Driver;

namespace Clarus.Infrastructure.Persistence.MongoDb.Repositories;

// Hanterar lagring och hämtning av stationsobservationer
public class MongoObservationRepository : IObservationRepository
{
    private readonly IMongoCollection<WeatherObservationDocument>
        _collection;

    public MongoObservationRepository(ClarusMongoDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);

        _collection = database.GetCollection<WeatherObservationDocument>(
            WeatherObservationDocument.CollectionName);
    }

    // Sparar observationer utan att skapa dubbletter för samma mättid
    public async Task UpsertAsync(
        IReadOnlyList<WeatherObservation> observations,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(observations);

        if (observations.Count == 0)
        {
            return;
        }

        var writes = new List<WriteModel<WeatherObservationDocument>>(
            observations.Count);

        foreach (var observation in observations)
        {
            ArgumentNullException.ThrowIfNull(observation);

            var filter = Builders<WeatherObservationDocument>.Filter.And(
                Builders<WeatherObservationDocument>.Filter.Eq(
                    x => x.StationId,
                    observation.StationId),
                Builders<WeatherObservationDocument>.Filter.Eq(
                    x => x.ParameterId,
                    observation.ParameterId),
                Builders<WeatherObservationDocument>.Filter.Eq(
                    x => x.ObservedAtUtc,
                    observation.ObservedAtUtc.UtcDateTime));

            // Behåller dokumentets id vid en senare uppdatering
            var update = Builders<WeatherObservationDocument>.Update
                .SetOnInsert(x => x.Id, observation.Id)
                .Set(
                    x => x.RawWeatherApiResponseId,
                    observation.RawWeatherApiResponseId)
                .Set(x => x.SourceKey, observation.SourceKey)
                .Set(x => x.LocationName, observation.LocationName)
                .Set(x => x.StationId, observation.StationId)
                .Set(x => x.StationName, observation.StationName)
                .Set(
                    x => x.StationLatitude,
                    observation.StationCoordinate.Latitude)
                .Set(
                    x => x.StationLongitude,
                    observation.StationCoordinate.Longitude)
                .Set(x => x.ParameterId, observation.ParameterId)
                .Set(
                    x => x.ObservedAtUtc,
                    observation.ObservedAtUtc.UtcDateTime)
                .Set(
                    x => x.IntervalStartUtc,
                    observation.IntervalStartUtc?.UtcDateTime)
                .Set(x => x.Value, observation.Value)
                .Set(x => x.Unit, observation.Unit)
                .Set(x => x.Quality, observation.Quality)
                .Set(
                    x => x.RetrievedAtUtc,
                    observation.RetrievedAtUtc.UtcDateTime);

            writes.Add(
                new UpdateOneModel<WeatherObservationDocument>(
                    filter,
                    update)
                {
                    IsUpsert = true
                });
        }

        await _collection.BulkWriteAsync(
            writes,
            new BulkWriteOptions
            {
                IsOrdered = false
            },
            cancellationToken);
    }

    // Hämtar mätvärden inom ett tidsintervall i kronologisk ordning
    public async Task<IReadOnlyList<WeatherObservation>> GetHistoryAsync(
        string stationId,
        int parameterId,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(stationId))
        {
            throw new ArgumentException(
                "Station ID is required.",
                nameof(stationId));
        }

        if (parameterId is not (1 or 4 or 7))
        {
            throw new ArgumentOutOfRangeException(
                nameof(parameterId));
        }

        if (fromUtc > toUtc)
        {
            throw new ArgumentException(
                "From time cannot be later than to time.",
                nameof(fromUtc));
        }

        var filter = Builders<WeatherObservationDocument>.Filter.And(
            Builders<WeatherObservationDocument>.Filter.Eq(
                x => x.StationId,
                stationId.Trim()),
            Builders<WeatherObservationDocument>.Filter.Eq(
                x => x.ParameterId,
                parameterId),
            Builders<WeatherObservationDocument>.Filter.Gte(
                x => x.ObservedAtUtc,
                fromUtc.UtcDateTime),
            Builders<WeatherObservationDocument>.Filter.Lte(
                x => x.ObservedAtUtc,
                toUtc.UtcDateTime));

        var documents = await _collection
            .Find(filter)
            .SortBy(x => x.ObservedAtUtc)
            .ToListAsync(cancellationToken);

        return documents
            .Select(ToDomain)
            .ToList();
    }

    // Återskapar domänmodellen från ett MongoDB-dokument
    private static WeatherObservation ToDomain(
        WeatherObservationDocument document)
    {
        return new WeatherObservation(
            id: document.Id,
            rawWeatherApiResponseId:
                document.RawWeatherApiResponseId,
            sourceKey: document.SourceKey,
            locationName: document.LocationName,
            stationId: document.StationId,
            stationName: document.StationName,
            stationCoordinate: new GeographicCoordinate(
                document.StationLatitude,
                document.StationLongitude),
            parameterId: document.ParameterId,
            observedAtUtc: ToUtcOffset(document.ObservedAtUtc),
            intervalStartUtc: document.IntervalStartUtc.HasValue
                ? ToUtcOffset(document.IntervalStartUtc.Value)
                : null,
            value: document.Value,
            unit: document.Unit,
            quality: document.Quality,
            retrievedAtUtc: ToUtcOffset(document.RetrievedAtUtc));
    }

    // Återskapar en UTC-tid utan att ändra mättidpunkten
    private static DateTimeOffset ToUtcOffset(DateTime value)
    {
        return new DateTimeOffset(
            DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }
}
