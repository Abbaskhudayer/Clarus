
using Clarus.Domain.Forecasts;
using Clarus.Domain.Locations;
using Clarus.Infrastructure.Persistence.MongoDb;
using Clarus.Infrastructure.Persistence.MongoDb.Documents;
using Clarus.Infrastructure.Persistence.MongoDb.Repositories;
using Microsoft.Extensions.Configuration;
using MongoDB.Driver;

namespace Clarus.IntegrationTests.PersistenceTests;

// Verifierar prognossnapshots mot den riktiga MongoDB-databasen
public class MongoForecastRepositoryTests
{
    private const double MalmoLatitude = 55.6050;
    private const double MalmoLongitude = 13.0038;

    [Fact]
    public async Task Repository_CanSaveAndReadCompleteForecastSnapshots()
    {
        var database = CreateDatabase();
        var repository = new MongoForecastRepository(database);

        await new MongoDbIndexInitializer(database).InitializeAsync();

        var sourceKey = $"integration-test-{Guid.NewGuid():N}";

        var firstRetrievedAtUtc =
            new DateTimeOffset(2026, 10, 12, 9, 5, 0, TimeSpan.Zero)
                .AddTicks(1234);

        var secondRetrievedAtUtc =
            firstRetrievedAtUtc.AddMinutes(5);

        var firstSnapshot = new ForecastSnapshot(
            Guid.NewGuid(),
            sourceKey,
            new GeographicCoordinate(
                MalmoLatitude,
                MalmoLongitude),
            new GeographicCoordinate(
                55.614259,
                12.984395),
            firstRetrievedAtUtc,
            new DateTimeOffset(2026, 10, 12, 9, 1, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 10, 12, 8, 45, 0, TimeSpan.Zero),
            [
                new ForecastTimePoint(
                    new DateTimeOffset(
                        2026, 10, 12, 10, 0, 0, TimeSpan.Zero),
                    new DateTimeOffset(
                        2026, 10, 12, 9, 0, 0, TimeSpan.Zero),
                    10.5,
                    4.5,
                    0.2),

                new ForecastTimePoint(
                    new DateTimeOffset(
                        2026, 10, 15, 12, 0, 0, TimeSpan.Zero),
                    new DateTimeOffset(
                        2026, 10, 15, 6, 0, 0, TimeSpan.Zero),
                    12.1,
                    3.5,
                    1.2)
            ]);

        // Kontrollerar även lagring av valfria fält utan värden
        var secondSnapshot = new ForecastSnapshot(
            Guid.NewGuid(),
            sourceKey,
            new GeographicCoordinate(
                MalmoLatitude,
                MalmoLongitude),
            new GeographicCoordinate(
                55.614259,
                12.984395),
            secondRetrievedAtUtc,
            null,
            null,
            [
                new ForecastTimePoint(
                    new DateTimeOffset(
                        2026, 10, 13, 12, 0, 0, TimeSpan.Zero),
                    null,
                    null,
                    5.0,
                    null)
            ]);

        var collection =
            database.GetCollection<ForecastSnapshotDocument>(
                ForecastSnapshotDocument.CollectionName);

        try
        {
            await repository.SaveAsync(firstSnapshot);
            await repository.SaveAsync(secondSnapshot);

            // Kontrollerar hämtning via snapshotets id
            var saved = await repository.GetByIdAsync(firstSnapshot.Id);

            Assert.NotNull(saved);
            Assert.Equal(firstSnapshot.Id, saved.Id);
            Assert.Equal(
                firstSnapshot.RawWeatherApiResponseId,
                saved.RawWeatherApiResponseId);
            Assert.Equal(sourceKey, saved.SourceKey);

            Assert.Equal(
                MalmoLatitude,
                saved.RequestedCoordinate.Latitude);
            Assert.Equal(
                MalmoLongitude,
                saved.RequestedCoordinate.Longitude);
            Assert.Equal(
                55.614259,
                saved.ForecastCoordinate.Latitude);
            Assert.Equal(
                12.984395,
                saved.ForecastCoordinate.Longitude);

            // MongoDB lagrar datum med millisekunders precision
            Assert.True(
                (firstSnapshot.RetrievedAtUtc - saved.RetrievedAtUtc)
                    .Duration() < TimeSpan.FromMilliseconds(1));

            Assert.Equal(
                firstSnapshot.ForecastCreatedAtUtc,
                saved.ForecastCreatedAtUtc);
            Assert.Equal(
                firstSnapshot.ForecastReferenceTimeUtc,
                saved.ForecastReferenceTimeUtc);

            // Alla prognostidpunkter och vädervärden ska bevaras
            Assert.Equal(2, saved.Values.Count);

            Assert.Equal(
                firstSnapshot.Values[0].ValidAtUtc,
                saved.Values[0].ValidAtUtc);
            Assert.Equal(
                firstSnapshot.Values[0].PrecipitationIntervalStartUtc,
                saved.Values[0].PrecipitationIntervalStartUtc);
            Assert.Equal(10.5, saved.Values[0].TemperatureCelsius);
            Assert.Equal(4.5, saved.Values[0].WindSpeedMetersPerSecond);
            Assert.Equal(0.2, saved.Values[0].PrecipitationMillimeters);

            Assert.Equal(
                firstSnapshot.Values[1].ValidAtUtc,
                saved.Values[1].ValidAtUtc);
            Assert.Equal(
                TimeSpan.FromHours(6),
                saved.Values[1].ValidAtUtc -
                    saved.Values[1].PrecipitationIntervalStartUtc!.Value);
            Assert.Equal(12.1, saved.Values[1].TemperatureCelsius);
            Assert.Equal(3.5, saved.Values[1].WindSpeedMetersPerSecond);
            Assert.Equal(1.2, saved.Values[1].PrecipitationMillimeters);

            // Kopplingen till råsvarets id ska gå att söka på
            var byRawResponseId =
                await repository.GetByRawResponseIdAsync(
                    firstSnapshot.RawWeatherApiResponseId);

            Assert.NotNull(byRawResponseId);
            Assert.Equal(firstSnapshot.Id, byRawResponseId.Id);

            // Den senast insamlade prognosen ska returneras
            var latest = await repository.GetLatestAsync(
                sourceKey,
                MalmoLatitude,
                MalmoLongitude);

            Assert.NotNull(latest);
            Assert.Equal(secondSnapshot.Id, latest.Id);
            Assert.Null(latest.ForecastCreatedAtUtc);
            Assert.Null(latest.ForecastReferenceTimeUtc);
            Assert.Null(latest.Values[0].TemperatureCelsius);
            Assert.Null(latest.Values[0].PrecipitationMillimeters);
            Assert.Null(
                latest.Values[0].PrecipitationIntervalStartUtc);
            Assert.Equal(5.0, latest.Values[0].WindSpeedMetersPerSecond);

            // Historiken ska returneras i kronologisk ordning
            var history = await repository.GetHistoryAsync(
                sourceKey,
                MalmoLatitude,
                MalmoLongitude,
                firstRetrievedAtUtc.AddMinutes(-1),
                secondRetrievedAtUtc.AddMinutes(1));

            Assert.Equal(2, history.Count);
            Assert.Equal(firstSnapshot.Id, history[0].Id);
            Assert.Equal(secondSnapshot.Id, history[1].Id);

            // Okända id:n ska inte ge något snapshot
            Assert.Null(
                await repository.GetByIdAsync(Guid.NewGuid()));
        }
        finally
        {
            // Rensar testdokumenten efter körningen
            await collection.DeleteManyAsync(
                document => document.SourceKey == sourceKey);
        }
    }

    [Fact]
    public async Task Repository_DuplicateRawResponseId_IsRejected()
    {
        var database = CreateDatabase();
        var repository = new MongoForecastRepository(database);

        await new MongoDbIndexInitializer(database).InitializeAsync();

        var sourceKey = $"integration-test-{Guid.NewGuid():N}";
        var rawResponseId = Guid.NewGuid();

        var first = CreateSnapshot(sourceKey, rawResponseId);
        var second = CreateSnapshot(sourceKey, rawResponseId);

        var collection =
            database.GetCollection<ForecastSnapshotDocument>(
                ForecastSnapshotDocument.CollectionName);

        try
        {
            await repository.SaveAsync(first);

            // Ett råsvar ska inte lagras som flera identiska bearbetningar
            await Assert.ThrowsAsync<MongoWriteException>(
                () => repository.SaveAsync(second));
        }
        finally
        {
            await collection.DeleteManyAsync(
                document => document.SourceKey == sourceKey);
        }
    }

    private static ForecastSnapshot CreateSnapshot(
        string sourceKey,
        Guid rawResponseId)
    {
        return new ForecastSnapshot(
            rawResponseId,
            sourceKey,
            new GeographicCoordinate(
                MalmoLatitude,
                MalmoLongitude),
            new GeographicCoordinate(
                55.614259,
                12.984395),
            DateTimeOffset.UtcNow,
            null,
            null,
            [
                new ForecastTimePoint(
                    new DateTimeOffset(
                        2026, 10, 13, 12, 0, 0, TimeSpan.Zero),
                    null,
                    12.5,
                    3.5,
                    null)
            ]);
    }

    // Återanvänder befintlig konfiguration för MongoDB Atlas
    private static ClarusMongoDatabase CreateDatabase()
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets<MongoForecastRepositoryTests>()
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
