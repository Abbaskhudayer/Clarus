using Clarus.Application.Evaluation;
using Clarus.Application.Models;
using Clarus.Infrastructure.Persistence.MongoDb;
using Clarus.Infrastructure.Persistence.MongoDb.Documents;
using Clarus.Infrastructure.Persistence.MongoDb.Repositories;
using Microsoft.Extensions.Configuration;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Clarus.IntegrationTests.PersistenceTests;

public class MongoForecastAccuracyRepositoryTests
{
    private static readonly DateOnly WindowEndDate = new(2026, 2, 10);

    [Fact]
    public async Task Cleanup_PreservesCurrentAndPreviousContextsAndRemovesOldRevisions()
    {
        var database = CreateDatabase();
        var repository = new MongoForecastAccuracyRepository(database);
        var comparisonRepository = new MongoForecastComparisonRepository(database);
        var collection = database.GetCollection<ForecastAccuracyDocument>(
            ForecastAccuracyDocument.CollectionName);
        var comparisonCollection = database.GetCollection<ForecastComparisonDocument>(
            ForecastComparisonDocument.CollectionName);
        var location = $"cleanup-test-{Guid.NewGuid():N}";
        var station = $"station-{Guid.NewGuid():N}";
        var today = new DateOnly(2026, 11, 29);
        var previousDay = today.AddDays(-1);
        var oldTime = new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.Zero);
        var contexts = new[] { "ranking", "history-7", "history-14",
            "history-21", "history-30" };

        try
        {
            await new MongoDbIndexInitializer(database).InitializeAsync();
            var legacy = CreateSnapshot(location, station, Guid.NewGuid());
            await repository.StageAsync(legacy);
            var oldPublication = new EvaluationPublication(
                location, station, Guid.NewGuid(), "1",
                new Dictionary<DateOnly, Guid>
                { [WindowEndDate] = legacy.Revision },
                new Dictionary<DateOnly, Guid>());
            Assert.True(await repository.PublishAsync(oldPublication, null));

            var current = new Dictionary<string, Guid>();
            var previous = new Dictionary<string, Guid>();
            foreach (var context in contexts)
            {
                foreach (var (date, map) in new[]
                {
                    (today, current), (previousDay, previous)
                })
                {
                    var days = context == "ranking" ? 1 :
                        int.Parse(context.AsSpan("history-".Length));
                    var results = Enumerable.Range(0, days)
                        .SelectMany(offset =>
                            new ForecastAccuracyScoringService().Calculate(
                                [], location, station, date.AddDays(-offset)))
                        .ToArray();
                    var revision = Guid.NewGuid();
                    await repository.StageAsync(new ForecastAccuracySnapshot(
                        location, station, date, revision, "2",
                        oldTime, results) { Context = context });
                    map[$"{context}:{date:yyyy-MM-dd}"] = revision;
                }
            }

            var orphan = new ForecastAccuracySnapshot(
                location, station, today.AddDays(-2), Guid.NewGuid(), "2",
                oldTime, new ForecastAccuracyScoringService().Calculate(
                    [], location, station, today.AddDays(-2)))
            { Context = "ranking" };
            await repository.StageAsync(orphan);

            var publishedComparisonRevision = Guid.NewGuid();
            foreach (var horizon in Enumerable.Range(1, 7))
            {
                await comparisonRepository.StageAsync(new ForecastComparisonSnapshot(
                    location, station, today, horizon,
                    publishedComparisonRevision, "2", oldTime, []));
            }
            var orphanComparisonRevision = Guid.NewGuid();
            await comparisonRepository.StageAsync(new ForecastComparisonSnapshot(
                location, station, today, 1,
                orphanComparisonRevision, "2", oldTime, []));
            var recentStage = Guid.NewGuid();
            await comparisonRepository.StageAsync(new ForecastComparisonSnapshot(
                location, station, today, 1,
                recentStage, "2", oldTime.AddDays(4), []));

            var firstV2 = new EvaluationPublication(
                location, station, Guid.NewGuid(), "2",
                new Dictionary<DateOnly, Guid>(),
                new Dictionary<DateOnly, Guid>
                { [today] = publishedComparisonRevision })
            {
                ContextRevisions = previous
            };
            Assert.True(await repository.PublishAsync(
                firstV2, oldPublication.Revision));
            var rawDocuments = database.GetCollection<BsonDocument>(
                ForecastAccuracyDocument.CollectionName);
            var legacyId = $"publication:{location.Length}:{location}:{station}";
            var legacyMarker = await rawDocuments.Find(
                Builders<BsonDocument>.Filter.Eq("_id", legacyId)).SingleAsync();
            Assert.Equal("1", legacyMarker["methodVersion"].AsString);
            Assert.False(legacyMarker.Contains("contextRevisions"));
            Assert.False(legacyMarker.Contains("previousContextRevisions"));
            Assert.NotNull(await rawDocuments.Find(
                Builders<BsonDocument>.Filter.Eq("_id",
                    $"publication-v2:{location.Length}:{location}:{station}"))
                .SingleAsync());

            var publication = new EvaluationPublication(
                location, station, Guid.NewGuid(), "2",
                new Dictionary<DateOnly, Guid>(),
                new Dictionary<DateOnly, Guid>
                { [today] = publishedComparisonRevision })
            {
                ContextRevisions = current,
                PreviousContextRevisions = previous
            };
            Assert.True(await repository.PublishAsync(
                publication, firstV2.Revision));

            var tomorrow = today.AddDays(1);
            var next = new Dictionary<string, Guid>();
            foreach (var context in contexts)
            {
                var days = context == "ranking" ? 1 :
                    int.Parse(context.AsSpan("history-".Length));
                var results = Enumerable.Range(0, days)
                    .SelectMany(offset =>
                        new ForecastAccuracyScoringService().Calculate(
                            [], location, station, tomorrow.AddDays(-offset)))
                    .ToArray();
                var revision = Guid.NewGuid();
                await repository.StageAsync(new ForecastAccuracySnapshot(
                    location, station, tomorrow, revision, "2",
                    oldTime, results) { Context = context });
                next[$"{context}:{tomorrow:yyyy-MM-dd}"] = revision;
            }
            var replacement = publication with
            {
                Revision = Guid.NewGuid(),
                ContextRevisions = next,
                PreviousContextRevisions = current
            };
            Assert.True(await repository.PublishAsync(
                replacement, publication.Revision));

            var beforeCleanup = await repository.GetSnapshotsAsync(
                location, station,
                new Dictionary<DateOnly, Guid>
                { [previousDay] = previous[$"ranking:{previousDay:yyyy-MM-dd}"] });
            Assert.Single(beforeCleanup);

            var replacedAt = new DateTimeOffset(
                2026, 11, 30, 8, 0, 0, TimeSpan.Zero);
            await repository.CleanupAsync(replacement, replacedAt);

            Assert.Equal(17, await collection.CountDocumentsAsync(x =>
                x.LocationName == location &&
                x.DocumentType == ForecastAccuracyDocument.ResultType));
            Assert.Single(await repository.GetSnapshotsAsync(location, station,
                new Dictionary<DateOnly, Guid>
                { [WindowEndDate] = legacy.Revision }));
            Assert.Single(await repository.GetSnapshotsAsync(location, station,
                new Dictionary<DateOnly, Guid>
                { [orphan.WindowEndDate] = orphan.Revision }));
            Assert.Single(await repository.GetSnapshotsAsync(location, station,
                new Dictionary<DateOnly, Guid>
                { [previousDay] = previous[$"ranking:{previousDay:yyyy-MM-dd}"] }));
            Assert.Equal(9, await comparisonCollection.CountDocumentsAsync(x =>
                x.LocationName == location));
            Assert.NotNull(await comparisonRepository.GetSnapshotAsync(
                location, station, today, 1, orphanComparisonRevision));
            Assert.NotNull(await comparisonRepository.GetSnapshotAsync(
                location, station, today, 1, recentStage));
            Assert.NotNull(await comparisonRepository.GetSnapshotAsync(
                location, station, today, 1, publishedComparisonRevision));
            await repository.CleanupAsync(replacement, replacedAt.AddDays(9));
            Assert.Single(await repository.GetSnapshotsAsync(location, station,
                new Dictionary<DateOnly, Guid>
                { [previousDay] = previous[$"ranking:{previousDay:yyyy-MM-dd}"] }));
            await repository.CleanupAsync(replacement,
                replacedAt.AddDays(10).AddMinutes(1));
            Assert.Equal(11, await collection.CountDocumentsAsync(x =>
                x.LocationName == location &&
                x.DocumentType == ForecastAccuracyDocument.ResultType));
            Assert.Empty(await repository.GetSnapshotsAsync(location, station,
                new Dictionary<DateOnly, Guid>
                { [previousDay] = previous[$"ranking:{previousDay:yyyy-MM-dd}"] }));
            Assert.Single(await repository.GetSnapshotsAsync(location, station,
                new Dictionary<DateOnly, Guid>
                { [today] = current[$"ranking:{today:yyyy-MM-dd}"] }));
            Assert.Single(await repository.GetSnapshotsAsync(location, station,
                new Dictionary<DateOnly, Guid>
                { [tomorrow] = next[$"ranking:{tomorrow:yyyy-MM-dd}"] }));
            Assert.Equal(7, await comparisonCollection.CountDocumentsAsync(x =>
                x.LocationName == location));
            Assert.Equal(replacement.Revision,
                (await repository.GetPublicationAsync(location, station))!.Revision);

            var reader = new PublishedEvaluationReader(repository,
                comparisonRepository, TimeProvider.System,
                TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm"));
            var contenderA = replacement with
            {
                Revision = Guid.NewGuid(),
                PreviousContextRevisions = replacement.ContextRevisions
            };
            var contenderB = contenderA with { Revision = Guid.NewGuid() };
            var reads = Enumerable.Range(0, 20).Select(_ =>
                reader.GetAccuracyAsync(location, station, tomorrow,
                    CancellationToken.None)).ToArray();
            var writes = new[]
            {
                repository.PublishAsync(contenderA, replacement.Revision),
                repository.PublishAsync(contenderB, replacement.Revision)
            };
            var concurrentCleanup = repository.CleanupAsync(
                replacement, replacedAt.AddDays(11));
            await Task.WhenAll(reads.Cast<Task>()
                .Concat(writes).Append(concurrentCleanup));
            Assert.All(reads, task => Assert.NotNull(task.Result));
            Assert.Equal(1, writes.Count(task => task.Result));
            var winner = await repository.GetPublicationAsync(location, station);
            Assert.Contains(winner!.Revision,
                new[] { contenderA.Revision, contenderB.Revision });
        }
        finally
        {
            await collection.DeleteManyAsync(x => x.LocationName == location);
            await comparisonCollection.DeleteManyAsync(x => x.LocationName == location);
        }
    }

    [Fact]
    public async Task Repository_PreservesCompleteAccuracyAndPublishesAtomically()
    {
        var database = CreateDatabase();
        var repository = new MongoForecastAccuracyRepository(database);
        var resultCollection = database.GetCollection<ForecastAccuracyDocument>(
            ForecastAccuracyDocument.CollectionName);
        var publicationCollection = database.GetCollection<EvaluationPublicationDocument>(
            ForecastAccuracyDocument.CollectionName);
        var location = $"accuracy-test-{Guid.NewGuid():N}";
        var station = $"station-{Guid.NewGuid():N}";

        try
        {
            await new MongoDbIndexInitializer(database).InitializeAsync();

            var first = CreateSnapshot(location, station, Guid.NewGuid());
            await repository.StageAsync(first);
            await repository.StageAsync(first);

            var stored = await repository.GetSnapshotsAsync(
                location, station,
                new Dictionary<DateOnly, Guid> { [WindowEndDate] = first.Revision });

            Assert.Single(stored);
            Assert.Equal(21, stored[0].Results.Count);
            Assert.Equal("1", stored[0].MethodVersion);
            Assert.Equal(first.CalculatedAtUtc, stored[0].CalculatedAtUtc);
            Assert.All(stored[0].Results, result =>
            {
                Assert.Equal(WindowEndDate.AddDays(-29), result.FirstObservationDate);
                Assert.Equal(WindowEndDate, result.LastObservationDate);
                Assert.Null(result.TotalScore);
                Assert.NotNull(result.TotalScoreUnavailableReason);
                Assert.NotNull(result.Precipitation.AccuracyScoreUnavailableReason);
            });

            Assert.Equal(1, await resultCollection.CountDocumentsAsync(
                x => x.LocationName == location));

            var firstDocument = await resultCollection
                .Find(x => x.LocationName == location)
                .FirstAsync();

            await Assert.ThrowsAsync<MongoWriteException>(() =>
                resultCollection.InsertOneAsync(new ForecastAccuracyDocument
                {
                    Id = Guid.NewGuid(),
                    LocationName = firstDocument.LocationName,
                    StationId = firstDocument.StationId,
                    WindowEndDate = firstDocument.WindowEndDate,
                    Revision = firstDocument.Revision,
                    MethodVersion = firstDocument.MethodVersion,
                    CalculatedAtUtc = firstDocument.CalculatedAtUtc,
                    Results = firstDocument.Results
                }));

            var changedSameRevision = first with
            {
                CalculatedAtUtc = first.CalculatedAtUtc.AddMinutes(1)
            };

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                repository.StageAsync(changedSameRevision));

            var publication = new EvaluationPublication(
                location, station, Guid.NewGuid(), "1",
                new Dictionary<DateOnly, Guid> { [WindowEndDate] = first.Revision },
                new Dictionary<DateOnly, Guid>());

            Assert.True(await repository.PublishAsync(publication, null));
            Assert.Equal(first.Revision,
                (await repository.GetPublicationAsync(location, station))!
                    .AccuracyRevisions[WindowEndDate]);

            var missing = publication with
            {
                Revision = Guid.NewGuid(),
                AccuracyRevisions = new Dictionary<DateOnly, Guid>
                {
                    [WindowEndDate] = Guid.NewGuid()
                }
            };

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                repository.PublishAsync(missing, publication.Revision));

            Assert.Equal(publication.Revision,
                (await repository.GetPublicationAsync(location, station))!.Revision);

            await Assert.ThrowsAsync<ArgumentException>(() =>
                repository.PublishAsync(publication with
                {
                    Revision = Guid.NewGuid(),
                    MethodVersion = "2"
                }, publication.Revision));

            var second = CreateSnapshot(location, station, Guid.NewGuid());
            await repository.StageAsync(second);

            var updated = publication with
            {
                Revision = Guid.NewGuid(),
                AccuracyRevisions = new Dictionary<DateOnly, Guid>
                {
                    [WindowEndDate] = second.Revision
                }
            };

            Assert.True(await repository.PublishAsync(updated, publication.Revision));
            Assert.False(await repository.PublishAsync(
                updated with { Revision = Guid.NewGuid() }, publication.Revision));

            var oldSnapshot = await repository.GetSnapshotsAsync(
                location, station,
                new Dictionary<DateOnly, Guid> { [WindowEndDate] = first.Revision });

            Assert.Single(oldSnapshot);
            Assert.Equal(second.Revision,
                (await repository.GetPublicationAsync(location, station))!
                    .AccuracyRevisions[WindowEndDate]);

            using var indexes = await resultCollection.Indexes.ListAsync();
            var indexDocuments = await indexes.ToListAsync();
            Assert.Contains(indexDocuments, index =>
                index["name"] == "ux_location_station_windowEndDate_revision" &&
                index["unique"].AsBoolean);
        }
        finally
        {
            await resultCollection.DeleteManyAsync(x => x.LocationName == location);
            await publicationCollection.DeleteManyAsync(x => x.LocationName == location);
        }
    }

    [Fact]
    public async Task Stage_RejectsIncompleteAccuracyWithoutWriting()
    {
        var database = CreateDatabase();
        var repository = new MongoForecastAccuracyRepository(database);
        var location = $"accuracy-test-{Guid.NewGuid():N}";
        var station = $"station-{Guid.NewGuid():N}";
        var snapshot = CreateSnapshot(location, station, Guid.NewGuid());

        await Assert.ThrowsAsync<ArgumentException>(() => repository.StageAsync(
            snapshot with { Results = snapshot.Results.Take(20).ToArray() }));

        var stored = await repository.GetSnapshotsAsync(
            location, station,
            new Dictionary<DateOnly, Guid> { [WindowEndDate] = snapshot.Revision });

        Assert.Empty(stored);
    }

    [Fact]
    public async Task Repository_RoundTripsCalculatedScoresAndCounts()
    {
        var database = CreateDatabase();
        var repository = new MongoForecastAccuracyRepository(database);
        var collection = database.GetCollection<ForecastAccuracyDocument>(
            ForecastAccuracyDocument.CollectionName);
        var location = $"accuracy-test-{Guid.NewGuid():N}";
        var station = $"station-{Guid.NewGuid():N}";
        var revision = Guid.NewGuid();

        try
        {
            await new MongoDbIndexInitializer(database).InitializeAsync();

            var matches = new List<ForecastObservationMatch>();
            var dayStart = new DateTimeOffset(
                2026, 2, 10, 0, 0, 0, TimeSpan.Zero);

            for (var horizon = 1; horizon <= 7; horizon++)
            {
                for (var hour = 0; hour < 24; hour++)
                {
                    var start = dayStart.AddHours(hour);
                    foreach (var parameter in new[] { 1, 4, 7 })
                    {
                        var observationId = Guid.NewGuid();
                        var value = parameter == 7
                            ? hour % 2
                            : parameter == 1 ? 5.0 : 3.0;

                        foreach (var source in new[]
                            { "smhi-snow", "met-norway", "dwd-icon" })
                        {
                            matches.Add(new ForecastObservationMatch(
                                Guid.NewGuid(),
                                [observationId],
                                source,
                                location,
                                station,
                                parameter,
                                dayStart.AddDays(-7),
                                parameter == 7 ? start.AddHours(1) : start,
                                parameter == 7 ? start : null,
                                horizon,
                                value,
                                value));
                        }
                    }
                }
            }

            var scores = new ForecastAccuracyScoringService().Calculate(
                matches, location, station, WindowEndDate);

            await repository.StageAsync(new ForecastAccuracySnapshot(
                location, station, WindowEndDate, revision, "1",
                new DateTimeOffset(2026, 2, 11, 8, 30, 0, TimeSpan.Zero),
                scores));

            var stored = await repository.GetSnapshotsAsync(
                location, station,
                new Dictionary<DateOnly, Guid> { [WindowEndDate] = revision });

            Assert.Single(stored);
            Assert.All(stored[0].Results, result =>
            {
                Assert.Equal(10.0, result.TotalScore);
                Assert.Equal(24, result.Temperature.ComparisonCount);
                Assert.Equal(24, result.Wind.ComparisonCount);
                Assert.Equal(24, result.Precipitation.ComparisonCount);
                Assert.Equal(24, result.Precipitation.ComparedHours);
                Assert.Equal(12, result.Precipitation.TruePositiveCount);
                Assert.Equal(12, result.Precipitation.TrueNegativeCount);
                Assert.Equal(1.0, result.Precipitation.BalancedAccuracy);
            });
        }
        finally
        {
            await collection.DeleteManyAsync(x => x.LocationName == location);
        }
    }

    private static ForecastAccuracySnapshot CreateSnapshot(
        string location, string station, Guid revision) => new(
            location,
            station,
            WindowEndDate,
            revision,
            "1",
            new DateTimeOffset(2026, 2, 11, 8, 30, 0, TimeSpan.Zero),
            new ForecastAccuracyScoringService().Calculate(
                [], location, station, WindowEndDate));

    private static ClarusMongoDatabase CreateDatabase()
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets<MongoForecastAccuracyRepositoryTests>()
            .Build();

        return MongoDbTestDatabaseFactory.CreateDatabase(configuration);
    }
}
