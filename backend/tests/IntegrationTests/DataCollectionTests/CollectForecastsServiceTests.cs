
using Clarus.Application.DataCollection;
using Clarus.Infrastructure.Persistence.MongoDb;
using Clarus.Infrastructure.Persistence.MongoDb.Documents;
using Clarus.Infrastructure.Persistence.MongoDb.Repositories;
using Clarus.Infrastructure.WeatherApis.Smhi;
using Microsoft.Extensions.Configuration;
using MongoDB.Driver;

namespace Clarus.IntegrationTests.DataCollectionTests;

// Verifierar hela insamlingskedjan mot SMHI och MongoDB Atlas
public class CollectForecastsServiceTests
{
    private const double MalmoLatitude = 55.6050;
    private const double MalmoLongitude = 13.0038;

    [Fact]
    public async Task CollectAsync_ForMalmo_SavesAndReadsRealSmhiForecast()
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets<CollectForecastsServiceTests>()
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

        var database = new ClarusMongoDatabase(options);
        var repository = new MongoRawWeatherApiResponseRepository(database);

        var indexInitializer = new MongoDbIndexInitializer(database);
        await indexInitializer.InitializeAsync();

        using var httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(30)
        };

        var smhiClient = new SmhiForecastClient(httpClient);

        var service = new CollectForecastsService(
            smhiClient,
            repository);

        var collection =
            database.GetCollection<RawWeatherApiResponseDocument>(
                RawWeatherApiResponseDocument.CollectionName);

        Guid? savedId = null;

        try
        {
            // Hämtar en verklig prognos och sparar hela råsvaret
            var result = await service.CollectAsync(
                MalmoLatitude,
                MalmoLongitude);

            savedId = result.Id;

            Assert.NotEqual(Guid.Empty, result.Id);
            Assert.Equal("smhi-snow", result.SourceKey);
            Assert.Equal(MalmoLatitude, result.RequestedLatitude);
            Assert.Equal(MalmoLongitude, result.RequestedLongitude);
            Assert.False(string.IsNullOrWhiteSpace(result.RawJson));
            Assert.True(result.RetrievedAtUtc <= DateTimeOffset.UtcNow);

            // Kontrollerar att dokumentet verkligen finns i Atlas
            var savedResponse = await repository.GetByIdAsync(result.Id);

            Assert.NotNull(savedResponse);
            Assert.Equal(result.Id, savedResponse.Id);
            Assert.Equal(result.SourceKey, savedResponse.SourceKey);
            Assert.Equal(
                result.RequestedLatitude,
                savedResponse.RequestedLatitude);
            Assert.Equal(
                result.RequestedLongitude,
                savedResponse.RequestedLongitude);
            Assert.Equal(result.RequestUri, savedResponse.RequestUri);

            // MongoDB lagrar tidsstämplar med millisekunders precision
            Assert.True(
                (result.RetrievedAtUtc - savedResponse.RetrievedAtUtc)
                    .Duration() < TimeSpan.FromMilliseconds(1));

            Assert.Equal(result.RawJson, savedResponse.RawJson);
        }
        finally
        {
            // Tar bort testposten så att den inte blandas med produktionshistoriken
            if (savedId.HasValue)
            {
                await collection.DeleteOneAsync(
                    document => document.Id == savedId.Value);
            }
        }
    }
}
