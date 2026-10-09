using Clarus.Infrastructure.Persistence.MongoDb.Documents;
using MongoDB.Driver;

namespace Clarus.Infrastructure.Persistence.MongoDb;

// Skapar de MongoDB-index som behövs för effektiva sökningar i Clarus
public class MongoDbIndexInitializer
{
    private readonly IMongoCollection<RawWeatherApiResponseDocument> _rawWeatherApiResponses;

    public MongoDbIndexInitializer(ClarusMongoDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);

        _rawWeatherApiResponses =
            database.GetCollection<RawWeatherApiResponseDocument>(
                RawWeatherApiResponseDocument.CollectionName);
    }

    // Skapar index för sökningar på källa, plats och hämtningstid
    public async Task InitializeAsync(
        CancellationToken cancellationToken = default)
    {
        var indexKeys = Builders<RawWeatherApiResponseDocument>.IndexKeys
            .Ascending(x => x.SourceKey)
            .Ascending(x => x.RequestedLatitude)
            .Ascending(x => x.RequestedLongitude)
            .Descending(x => x.RetrievedAtUtc);

        var index = new CreateIndexModel<RawWeatherApiResponseDocument>(
            indexKeys,
            new CreateIndexOptions
            {
                Name = "ix_source_location_retrievedAtUtc"
            });

        await _rawWeatherApiResponses.Indexes.CreateOneAsync(
            index,
            cancellationToken: cancellationToken);
    }
}