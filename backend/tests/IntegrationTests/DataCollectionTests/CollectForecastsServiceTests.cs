using System.Text.Json;
using Clarus.Application.DataCollection;
using Clarus.Infrastructure.Persistence.MongoDb;
using Clarus.Infrastructure.Persistence.MongoDb.Documents;
using Clarus.Infrastructure.Persistence.MongoDb.Repositories;
using Clarus.Infrastructure.WeatherApis.Smhi;
using Microsoft.Extensions.Configuration;
using MongoDB.Driver;

namespace Clarus.IntegrationTests.DataCollectionTests;

// Verifierar hela prognosinsamlingen mot SMHI och MongoDB Atlas
public class CollectForecastsServiceTests
{
    private const double MalmoLatitude = 55.6050;
    private const double MalmoLongitude = 13.0038;

    private const double HelsingborgLatitude = 56.0465;
    private const double HelsingborgLongitude = 12.6945;

    [Theory]
    [InlineData(MalmoLatitude, MalmoLongitude)]
    [InlineData(HelsingborgLatitude, HelsingborgLongitude)]
    public async Task CollectAsync_ForLocation_SavesRawResponseAndCompleteSnapshot(
        double latitude,
        double longitude)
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

        var rawRepository =
            new MongoRawWeatherApiResponseRepository(database);

        var forecastRepository =
            new MongoForecastRepository(database);

        await new MongoDbIndexInitializer(database).InitializeAsync();

        using var httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(30)
        };

        var smhiClient = new SmhiForecastClient(httpClient);
        var mapper = new SmhiForecastMapper();

        var service = new CollectForecastsService(
            smhiClient,
            rawRepository,
            mapper,
            forecastRepository);

        var rawCollection =
            database.GetCollection<RawWeatherApiResponseDocument>(
                RawWeatherApiResponseDocument.CollectionName);

        var snapshotCollection =
            database.GetCollection<ForecastSnapshotDocument>(
                ForecastSnapshotDocument.CollectionName);

        Guid? savedRawId = null;

        try
        {
            // Hämtar en riktig prognos och sparar båda dokumenttyperna
            var result = await service.CollectAsync(
                latitude,
                longitude);

            savedRawId = result.Id;

            Assert.NotEqual(Guid.Empty, result.Id);
            Assert.Equal("smhi-snow", result.SourceKey);
            Assert.Equal(latitude, result.RequestedLatitude);
            Assert.Equal(longitude, result.RequestedLongitude);
            Assert.False(string.IsNullOrWhiteSpace(result.RawJson));

            // Verifierar det oförändrade råsvaret
            var savedRaw = await rawRepository.GetByIdAsync(
                result.Id);

            Assert.NotNull(savedRaw);
            Assert.Equal(result.Id, savedRaw.Id);
            Assert.Equal(result.SourceKey, savedRaw.SourceKey);
            Assert.Equal(result.RawJson, savedRaw.RawJson);
            Assert.Equal(result.RequestUri, savedRaw.RequestUri);

            Assert.Equal(
                latitude,
                savedRaw.RequestedLatitude);

            Assert.Equal(
                longitude,
                savedRaw.RequestedLongitude);

            // MongoDB lagrar datum med millisekunders precision
            Assert.True(
                (result.RetrievedAtUtc - savedRaw.RetrievedAtUtc)
                    .Duration() < TimeSpan.FromMilliseconds(1));

            // Hämtar snapshotet via kopplingen till råsvaret
            var snapshot =
                await forecastRepository.GetByRawResponseIdAsync(
                    result.Id);

            Assert.NotNull(snapshot);
            Assert.NotEqual(Guid.Empty, snapshot.Id);
            Assert.Equal(result.Id, snapshot.RawWeatherApiResponseId);
            Assert.Equal(result.SourceKey, snapshot.SourceKey);

            Assert.Equal(
                latitude,
                snapshot.RequestedCoordinate.Latitude);

            Assert.Equal(
                longitude,
                snapshot.RequestedCoordinate.Longitude);

            Assert.True(
                (savedRaw.RetrievedAtUtc - snapshot.RetrievedAtUtc)
                    .Duration() < TimeSpan.FromMilliseconds(1));

            // Kontrollerar att snapshotet även går att hämta via sitt id
            var savedById = await forecastRepository.GetByIdAsync(
                snapshot.Id);

            Assert.NotNull(savedById);
            Assert.Equal(snapshot.Id, savedById.Id);
            Assert.Equal(
                result.Id,
                savedById.RawWeatherApiResponseId);

            // Jämför snapshotet med det verkliga JSON-svaret
            var forecast = JsonSerializer.Deserialize<SmhiForecastResponse>(
                savedRaw.RawJson);

            Assert.NotNull(forecast);
            Assert.NotEmpty(forecast.TimeSeries);

            Assert.Equal(
                forecast.CreatedTime,
                snapshot.ForecastCreatedAtUtc);

            Assert.Equal(
                forecast.ReferenceTime,
                snapshot.ForecastReferenceTimeUtc);

            Assert.Equal(
                forecast.Geometry.Coordinates[1],
                snapshot.ForecastCoordinate.Latitude);

            Assert.Equal(
                forecast.Geometry.Coordinates[0],
                snapshot.ForecastCoordinate.Longitude);

            Assert.Equal(
                forecast.TimeSeries.Length,
                snapshot.Values.Count);

            // Varje prognostidpunkt ska ha samma tider och vädervärden
            for (var i = 0; i < forecast.TimeSeries.Length; i++)
            {
                var expected = forecast.TimeSeries[i];
                var actual = snapshot.Values[i];

                Assert.Equal(expected.Time, actual.ValidAtUtc);

                Assert.Equal(
                    expected.IntervalParametersStartTime,
                    actual.PrecipitationIntervalStartUtc);

                Assert.Equal(
                    expected.Data.AirTemperature,
                    actual.TemperatureCelsius);

                Assert.Equal(
                    expected.Data.WindSpeed,
                    actual.WindSpeedMetersPerSecond);

                Assert.Equal(
                    expected.Data.PrecipitationAmountMeanDeterministic,
                    actual.PrecipitationMillimeters);
            }

            // Snapshotet ska omfatta minst sju prognosdygn
            var forecastSpan =
                snapshot.Values[^1].ValidAtUtc -
                snapshot.Values[0].ValidAtUtc;

            Assert.True(
                forecastSpan >= TimeSpan.FromDays(7),
                $"Expected at least 7 forecast days, but received {forecastSpan.TotalDays:F1}.");
        }
        finally
        {
            // Tar bort testdokumenten efter en genomförd insamling
            if (savedRawId is Guid rawId)
            {
                await snapshotCollection.DeleteManyAsync(
                    document =>
                        document.RawWeatherApiResponseId == rawId);

                await rawCollection.DeleteOneAsync(
                    document => document.Id == rawId);
            }
        }
    }
}
