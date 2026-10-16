using System.Net;
using System.Text.Json;
using Clarus.Application.DataCollection;
using Clarus.Domain.DataCollection;
using Clarus.Infrastructure.Persistence.MongoDb;
using Clarus.Infrastructure.Persistence.MongoDb.Documents;
using Clarus.Infrastructure.Persistence.MongoDb.Repositories;
using Clarus.Infrastructure.WeatherApis.MetNorway;
using Microsoft.Extensions.Configuration;
using MongoDB.Driver;

namespace Clarus.IntegrationTests.DataCollectionTests;

// Verifierar verkliga MET-svar och lagringen i MongoDB Atlas
public class MetNorwayIntegrationTests
{
    [Theory]
    [InlineData(55.6050, 13.0038)]
    [InlineData(56.0465, 12.6945)]
    public async Task LiveForecast_ForLocation_SavesCompleteData(
        double latitude,
        double longitude)
    {
        var configuration = GetConfiguration();

        var userAgent = configuration["MetNorway:UserAgent"]
            ?? throw new InvalidOperationException(
                "MET Norway User-Agent is missing from integration test User Secrets.");

        using var handler = new HttpClientHandler
        {
            AutomaticDecompression =
                DecompressionMethods.GZip |
                DecompressionMethods.Deflate
        };

        using var httpClient = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(30)
        };

        httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(
            userAgent);

        var client = new MetNorwayForecastClient(httpClient);

        // Ett verkligt API-anrop per ort
        var apiResult = await client.GetForecastAsync(
            latitude,
            longitude);

        Assert.Equal("met-norway", apiResult.SourceKey);
        Assert.Equal(latitude, apiResult.RequestedLatitude);
        Assert.Equal(longitude, apiResult.RequestedLongitude);
        Assert.Equal("https", apiResult.RequestUri.Scheme);
        Assert.Contains(
            userAgent,
            httpClient.DefaultRequestHeaders.UserAgent.ToString());

        Assert.True(
            apiResult.ExpiresAtUtc.HasValue,
            "MET response is missing the Expires header.");

        Assert.True(
            apiResult.LastModifiedAtUtc.HasValue,
            "MET response is missing the Last-Modified header.");

        var forecast = JsonSerializer
            .Deserialize<MetNorwayForecastResponse>(
                apiResult.RawJson);

        Assert.NotNull(forecast);
        Assert.Equal("Feature", forecast.Type);
        Assert.NotNull(forecast.Properties?.Meta?.UpdatedAt);

        var timeSeries = Assert.IsType<
            MetNorwayForecastTimeSeriesEntry[]>(
                forecast.Properties?.TimeSeries);

        Assert.True(timeSeries.Length >= 2);

        var forecastSpan =
            timeSeries[^1].Time!.Value -
            timeSeries[0].Time!.Value;

        Assert.True(
            forecastSpan >= TimeSpan.FromDays(7),
            $"Expected at least seven forecast days, got {forecastSpan.TotalDays:F1}.");

        var mapper = new MetNorwayForecastMapper();

        // Kontrollerar mappningen innan databasen ändras
        var probe = new RawWeatherApiResponse(
            apiResult.SourceKey,
            latitude,
            longitude,
            apiResult.RequestUri,
            apiResult.RetrievedAtUtc,
            apiResult.RawJson,
            apiResult.ExpiresAtUtc,
            apiResult.LastModifiedAtUtc);

        var mappedSnapshot = mapper.Map(probe);

        Assert.Equal(timeSeries.Length, mappedSnapshot.Values.Count);

        for (var i = 0; i < timeSeries.Length; i++)
        {
            var expected = timeSeries[i];
            var actual = mappedSnapshot.Values[i];

            Assert.Equal(expected.Time, actual.ValidAtUtc);

            Assert.Equal(
                expected.Data?.Instant?.Details?.AirTemperature,
                actual.TemperatureCelsius);

            Assert.Equal(
                expected.Data?.Instant?.Details?.WindSpeed,
                actual.WindSpeedMetersPerSecond);

            if (i == 0)
            {
                Assert.Null(actual.PrecipitationMillimeters);
                Assert.Null(actual.PrecipitationIntervalStartUtc);
                continue;
            }

            var previous = timeSeries[i - 1];

            var interval =
                expected.Time!.Value - previous.Time!.Value;

            double? expectedPrecipitation =
                interval == TimeSpan.FromHours(1)
                    ? previous.Data?.Next1Hours?.Details?.PrecipitationAmount
                    : interval == TimeSpan.FromHours(6)
                        ? previous.Data?.Next6Hours?.Details?.PrecipitationAmount
                        : null;

            // Nederbörden ska tillhöra rätt intervall utan dubblering
            Assert.Equal(
                expectedPrecipitation,
                actual.PrecipitationMillimeters);

            Assert.Equal(
                expectedPrecipitation.HasValue ? previous.Time : null,
                actual.PrecipitationIntervalStartUtc);
        }

        var database = CreateDatabase(configuration);

        var rawRepository =
            new MongoRawWeatherApiResponseRepository(database);

        var forecastRepository =
            new MongoForecastRepository(database);

        await new MongoDbIndexInitializer(database)
            .InitializeAsync();

        var service = new CollectForecastsService(
            client,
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
            // Sparar det redan hämtade svaret utan ytterligare HTTP-anrop
            var saved = await service.SaveResultAsync(apiResult);

            savedRawId = saved.Id;

            var rawFromMongo = await rawRepository.GetByIdAsync(
                saved.Id);

            Assert.NotNull(rawFromMongo);
            Assert.Equal(apiResult.RawJson, rawFromMongo.RawJson);
            Assert.Equal(apiResult.RequestUri, rawFromMongo.RequestUri);
            Assert.Equal(apiResult.ExpiresAtUtc, rawFromMongo.ExpiresAtUtc);
            Assert.Equal(
                apiResult.LastModifiedAtUtc,
                rawFromMongo.LastModifiedAtUtc);

            // MongoDB lagrar datum med millisekunders precision
            Assert.True(
                (saved.RetrievedAtUtc - rawFromMongo.RetrievedAtUtc)
                    .Duration() < TimeSpan.FromMilliseconds(1));

            var snapshot =
                await forecastRepository.GetByRawResponseIdAsync(
                    saved.Id);

            Assert.NotNull(snapshot);
            Assert.Equal("met-norway", snapshot.SourceKey);
            Assert.Equal(saved.Id, snapshot.RawWeatherApiResponseId);
            Assert.Equal(timeSeries.Length, snapshot.Values.Count);

            Assert.Equal(
                latitude,
                snapshot.RequestedCoordinate.Latitude);

            Assert.Equal(
                longitude,
                snapshot.RequestedCoordinate.Longitude);

            Assert.Null(snapshot.ForecastCreatedAtUtc);
            Assert.Null(snapshot.ForecastReferenceTimeUtc);

            // Verifierar att samtliga mappade värden överlever lagringen
            for (var i = 0; i < mappedSnapshot.Values.Count; i++)
            {
                var expected = mappedSnapshot.Values[i];
                var actual = snapshot.Values[i];

                Assert.Equal(expected.ValidAtUtc, actual.ValidAtUtc);
                Assert.Equal(
                    expected.PrecipitationIntervalStartUtc,
                    actual.PrecipitationIntervalStartUtc);
                Assert.Equal(
                    expected.TemperatureCelsius,
                    actual.TemperatureCelsius);
                Assert.Equal(
                    expected.WindSpeedMetersPerSecond,
                    actual.WindSpeedMetersPerSecond);
                Assert.Equal(
                    expected.PrecipitationMillimeters,
                    actual.PrecipitationMillimeters);
            }

            var byId = await forecastRepository.GetByIdAsync(
                snapshot.Id);

            Assert.NotNull(byId);
            Assert.Equal(snapshot.Id, byId.Id);
        }
        finally
        {
            // Tar bort enbart dokumenten som skapades av testet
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

    [Fact]
    public async Task CacheMetadata_SurvivesMongoRoundTripAndUpdate()
    {
        var configuration = GetConfiguration();
        var database = CreateDatabase(configuration);

        var repository =
            new MongoRawWeatherApiResponseRepository(database);

        var collection =
            database.GetCollection<RawWeatherApiResponseDocument>(
                RawWeatherApiResponseDocument.CollectionName);

        var id = Guid.NewGuid();
        var sourceKey = $"met-cache-test-{id:N}";

        var retrievedAt = new DateTimeOffset(
            2026, 10, 15, 6, 30, 0, TimeSpan.Zero);

        var lastModified = new DateTimeOffset(
            2026, 10, 15, 5, 0, 0, TimeSpan.Zero);

        var originalExpires = new DateTimeOffset(
            2026, 10, 15, 8, 0, 0, TimeSpan.Zero);

        var extendedExpires = originalExpires.AddHours(2);

        var raw = new RawWeatherApiResponse(
            id,
            sourceKey,
            55.6050,
            13.0038,
            new Uri("https://api.met.no/weatherapi/locationforecast/2.0/compact?lat=55.605&lon=13.0038"),
            retrievedAt,
            """{"test":"cached-forecast"}""",
            originalExpires,
            lastModified);

        try
        {
            await repository.SaveAsync(raw);

            var loaded = await repository.GetLatestAsync(
                sourceKey,
                55.6050,
                13.0038);

            Assert.NotNull(loaded);
            Assert.Equal(id, loaded.Id);
            Assert.Equal(originalExpires, loaded.ExpiresAtUtc);
            Assert.Equal(lastModified, loaded.LastModifiedAtUtc);

            // Simulerar att ett 304-svar förlänger giltighetstiden
            await repository.UpdateExpiresAtUtcAsync(
                id,
                extendedExpires);

            var updated = await repository.GetByIdAsync(id);

            Assert.NotNull(updated);
            Assert.Equal(extendedExpires, updated.ExpiresAtUtc);
            Assert.Equal(lastModified, updated.LastModifiedAtUtc);
            Assert.Equal(raw.RawJson, updated.RawJson);
            Assert.Equal(retrievedAt, updated.RetrievedAtUtc);

            var history = await repository.GetHistoryAsync(
                sourceKey,
                55.6050,
                13.0038,
                retrievedAt.AddMinutes(-1),
                retrievedAt.AddMinutes(1));

            // Cacheuppdateringen får inte skapa en extra rådatapost
            Assert.Single(history);
            Assert.Equal(id, history[0].Id);
        }
        finally
        {
            // Raderar endast den unika testposten
            await collection.DeleteOneAsync(
                document => document.Id == id);
        }
    }

    private static IConfiguration GetConfiguration()
    {
        return new ConfigurationBuilder()
            .AddUserSecrets<MetNorwayIntegrationTests>()
            .Build();
    }

    private static ClarusMongoDatabase CreateDatabase(
        IConfiguration configuration)
    {
        var options = new MongoDbOptions
        {
            ConnectionString = configuration["MongoDb:ConnectionString"]
                ?? throw new InvalidOperationException(
                    "MongoDB connection string is missing from integration test User Secrets."),

            DatabaseName = configuration["MongoDb:DatabaseName"]
                ?? throw new InvalidOperationException(
                    "MongoDB database name is missing from integration test User Secrets.")
        };

        return new ClarusMongoDatabase(options);
    }
}
