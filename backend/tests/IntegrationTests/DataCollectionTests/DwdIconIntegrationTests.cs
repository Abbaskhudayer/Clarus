using System.Text.Json;
using Clarus.Application.DataCollection;
using Clarus.Domain.DataCollection;
using Clarus.Infrastructure.Persistence.MongoDb;
using Clarus.Infrastructure.Persistence.MongoDb.Documents;
using Clarus.Infrastructure.Persistence.MongoDb.Repositories;
using Clarus.Infrastructure.WeatherApis.OpenMeteo;
using Microsoft.Extensions.Configuration;
using MongoDB.Driver;

namespace Clarus.IntegrationTests.DataCollectionTests;

// Verifierar verkliga DWD ICON-svar och lagringen i MongoDB Atlas
public class DwdIconIntegrationTests
{
    [Theory]
    [InlineData(55.6050, 13.0038)]
    [InlineData(56.0465, 12.6945)]
    public async Task LiveForecast_ForLocation_SavesCompleteData(
        double latitude,
        double longitude)
    {
        var configuration = GetConfiguration();

        using var httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(60)
        };

        var client = new DwdIconForecastClient(httpClient);

        // Ett verkligt API-anrop per ort
        var apiResult = await client.GetForecastAsync(
            latitude,
            longitude);

        Assert.Equal("dwd-icon", apiResult.SourceKey);
        Assert.Equal(latitude, apiResult.RequestedLatitude);
        Assert.Equal(longitude, apiResult.RequestedLongitude);
        Assert.Equal("https", apiResult.RequestUri.Scheme);
        Assert.Equal("api.open-meteo.com", apiResult.RequestUri.Host);

        Assert.Contains(
            "forecast_days=8",
            apiResult.RequestUri.Query);

        Assert.Contains(
            "wind_speed_unit=ms",
            apiResult.RequestUri.Query);

        Assert.Contains(
            "timeformat=unixtime",
            apiResult.RequestUri.Query);

        var forecast = JsonSerializer
            .Deserialize<DwdIconForecastResponse>(
                apiResult.RawJson);

        Assert.NotNull(forecast);
        Assert.Equal("Europe/Stockholm", forecast.Timezone);

        Assert.Equal("unixtime", forecast.HourlyUnits?.Time);
        Assert.Equal("°C", forecast.HourlyUnits?.Temperature2m);
        Assert.Equal("mm", forecast.HourlyUnits?.Precipitation);
        Assert.Equal("m/s", forecast.HourlyUnits?.WindSpeed10m);

        Assert.True(forecast.Latitude.HasValue);
        Assert.True(forecast.Longitude.HasValue);

        var times = Assert.IsType<long[]>(
            forecast.Hourly?.Time);

        var temperatures = Assert.IsType<double?[]>(
            forecast.Hourly?.Temperature2m);

        var precipitations = Assert.IsType<double?[]>(
            forecast.Hourly?.Precipitation);

        var windSpeeds = Assert.IsType<double?[]>(
            forecast.Hourly?.WindSpeed10m);

        Assert.Equal(times.Length, temperatures.Length);
        Assert.Equal(times.Length, precipitations.Length);
        Assert.Equal(times.Length, windSpeeds.Length);

        Assert.True(
            times.Length >= 168,
            $"Expected at least 168 hourly timestamps, got {times.Length}.");

        // Samtliga tidsstämplar ska ligga exakt en timme från varandra
        for (var i = 1; i < times.Length; i++)
        {
            Assert.Equal(3600L, times[i] - times[i - 1]);
        }

        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(
            "Europe/Stockholm");

        var firstLocal = TimeZoneInfo.ConvertTime(
            DateTimeOffset.FromUnixTimeSeconds(times[0]),
            timeZone);

        var lastLocal = TimeZoneInfo.ConvertTime(
            DateTimeOffset.FromUnixTimeSeconds(times[^1]),
            timeZone);

        var firstDate = DateOnly.FromDateTime(
            firstLocal.DateTime);

        var lastDate = DateOnly.FromDateTime(
            lastLocal.DateTime);

        // Tidsomställning kan påverka sista lokala klockslaget
        Assert.True(
            lastDate.DayNumber - firstDate.DayNumber >= 7,
            "Forecast does not cover the expected calendar-date range.");

        Assert.Equal(0, firstLocal.Hour);

        var mapper = new DwdIconForecastMapper();

        // Kontrollerar verkliga värden innan något sparas i databasen
        var probe = new RawWeatherApiResponse(
            apiResult.SourceKey,
            latitude,
            longitude,
            apiResult.RequestUri,
            apiResult.RetrievedAtUtc,
            apiResult.RawJson);

        var mappedSnapshot = mapper.Map(probe);

        Assert.Equal("dwd-icon", mappedSnapshot.SourceKey);
        Assert.Equal(latitude, mappedSnapshot.RequestedCoordinate.Latitude);
        Assert.Equal(longitude, mappedSnapshot.RequestedCoordinate.Longitude);

        Assert.Equal(
            forecast.Latitude.Value,
            mappedSnapshot.ForecastCoordinate.Latitude);

        Assert.Equal(
            forecast.Longitude.Value,
            mappedSnapshot.ForecastCoordinate.Longitude);

        Assert.Null(mappedSnapshot.ForecastCreatedAtUtc);
        Assert.Null(mappedSnapshot.ForecastReferenceTimeUtc);

        var expectedValueCount = Enumerable.Range(0, times.Length)
            .Count(i =>
                temperatures[i].HasValue ||
                precipitations[i].HasValue ||
                windSpeeds[i].HasValue);

        Assert.Equal(expectedValueCount, mappedSnapshot.Values.Count);

        var mappedIndex = 0;

        // Varje värde ska motsvara rätt tidsindex i originalsvaret
        for (var i = 0; i < times.Length; i++)
        {
            if (!temperatures[i].HasValue &&
                !precipitations[i].HasValue &&
                !windSpeeds[i].HasValue)
            {
                continue;
            }

            var actual = mappedSnapshot.Values[mappedIndex++];
            var expectedTime = DateTimeOffset.FromUnixTimeSeconds(
                times[i]);

            Assert.Equal(expectedTime, actual.ValidAtUtc);

            Assert.Equal(
                temperatures[i],
                actual.TemperatureCelsius);

            Assert.Equal(
                precipitations[i],
                actual.PrecipitationMillimeters);

            Assert.Equal(
                windSpeeds[i],
                actual.WindSpeedMetersPerSecond);

            // Nederbörden avser timmen före angiven tidpunkt
            Assert.Equal(
                precipitations[i].HasValue
                    ? expectedTime.AddHours(-1)
                    : null,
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
            // Sparar det redan hämtade svaret utan nytt API-anrop
            var saved = await service.SaveResultAsync(apiResult);

            savedRawId = saved.Id;

            var rawFromMongo = await rawRepository.GetByIdAsync(
                saved.Id);

            Assert.NotNull(rawFromMongo);

            // Original-JSON ska vara exakt oförändrad
            Assert.Equal(apiResult.RawJson, rawFromMongo.RawJson);
            Assert.Equal(apiResult.RequestUri, rawFromMongo.RequestUri);
            Assert.Equal("dwd-icon", rawFromMongo.SourceKey);
            Assert.Equal(latitude, rawFromMongo.RequestedLatitude);
            Assert.Equal(longitude, rawFromMongo.RequestedLongitude);

            // MongoDB lagrar tidsstämplar med millisekunders precision
            Assert.True(
                (saved.RetrievedAtUtc - rawFromMongo.RetrievedAtUtc)
                    .Duration() < TimeSpan.FromMilliseconds(1));

            var snapshot =
                await forecastRepository.GetByRawResponseIdAsync(
                    saved.Id);

            Assert.NotNull(snapshot);
            Assert.Equal("dwd-icon", snapshot.SourceKey);
            Assert.Equal(saved.Id, snapshot.RawWeatherApiResponseId);

            Assert.Equal(
                expectedValueCount,
                snapshot.Values.Count);

            Assert.Equal(
                latitude,
                snapshot.RequestedCoordinate.Latitude);

            Assert.Equal(
                longitude,
                snapshot.RequestedCoordinate.Longitude);

            Assert.Equal(
                forecast.Latitude.Value,
                snapshot.ForecastCoordinate.Latitude);

            Assert.Equal(
                forecast.Longitude.Value,
                snapshot.ForecastCoordinate.Longitude);

            Assert.Null(snapshot.ForecastCreatedAtUtc);
            Assert.Null(snapshot.ForecastReferenceTimeUtc);

            // Verifierar att alla mappade värden överlever lagringen
            for (var i = 0; i < mappedSnapshot.Values.Count; i++)
            {
                var expected = mappedSnapshot.Values[i];
                var actual = snapshot.Values[i];

                Assert.Equal(
                    expected.ValidAtUtc,
                    actual.ValidAtUtc);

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
            // Raderar endast dokument som skapades av testet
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

    private static IConfiguration GetConfiguration()
    {
        return new ConfigurationBuilder()
            .AddUserSecrets<DwdIconIntegrationTests>()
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
