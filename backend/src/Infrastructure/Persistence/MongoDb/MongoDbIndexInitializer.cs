using Clarus.Infrastructure.Persistence.MongoDb.Documents;
using MongoDB.Driver;

namespace Clarus.Infrastructure.Persistence.MongoDb;

// Skapar index för rådata, prognossnapshots, observationer och utvärderingsresultat
public class MongoDbIndexInitializer
{
    private readonly IMongoCollection<RawWeatherApiResponseDocument>
        _rawWeatherApiResponses;

    private readonly IMongoCollection<ForecastSnapshotDocument>
        _forecastSnapshots;

    private readonly IMongoCollection<WeatherObservationDocument>
        _weatherObservations;

    private readonly IMongoCollection<ForecastAccuracyDocument>
        _forecastAccuracy;

    private readonly IMongoCollection<ForecastComparisonDocument>
        _forecastComparisons;

    public MongoDbIndexInitializer(ClarusMongoDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);

        _rawWeatherApiResponses =
            database.GetCollection<RawWeatherApiResponseDocument>(
                RawWeatherApiResponseDocument.CollectionName);

        _forecastSnapshots =
            database.GetCollection<ForecastSnapshotDocument>(
                ForecastSnapshotDocument.CollectionName);

        _weatherObservations =
            database.GetCollection<WeatherObservationDocument>(
                WeatherObservationDocument.CollectionName);

        _forecastAccuracy =
            database.GetCollection<ForecastAccuracyDocument>(
                ForecastAccuracyDocument.CollectionName);

        _forecastComparisons =
            database.GetCollection<ForecastComparisonDocument>(
                ForecastComparisonDocument.CollectionName);
    }

    // Skapar index för effektiva sökningar och bevarad dataintegritet
    public async Task InitializeAsync(
        CancellationToken cancellationToken = default)
    {
        await CreateRawResponseIndexesAsync(cancellationToken);

        await CreateForecastSnapshotIndexesAsync(cancellationToken);

        await CreateObservationIndexesAsync(cancellationToken);
        await CreateAccuracyIndexesAsync(cancellationToken);
        await CreateComparisonIndexesAsync(cancellationToken);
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

    // Förhindrar dubbla mätvärden för samma station, parameter och tid
    private async Task CreateObservationIndexesAsync(
        CancellationToken cancellationToken)
    {
        var indexKeys = Builders<WeatherObservationDocument>.IndexKeys
            .Ascending(x => x.StationId)
            .Ascending(x => x.ParameterId)
            .Ascending(x => x.ObservedAtUtc);

        var index = new CreateIndexModel<WeatherObservationDocument>(
            indexKeys,
            new CreateIndexOptions
            {
                Name = "ux_station_parameter_observedAtUtc",
                Unique = true
            });

        await _weatherObservations.Indexes.CreateOneAsync(
            index,
            cancellationToken: cancellationToken);
    }

    private async Task CreateAccuracyIndexesAsync(
        CancellationToken cancellationToken)
    {
        var keys = Builders<ForecastAccuracyDocument>.IndexKeys
            .Ascending(x => x.LocationName)
            .Ascending(x => x.StationId)
            .Ascending(x => x.WindowEndDate)
            .Ascending(x => x.Revision);

        var index = new CreateIndexModel<ForecastAccuracyDocument>(
            keys,
            new CreateIndexOptions<ForecastAccuracyDocument>
            {
                Name = "ux_location_station_windowEndDate_revision",
                Unique = true,
                PartialFilterExpression =
                    Builders<ForecastAccuracyDocument>.Filter.Eq(
                        x => x.DocumentType,
                        ForecastAccuracyDocument.ResultType)
            });

        await _forecastAccuracy.Indexes.CreateOneAsync(
            index,
            cancellationToken: cancellationToken);
    }

    private async Task CreateComparisonIndexesAsync(
        CancellationToken cancellationToken)
    {
        var keys = Builders<ForecastComparisonDocument>.IndexKeys
            .Ascending(x => x.LocationName)
            .Ascending(x => x.StationId)
            .Ascending(x => x.WeatherDate)
            .Ascending(x => x.ForecastHorizonDays)
            .Ascending(x => x.Revision);

        var index = new CreateIndexModel<ForecastComparisonDocument>(
            keys,
            new CreateIndexOptions
            {
                Name = "ux_location_station_weatherDate_horizon_revision",
                Unique = true
            });

        await _forecastComparisons.Indexes.CreateOneAsync(
            index,
            cancellationToken: cancellationToken);
    }
}
