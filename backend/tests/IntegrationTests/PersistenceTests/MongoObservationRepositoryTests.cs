using Clarus.Domain.Locations;
using Clarus.Domain.Observations;
using Clarus.Infrastructure.Persistence.MongoDb;
using Clarus.Infrastructure.Persistence.MongoDb.Documents;
using Clarus.Infrastructure.Persistence.MongoDb.Repositories;
using Microsoft.Extensions.Configuration;
using MongoDB.Driver;


namespace Clarus.IntegrationTests.PersistenceTests;

// Verifierar observationslagring mot den riktiga MongoDB-databasen
public class MongoObservationRepositoryTests
{
    private static readonly DateTimeOffset ObservedAtUtc =
        new(2026, 10, 18, 8, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset RetrievedAtUtc =
        new(2026, 10, 19, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Repository_UpsertUpdatesExistingAndPreservesHistory()
    {
        var database = CreateDatabase();
        var repository = new MongoObservationRepository(database);

        await new MongoDbIndexInitializer(database).InitializeAsync();

        // Ett unikt test-ID skyddar den riktiga observationshistoriken
        var stationId = $"integration-test-{Guid.NewGuid():N}";

        var collection =
            database.GetCollection<WeatherObservationDocument>(
                WeatherObservationDocument.CollectionName);

        var first = CreateObservation(
            stationId,
            1,
            ObservedAtUtc,
            6.8,
            "G");

        var later = CreateObservation(
            stationId,
            1,
            ObservedAtUtc.AddHours(1),
            7.1,
            "G");

        var precipitation = CreateObservation(
            stationId,
            7,
            ObservedAtUtc,
            0.5,
            "G");

        try
        {
            await repository.UpsertAsync(
                [first, later, precipitation]);

            var initialCount = await collection.CountDocumentsAsync(
                document => document.StationId == stationId);

            Assert.Equal(3, initialCount);

            // Samma station, parameter och mättid ska uppdateras
            var updated = CreateObservation(
                stationId,
                1,
                ObservedAtUtc,
                7.2,
                "Y");

            await repository.UpsertAsync([updated]);

            var documents = await collection
                .Find(document => document.StationId == stationId)
                .ToListAsync();

            Assert.Equal(3, documents.Count);

            var savedFirst = Assert.Single(
                documents,
                document =>
                    document.ParameterId == 1 &&
                    document.ObservedAtUtc == ObservedAtUtc.UtcDateTime);

            // Dokumentidentiteten behålls även när värdet uppdateras
            Assert.Equal(first.Id, savedFirst.Id);
            Assert.Equal(7.2, savedFirst.Value);
            Assert.Equal("Y", savedFirst.Quality);
            Assert.Equal(
                updated.RawWeatherApiResponseId,
                savedFirst.RawWeatherApiResponseId);

            // Hämtar endast temperatur för stationen
            var temperatureHistory = await repository.GetHistoryAsync(
                stationId,
                1,
                ObservedAtUtc.AddHours(-1),
                ObservedAtUtc.AddHours(2));

            Assert.Equal(2, temperatureHistory.Count);
            Assert.Equal(
                ObservedAtUtc,
                temperatureHistory[0].ObservedAtUtc);

            Assert.Equal(
                ObservedAtUtc.AddHours(1),
                temperatureHistory[1].ObservedAtUtc);

            Assert.Equal(7.2, temperatureHistory[0].Value);
            Assert.Equal("Y", temperatureHistory[0].Quality);
            Assert.Equal(7.1, temperatureHistory[1].Value);

            // Nederbörden ska hållas åtskild från temperaturen
            var precipitationHistory = await repository.GetHistoryAsync(
                stationId,
                7,
                ObservedAtUtc.AddHours(-1),
                ObservedAtUtc.AddHours(1));

            var savedPrecipitation =
                Assert.Single(precipitationHistory);

            Assert.Equal(0.5, savedPrecipitation.Value);
            Assert.Equal(
                ObservedAtUtc.AddHours(-1),
                savedPrecipitation.IntervalStartUtc);

            // En annan station ska inte returnera teststationens värden
            var otherStationHistory = await repository.GetHistoryAsync(
                "unknown-test-station",
                1,
                ObservedAtUtc.AddHours(-1),
                ObservedAtUtc.AddHours(2));

            Assert.Empty(otherStationHistory);
        }
        finally
        {
            // Rensar endast dokument som skapats för detta test
            await collection.DeleteManyAsync(
                document => document.StationId == stationId);
        }
    }

    [Fact]
    public async Task Repository_UniqueIndex_RejectsDuplicateMeasurement()
    {
        var database = CreateDatabase();
        var repository = new MongoObservationRepository(database);

        await new MongoDbIndexInitializer(database).InitializeAsync();

        var stationId = $"integration-test-{Guid.NewGuid():N}";

        var collection =
            database.GetCollection<WeatherObservationDocument>(
                WeatherObservationDocument.CollectionName);

        var observation = CreateObservation(
            stationId,
            1,
            ObservedAtUtc,
            6.8,
            "G");

        try
        {
            await repository.UpsertAsync([observation]);

            // Försöker kringgå repositoryt med en direkt duplicerad insättning
            var duplicate = new WeatherObservationDocument
            {
                Id = Guid.NewGuid(),
                RawWeatherApiResponseId = Guid.NewGuid(),
                SourceKey = "smhi-metobs",
                LocationName = "Integrationstest",
                StationId = stationId,
                StationName = "Teststation",
                StationLatitude = 55.5715,
                StationLongitude = 13.0708,
                ParameterId = 1,
                ObservedAtUtc = ObservedAtUtc.UtcDateTime,
                IntervalStartUtc = null,
                Value = 8.0,
                Unit = "celsius",
                Quality = "G",
                RetrievedAtUtc = RetrievedAtUtc.UtcDateTime
            };

            await Assert.ThrowsAsync<MongoWriteException>(
                () => collection.InsertOneAsync(duplicate));

            var count = await collection.CountDocumentsAsync(
                document => document.StationId == stationId);

            Assert.Equal(1, count);
        }
        finally
        {
            await collection.DeleteManyAsync(
                document => document.StationId == stationId);
        }
    }

    // Skapar en isolerad observation för integrationstestet
    private static WeatherObservation CreateObservation(
        string stationId,
        int parameterId,
        DateTimeOffset observedAtUtc,
        double value,
        string quality)
    {
        return new WeatherObservation(
            rawWeatherApiResponseId: Guid.NewGuid(),
            sourceKey: "smhi-metobs",
            locationName: "Integrationstest",
            stationId: stationId,
            stationName: "Teststation",
            stationCoordinate: new GeographicCoordinate(
                55.5715,
                13.0708),
            parameterId: parameterId,
            observedAtUtc: observedAtUtc,
            intervalStartUtc: parameterId == 7
                ? observedAtUtc.AddHours(-1)
                : null,
            value: value,
            unit: parameterId switch
            {
                1 => "celsius",
                4 => "meter per sekund",
                7 => "millimeter",
                _ => throw new ArgumentOutOfRangeException(
                    nameof(parameterId))
            },
            quality: quality,
            retrievedAtUtc: RetrievedAtUtc);
    }

    // Återanvänder befintlig konfiguration för MongoDB Atlas
    private static ClarusMongoDatabase CreateDatabase()
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets<MongoObservationRepositoryTests>()
            .Build();

        var options = new MongoDbOptions
        {
            ConnectionString = configuration["MongoDb:ConnectionString"]
                ?? throw new InvalidOperationException(
                    "MongoDB connection string is missing from User Secrets."),

            DatabaseName = configuration["MongoDb:DatabaseName"]
                ?? throw new InvalidOperationException(
                    "MongoDB database name is missing from User Secrets.")
        };

        return new ClarusMongoDatabase(options);
    }
}
