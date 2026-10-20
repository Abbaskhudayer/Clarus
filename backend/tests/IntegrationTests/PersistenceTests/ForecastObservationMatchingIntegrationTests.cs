using Clarus.Application.Evaluation;
using Clarus.Domain.Forecasts;
using Clarus.Domain.Observations;
using Clarus.Infrastructure.Persistence.MongoDb;
using Clarus.Infrastructure.Persistence.MongoDb.Repositories;
using Microsoft.Extensions.Configuration;
using Xunit.Abstractions;

namespace Clarus.IntegrationTests.PersistenceTests;

// Verifierar prognosmatchning mot befintliga MongoDB-dokument
public class ForecastObservationMatchingIntegrationTests
{
    private static readonly string[] SourceKeys =
    [
        "smhi-snow",
        "met-norway",
        "dwd-icon"
    ];

    private readonly ITestOutputHelper _output;

    public ForecastObservationMatchingIntegrationTests(
        ITestOutputHelper output)
    {
        _output = output;
    }

    [Theory]
    [InlineData("Malmö", "52350", 55.6050, 13.0038)]
    [InlineData("Helsingborg", "62040", 56.0465, 12.6945)]
    public async Task GetMatchesAsync_RealMongoDbData_ReturnsValidMatches(
        string locationName,
        string stationId,
        double latitude,
        double longitude)
    {
        var database = CreateDatabase();

        var forecastRepository =
            new MongoForecastRepository(database);

        var observationRepository =
            new MongoObservationRepository(database);

        var timeZone =
            TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");

        var service = new ForecastObservationMatchingService(
            forecastRepository,
            observationRepository,
            timeZone);

        var today = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(
                DateTimeOffset.UtcNow,
                timeZone).Date);

        var lastObservationDate = today.AddDays(-1);

        var matches = await service.GetMatchesAsync(
            locationName,
            stationId,
            latitude,
            longitude,
            lastObservationDate);

        Assert.NotEmpty(matches);

        // Alla tre källor måste dela samma observation
        foreach (var group in matches.GroupBy(match => new
        {
            match.ObservationId,
            match.ForecastHorizonDays
        }))
        {
            Assert.Equal(3, group.Count());

            var sources = group
                .Select(match => match.SourceKey)
                .OrderBy(source => source, StringComparer.Ordinal)
                .ToArray();

            Assert.Equal(SourceKeys.OrderBy(
                source => source,
                StringComparer.Ordinal), sources);
        }

        var observationsById =
            new Dictionary<Guid, WeatherObservation>();

        var firstObservedAt = matches.Min(match => match.ObservedAtUtc);
        var lastObservedAt = matches.Max(match => match.ObservedAtUtc);

        foreach (var parameterId in new[] { 1, 4, 7 })
        {
            var observations =
                await observationRepository.GetHistoryAsync(
                    stationId,
                    parameterId,
                    firstObservedAt,
                    lastObservedAt);

            foreach (var observation in observations)
            {
                observationsById.Add(observation.Id, observation);
            }
        }

        var snapshotsById =
            new Dictionary<Guid, ForecastSnapshot>();

        var firstRetrievedAt = matches.Min(
            match => match.ForecastRetrievedAtUtc);

        var lastRetrievedAt = matches.Max(
            match => match.ForecastRetrievedAtUtc);

        foreach (var sourceKey in SourceKeys)
        {
            var snapshots = await forecastRepository.GetHistoryAsync(
                sourceKey,
                latitude,
                longitude,
                firstRetrievedAt.AddSeconds(-1),
                lastRetrievedAt.AddSeconds(1));

            foreach (var snapshot in snapshots)
            {
                snapshotsById.Add(snapshot.Id, snapshot);
            }
        }

        // Kontrollerar matchade värden mot dokumenten i databasen
        foreach (var match in matches)
        {
            var observation = observationsById[match.ObservationId];
            var snapshot = snapshotsById[match.ForecastSnapshotId];

            var forecast = Assert.Single(
                snapshot.Values,
                value => value.ValidAtUtc == match.ObservedAtUtc);

            Assert.Equal(stationId, match.StationId);
            Assert.Equal(observation.ParameterId, match.ParameterId);
            Assert.Equal(observation.Value, match.ObservedValue);
            Assert.Equal(observation.ObservedAtUtc, match.ObservedAtUtc);
            Assert.Equal(snapshot.SourceKey, match.SourceKey);
            Assert.Equal(
                snapshot.RetrievedAtUtc,
                match.ForecastRetrievedAtUtc);

            Assert.InRange(match.ForecastHorizonDays, 1, 7);
            Assert.True(
                match.ForecastRetrievedAtUtc < match.ObservedAtUtc);

            var forecastDate = DateOnly.FromDateTime(
                TimeZoneInfo.ConvertTime(
                    snapshot.RetrievedAtUtc,
                    timeZone).Date);

            var observationDate = DateOnly.FromDateTime(
                TimeZoneInfo.ConvertTime(
                    observation.ObservedAtUtc,
                    timeZone).Date);

            Assert.Equal(
                observationDate.DayNumber - forecastDate.DayNumber,
                match.ForecastHorizonDays);

            double? expectedValue = match.ParameterId switch
            {
                1 => forecast.TemperatureCelsius,
                4 => forecast.WindSpeedMetersPerSecond,
                7 => forecast.PrecipitationMillimeters,
                _ => null
            };

            Assert.NotNull(expectedValue);
            Assert.Equal(expectedValue.Value, match.ForecastValue);

            if (match.ParameterId == 7)
            {
                Assert.Equal(
                    observation.IntervalStartUtc,
                    match.IntervalStartUtc);

                Assert.Equal(
                    observation.IntervalStartUtc,
                    forecast.PrecipitationIntervalStartUtc);

                Assert.Equal(
                    TimeSpan.FromHours(1),
                    observation.ObservedAtUtc -
                    observation.IntervalStartUtc!.Value);
            }
        }

        _output.WriteLine(
            $"{locationName}: {matches.Count} matchningar.");

        foreach (var parameterGroup in matches
            .GroupBy(match => match.ParameterId)
            .OrderBy(group => group.Key))
        {
            _output.WriteLine(
                $"Parameter {parameterGroup.Key}: " +
                $"{parameterGroup.Count()} matchningar.");
        }
    }

    // Ansluter med projektets befintliga User Secrets
    private static ClarusMongoDatabase CreateDatabase()
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets<ForecastObservationMatchingIntegrationTests>()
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