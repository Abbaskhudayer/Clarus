using Clarus.Application.Models;
using Clarus.Infrastructure.Persistence.MongoDb;
using Clarus.Infrastructure.Persistence.MongoDb.Documents;
using Clarus.Infrastructure.Persistence.MongoDb.Repositories;
using Microsoft.Extensions.Configuration;
using MongoDB.Driver;

namespace Clarus.IntegrationTests.PersistenceTests;

public class MongoForecastComparisonRepositoryTests
{
    private static readonly DateOnly WeatherDate = new(2026, 2, 10);

    [Fact]
    public async Task Repository_PreservesMatchesAndPublishesAllHorizons()
    {
        var database = CreateDatabase();
        var repository = new MongoForecastComparisonRepository(database);
        var accuracyRepository = new MongoForecastAccuracyRepository(database);
        var collection = database.GetCollection<ForecastComparisonDocument>(
            ForecastComparisonDocument.CollectionName);
        var publicationCollection = database.GetCollection<EvaluationPublicationDocument>(
            ForecastAccuracyDocument.CollectionName);
        var location = $"comparison-test-{Guid.NewGuid():N}";
        var station = $"station-{Guid.NewGuid():N}";

        try
        {
            await new MongoDbIndexInitializer(database).InitializeAsync();

            var firstRevision = Guid.NewGuid();
            var observationIds = new[] { Guid.NewGuid(), Guid.NewGuid() };
            var matches = new[] { "smhi-snow", "met-norway", "dwd-icon" }
                .Select(source => new ForecastObservationMatch(
                    Guid.NewGuid(),
                    observationIds,
                    source,
                    location,
                    station,
                    7,
                    new DateTimeOffset(2026, 2, 9, 8, 0, 0, TimeSpan.Zero),
                    new DateTimeOffset(2026, 2, 11, 0, 0, 0, TimeSpan.Zero),
                    new DateTimeOffset(2026, 2, 10, 22, 0, 0, TimeSpan.Zero),
                    1,
                    1.5,
                    1.0))
                .ToArray();

            var first = CreateSnapshot(
                location, station, 1, firstRevision, matches);

            await repository.StageAsync(first);
            await repository.StageAsync(first);

            var stored = await repository.GetSnapshotAsync(
                location, station, WeatherDate, 1, firstRevision);

            Assert.NotNull(stored);
            Assert.Equal("1", stored.MethodVersion);
            Assert.Equal(first.CalculatedAtUtc, stored.CalculatedAtUtc);
            Assert.Equal(3, stored.Matches.Count);
            Assert.All(stored.Matches, match =>
            {
                Assert.Equal(observationIds, match.ObservationIds);
                Assert.Equal(new DateTimeOffset(
                    2026, 2, 10, 22, 0, 0, TimeSpan.Zero), match.IntervalStartUtc);
                Assert.Equal(1.5, match.ForecastValue);
                Assert.Equal(1.0, match.ObservedValue);
            });

            Assert.Equal(1, await collection.CountDocumentsAsync(
                x => x.LocationName == location));

            var firstDocument = await collection
                .Find(x => x.LocationName == location)
                .FirstAsync();

            await Assert.ThrowsAsync<MongoWriteException>(() =>
                collection.InsertOneAsync(new ForecastComparisonDocument
                {
                    Id = Guid.NewGuid(),
                    LocationName = firstDocument.LocationName,
                    StationId = firstDocument.StationId,
                    WeatherDate = firstDocument.WeatherDate,
                    ForecastHorizonDays = firstDocument.ForecastHorizonDays,
                    Revision = firstDocument.Revision,
                    MethodVersion = firstDocument.MethodVersion,
                    CalculatedAtUtc = firstDocument.CalculatedAtUtc,
                    Matches = firstDocument.Matches
                }));

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                repository.StageAsync(first with
                {
                    CalculatedAtUtc = first.CalculatedAtUtc.AddMinutes(1)
                }));

            var incomplete = new EvaluationPublication(
                location, station, Guid.NewGuid(), "1",
                new Dictionary<DateOnly, Guid>(),
                new Dictionary<DateOnly, Guid> { [WeatherDate] = firstRevision });

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                accuracyRepository.PublishAsync(incomplete, null));

            Assert.Null(await accuracyRepository.GetPublicationAsync(location, station));

            for (var horizon = 2; horizon <= 7; horizon++)
            {
                await repository.StageAsync(CreateSnapshot(
                    location, station, horizon, firstRevision, []));
            }

            Assert.True(await accuracyRepository.PublishAsync(incomplete, null));

            var empty = await repository.GetSnapshotAsync(
                location, station, WeatherDate, 7, firstRevision);

            Assert.NotNull(empty);
            Assert.Empty(empty.Matches);

            var secondRevision = Guid.NewGuid();
            for (var horizon = 1; horizon <= 7; horizon++)
            {
                await repository.StageAsync(CreateSnapshot(
                    location, station, horizon, secondRevision, []));
            }

            var updated = incomplete with
            {
                Revision = Guid.NewGuid(),
                ComparisonRevisions = new Dictionary<DateOnly, Guid>
                {
                    [WeatherDate] = secondRevision
                }
            };

            Assert.True(await accuracyRepository.PublishAsync(
                updated, incomplete.Revision));

            Assert.Empty((await repository.GetSnapshotAsync(
                location, station, WeatherDate, 1, secondRevision))!.Matches);
            Assert.Equal(3, (await repository.GetSnapshotAsync(
                location, station, WeatherDate, 1, firstRevision))!.Matches.Count);

            using var indexes = await collection.Indexes.ListAsync();
            var indexDocuments = await indexes.ToListAsync();
            Assert.Contains(indexDocuments, index =>
                index["name"] == "ux_location_station_weatherDate_horizon_revision" &&
                index["unique"].AsBoolean);
        }
        finally
        {
            await collection.DeleteManyAsync(x => x.LocationName == location);
            await publicationCollection.DeleteManyAsync(x => x.LocationName == location);
        }
    }

    [Fact]
    public async Task Stage_RejectsIncompleteComparisonWithoutWriting()
    {
        var database = CreateDatabase();
        var repository = new MongoForecastComparisonRepository(database);
        var location = $"comparison-test-{Guid.NewGuid():N}";
        var station = $"station-{Guid.NewGuid():N}";
        var revision = Guid.NewGuid();
        var incomplete = CreateSnapshot(location, station, 1, revision,
        [
            new ForecastObservationMatch(
                Guid.NewGuid(), [Guid.NewGuid()], "smhi-snow",
                location, station, 1,
                new DateTimeOffset(2026, 2, 9, 8, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 2, 10, 12, 0, 0, TimeSpan.Zero),
                null, 1, 5.0, 5.0)
        ]);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            repository.StageAsync(incomplete));

        Assert.Null(await repository.GetSnapshotAsync(
            location, station, WeatherDate, 1, revision));
    }

    private static ForecastComparisonSnapshot CreateSnapshot(
        string location, string station, int horizon, Guid revision,
        IReadOnlyList<ForecastObservationMatch> matches) => new(
            location,
            station,
            WeatherDate,
            horizon,
            revision,
            "1",
            new DateTimeOffset(2026, 2, 11, 8, 30, 0, TimeSpan.Zero),
            matches);

    private static ClarusMongoDatabase CreateDatabase()
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets<MongoForecastComparisonRepositoryTests>()
            .Build();

        return MongoDbTestDatabaseFactory.CreateDatabase(configuration);
    }
}
