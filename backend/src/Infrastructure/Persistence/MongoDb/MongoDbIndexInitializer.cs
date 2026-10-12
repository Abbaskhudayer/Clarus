using Clarus.Infrastructure.Persistence.MongoDb.Documents;
using MongoDB.Driver;

namespace Clarus.Infrastructure.Persistence.MongoDb;

// Skapar index för rådata och strukturerade prognossnapshots
public class MongoDbIndexInitializer
{
    private readonly IMongoCollection<RawWeatherApiResponseDocument>
        _rawWeatherApiResponses;

    private readonly IMongoCollection<ForecastSnapshotDocument>
        _forecastSnapshots;

    public MongoDbIndexInitializer(ClarusMongoDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);

        _rawWeatherApiResponses =
            database.GetCollection<RawWeatherApiResponseDocument>(
                RawWeatherApiResponseDocument.CollectionName);

        _forecastSnapshots =
            database.GetCollection<ForecastSnapshotDocument>(
                ForecastSnapshotDocument.CollectionName);
    }

    // Skapar index för effektiva sökningar och bevarad dataintegritet
    public async Task InitializeAsync(
        CancellationToken cancellationToken = default)
    {
        await CreateRawResponseIndexesAsync(cancellationToken);

        await CreateForecastSnapshotIndexesAsync(cancellationToken);
    }

    // Behåller indexet för den befintliga rådatalagringen
    private async Task CreateRawResponseIndexesAsync(
        CancellationToken cancellationToken)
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

    // Skapar index för snapshot-historik och koppling till rådata
    private async Task CreateForecastSnapshotIndexesAsync(
        CancellationToken cancellationToken)
    {
        var historyKeys = Builders<ForecastSnapshotDocument>.IndexKeys
            .Ascending(x => x.SourceKey)
            .Ascending(x => x.RequestedLatitude)
            .Ascending(x => x.RequestedLongitude)
            .Descending(x => x.RetrievedAtUtc);

        var historyIndex =
            new CreateIndexModel<ForecastSnapshotDocument>(
                historyKeys,
                new CreateIndexOptions
                {
                    Name = "ix_source_location_retrievedAtUtc"
                });

        var rawResponseKeys =
            Builders<ForecastSnapshotDocument>.IndexKeys
                .Ascending(x => x.RawWeatherApiResponseId);

        var rawResponseIndex =
            new CreateIndexModel<ForecastSnapshotDocument>(
                rawResponseKeys,
                new CreateIndexOptions
                {
                    Name = "ux_rawWeatherApiResponseId",
                    Unique = true
                });

        await _forecastSnapshots.Indexes.CreateManyAsync(
            [historyIndex, rawResponseIndex],
            cancellationToken: cancellationToken);
    }
}
