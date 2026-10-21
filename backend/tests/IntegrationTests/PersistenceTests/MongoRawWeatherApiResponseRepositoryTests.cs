using Clarus.Domain.DataCollection;
using Clarus.Infrastructure.Persistence.MongoDb;
using Clarus.Infrastructure.Persistence.MongoDb.Documents;
using Clarus.Infrastructure.Persistence.MongoDb.Repositories;
using Microsoft.Extensions.Configuration;
using MongoDB.Driver;

namespace Clarus.IntegrationTests.PersistenceTests;

// Verifierar rådatans hela lagringsflöde mot den separata testdatabasen
public class MongoRawWeatherApiResponseRepositoryTests
{
    private const double MalmoLatitude = 55.6050;
    private const double MalmoLongitude = 13.0038;

    [Fact]
    public async Task Repository_CanSaveAndReadRawWeatherApiResponses()
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets<MongoRawWeatherApiResponseRepositoryTests>()
            .Build();

        var database = MongoDbTestDatabaseFactory.CreateDatabase(
            configuration);

        var repository = new MongoRawWeatherApiResponseRepository(database);
        var indexInitializer = new MongoDbIndexInitializer(database);

        await indexInitializer.InitializeAsync();

        // Unik källnyckel håller testkörningarnas dokument åtskilda
        var sourceKey = $"integration-test-{Guid.NewGuid():N}";

        var firstRetrievedAtUtc =
            new DateTimeOffset(2026, 10, 9, 12, 0, 0, TimeSpan.Zero);

        var secondRetrievedAtUtc =
            new DateTimeOffset(2026, 10, 9, 12, 5, 0, TimeSpan.Zero);

        var firstResponse = new RawWeatherApiResponse(
            sourceKey,
            MalmoLatitude,
            MalmoLongitude,
            new Uri("https://example.com/forecast/first"),
            firstRetrievedAtUtc,
            """{"forecast":"first"}""");

        var secondResponse = new RawWeatherApiResponse(
            sourceKey,
            MalmoLatitude,
            MalmoLongitude,
            new Uri("https://example.com/forecast/second"),
            secondRetrievedAtUtc,
            """{"forecast":"second"}""");

        var collection =
            database.GetCollection<RawWeatherApiResponseDocument>(
                RawWeatherApiResponseDocument.CollectionName);

        try
        {
            await repository.SaveAsync(firstResponse);
            await repository.SaveAsync(secondResponse);

            var savedById = await repository.GetByIdAsync(firstResponse.Id);

            Assert.NotNull(savedById);
            Assert.Equal(firstResponse.Id, savedById.Id);
            Assert.Equal(firstResponse.SourceKey, savedById.SourceKey);
            Assert.Equal(
                firstResponse.RequestedLatitude,
                savedById.RequestedLatitude);
            Assert.Equal(
                firstResponse.RequestedLongitude,
                savedById.RequestedLongitude);
            Assert.Equal(firstResponse.RequestUri, savedById.RequestUri);
            Assert.Equal(
                firstResponse.RetrievedAtUtc,
                savedById.RetrievedAtUtc);
            Assert.Equal(firstResponse.RawJson, savedById.RawJson);

            var latest = await repository.GetLatestAsync(
                sourceKey,
                MalmoLatitude,
                MalmoLongitude);

            Assert.NotNull(latest);
            Assert.Equal(secondResponse.Id, latest.Id);
            Assert.Equal(secondResponse.RawJson, latest.RawJson);

            var history = await repository.GetHistoryAsync(
                sourceKey,
                MalmoLatitude,
                MalmoLongitude,
                firstRetrievedAtUtc.AddMinutes(-1),
                secondRetrievedAtUtc.AddMinutes(1));

            Assert.Equal(2, history.Count);
            Assert.Equal(firstResponse.Id, history[0].Id);
            Assert.Equal(secondResponse.Id, history[1].Id);
        }
        finally
        {
            // Rensar testdokumenten efter körningen
            await collection.DeleteManyAsync(
                document => document.SourceKey == sourceKey);
        }
    }
}
