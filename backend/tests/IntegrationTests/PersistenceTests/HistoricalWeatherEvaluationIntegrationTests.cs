using Clarus.Application.Evaluation;
using Clarus.Domain.Forecasts;
using Clarus.Domain.Locations;
using Clarus.Domain.Observations;
using Clarus.Infrastructure.Persistence.MongoDb;
using Clarus.Infrastructure.Persistence.MongoDb.Documents;
using Clarus.Infrastructure.Persistence.MongoDb.Repositories;
using Microsoft.Extensions.Configuration;
using MongoDB.Driver;

namespace Clarus.IntegrationTests.PersistenceTests;

// Verifierar historisk prognosmatchning och träffsäkerhet med kontrollerade testdata
public class HistoricalWeatherEvaluationIntegrationTests
{
    private const string LocationName = "Integrationstest";

    private static readonly DateOnly ObservationDate =
        new(2026, 2, 10);

    private static readonly string[] SourceKeys =
    [
        "smhi-snow",
        "met-norway",
        "dwd-icon"
    ];

    [Fact]
    public async Task Evaluate_StoredHistoricalData_ReturnsExpectedAccuracy()
    {
        var database = CreateDatabase();

        var forecastRepository =
            new MongoForecastRepository(database);

        var observationRepository =
            new MongoObservationRepository(database);

        await new MongoDbIndexInitializer(database).InitializeAsync();

        // Använder en separat station och koordinat för varje testkörning
        var stationId = $"integration-test-{Guid.NewGuid():N}";
        var coordinate = new GeographicCoordinate(
            0,
            Random.Shared.NextDouble());

        var snapshotIds = new List<Guid>();

        var timeZone =
            TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");

        var dayStartUtc = new DateTimeOffset(
            TimeZoneInfo.ConvertTimeToUtc(
                ObservationDate.ToDateTime(TimeOnly.MinValue),
                timeZone));

        var forecastCollection =
            database.GetCollection<ForecastSnapshotDocument>(
                ForecastSnapshotDocument.CollectionName);

        var observationCollection =
            database.GetCollection<WeatherObservationDocument>(
                WeatherObservationDocument.CollectionName);

        try
        {
            // Sparar observationer för ett komplett väderdygn
            var observations = CreateObservations(
                stationId,
                coordinate,
                dayStartUtc);

            await observationRepository.UpsertAsync(observations);

            // Sparar prognoser från samtliga källor för prognosdag 1–7
            foreach (var sourceKey in SourceKeys)
            {
                for (var horizon = 1; horizon <= 7; horizon++)
                {
                    var snapshot = CreateSnapshot(
                        sourceKey,
                        coordinate,
                        dayStartUtc,
                        horizon);

                    snapshotIds.Add(snapshot.Id);

                    await forecastRepository.SaveAsync(snapshot);
                }
            }

            var matchingService =
                new ForecastObservationMatchingService(
                    forecastRepository,
                    observationRepository,
                    timeZone);

            var matches = await matchingService.GetMatchesAsync(
                LocationName,
                stationId,
                coordinate.Latitude,
                coordinate.Longitude,
                ObservationDate);

            // Tre källor, sju prognoshorisonter och tre parametrar
            // med 24 jämförelser vardera
            Assert.Equal(3 * 7 * 3 * 24, matches.Count);

            var scoringService =
                new ForecastAccuracyScoringService();

            var results = scoringService.Calculate(
                matches,
                LocationName,
                stationId,
                ObservationDate);

            Assert.Equal(21, results.Count);

            foreach (var result in results)
            {
                Assert.Equal(LocationName, result.LocationName);
                Assert.Equal(stationId, result.StationId);

                Assert.Equal(
                    ObservationDate.AddDays(-29),
                    result.FirstObservationDate);

                Assert.Equal(
                    ObservationDate,
                    result.LastObservationDate);

                Assert.InRange(result.ForecastHorizonDays, 1, 7);

                Assert.Equal(
                    24,
                    result.Temperature.ComparisonCount);

                Assert.Equal(
                    24,
                    result.Wind.ComparisonCount);

                Assert.Equal(
                    24,
                    result.Precipitation.ComparisonCount);

                // Kontrollerar förväntade delbetyg för varje källa
                var expectedTemperature = result.SourceKey == "met-norway"
                    ? 0.0
                    : 10.0;

                var expectedWind = result.SourceKey == "dwd-icon"
                    ? 0.0
                    : 10.0;

                var expectedPrecipitation = result.SourceKey == "dwd-icon"
                    ? 0.0
                    : 10.0;

                var expectedTotal =
                    (expectedTemperature +
                     expectedWind +
                     expectedPrecipitation) / 3.0;

                Assert.NotNull(result.Temperature.AccuracyScore);
                Assert.NotNull(result.Wind.AccuracyScore);
                Assert.NotNull(result.Precipitation.AccuracyScore);
                Assert.NotNull(result.TotalScore);

                Assert.Equal(
                    expectedTemperature,
                    result.Temperature.AccuracyScore.Value,
                    8);

                Assert.Equal(
                    expectedWind,
                    result.Wind.AccuracyScore.Value,
                    8);

                Assert.Equal(
                    expectedPrecipitation,
                    result.Precipitation.AccuracyScore.Value,
                    8);

                Assert.Equal(
                    expectedTotal,
                    result.TotalScore.Value,
                    8);
            }
        }
        finally
        {
            // Rensar endast dokument som skapats av detta test
            try
            {
                await forecastCollection.DeleteManyAsync(
                    Builders<ForecastSnapshotDocument>.Filter.In(
                        document => document.Id,
                        snapshotIds));
            }
            finally
            {
                await observationCollection.DeleteManyAsync(
                    document => document.StationId == stationId);
            }
        }
    }

    // Skapar temperatur, vind och nederbörd för 24 timmar
    private static IReadOnlyList<WeatherObservation> CreateObservations(
        string stationId,
        GeographicCoordinate coordinate,
        DateTimeOffset dayStartUtc)
    {
        var observations = new List<WeatherObservation>();

        for (var hour = 0; hour < 24; hour++)
        {
            var observedAtUtc = dayStartUtc.AddHours(hour);

            observations.Add(CreateObservation(
                stationId,
                coordinate,
                1,
                observedAtUtc,
                10.0,
                "celsius"));

            observations.Add(CreateObservation(
                stationId,
                coordinate,
                4,
                observedAtUtc,
                4.0,
                "meter per sekund"));

            observations.Add(CreateObservation(
                stationId,
                coordinate,
                7,
                observedAtUtc.AddHours(1),
                GetPrecipitation(hour),
                "millimeter"));
        }

        return observations;
    }

    private static WeatherObservation CreateObservation(
        string stationId,
        GeographicCoordinate coordinate,
        int parameterId,
        DateTimeOffset observedAtUtc,
        double value,
        string unit)
    {
        return new WeatherObservation(
            rawWeatherApiResponseId: Guid.NewGuid(),
            sourceKey: "smhi-metobs",
            locationName: LocationName,
            stationId: stationId,
            stationName: "Teststation",
            stationCoordinate: coordinate,
            parameterId: parameterId,
            observedAtUtc: observedAtUtc,
            intervalStartUtc: parameterId == 7
                ? observedAtUtc.AddHours(-1)
                : null,
            value: value,
            unit: unit,
            quality: "G",
            retrievedAtUtc: observedAtUtc.AddHours(1));
    }

    // Skapar prognoser med avsiktliga avvikelser mellan källorna
    private static ForecastSnapshot CreateSnapshot(
        string sourceKey,
        GeographicCoordinate coordinate,
        DateTimeOffset dayStartUtc,
        int horizon)
    {
        var values = new List<ForecastTimePoint>();

        for (var hour = 0; hour <= 24; hour++)
        {
            var validAtUtc = dayStartUtc.AddHours(hour);

            double? temperature = hour < 24
                ? sourceKey == "met-norway" ? 13.0 : 10.0
                : null;

            double? wind = hour < 24
                ? sourceKey == "dwd-icon" ? 7.0 : 4.0
                : null;

            double? precipitation = null;

            if (hour > 0)
            {
                var observedPrecipitation = GetPrecipitation(hour - 1);

                precipitation = sourceKey == "dwd-icon"
                    ? 1.0 - observedPrecipitation
                    : observedPrecipitation;
            }

            values.Add(new ForecastTimePoint(
                validAtUtc,
                hour > 0 ? validAtUtc.AddHours(-1) : null,
                temperature,
                wind,
                precipitation));
        }

        return new ForecastSnapshot(
            rawWeatherApiResponseId: Guid.NewGuid(),
            sourceKey: sourceKey,
            requestedCoordinate: coordinate,
            forecastCoordinate: coordinate,
            retrievedAtUtc: dayStartUtc
                .AddDays(-horizon)
                .AddHours(6.5),
            forecastCreatedAtUtc: null,
            forecastReferenceTimeUtc: null,
            values: values);
    }

    // Säkerställer att testet innehåller både regn och uppehåll
    private static double GetPrecipitation(int hour)
    {
        return hour % 2 == 0 ? 0.0 : 1.0;
    }

    // Återanvänder skyddet för skrivande integrationstester
    private static ClarusMongoDatabase CreateDatabase()
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets<HistoricalWeatherEvaluationIntegrationTests>()
            .Build();

        return MongoDbTestDatabaseFactory.CreateDatabase(configuration);
    }
}