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

        foreach (var parameterId in new[] { 1, 4, 7 })
        {
            Assert.Contains(
                matches,
                match => match.ParameterId == parameterId);
        }

        // Alla tre källor måste dela samma observationer och jämförelseperiod
        foreach (var group in matches.GroupBy(match => new
        {
            match.ParameterId,
            match.IntervalStartUtc,
            match.ObservedAtUtc,
            match.ForecastHorizonDays
        }))
        {
            Assert.Equal(3, group.Count());

            var sources = group
                .Select(match => match.SourceKey)
                .OrderBy(source => source, StringComparer.Ordinal)
                .ToArray();

            Assert.Equal(
                SourceKeys.OrderBy(
                    source => source,
                    StringComparer.Ordinal),
                sources);

            var firstMatch = group.First();

            Assert.All(group, match =>
            {
                Assert.Equal(
                    firstMatch.ObservationIds,
                    match.ObservationIds);

                Assert.Equal(
                    firstMatch.ObservedValue,
                    match.ObservedValue);
            });
        }

        var observationsById =
            new Dictionary<Guid, WeatherObservation>();

        // Inkluderar första observationstimmen i längre nederbördsperioder
        var firstObservedAt = matches.Min(
            match => match.IntervalStartUtc ?? match.ObservedAtUtc);

        var lastObservedAt = matches.Max(
            match => match.ObservedAtUtc);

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
            Assert.Equal(locationName, match.LocationName);
            Assert.Equal(stationId, match.StationId);

            Assert.NotEmpty(match.ObservationIds);

            Assert.Equal(
                match.ObservationIds.Count,
                match.ObservationIds.Distinct().Count());

            Assert.True(
                snapshotsById.TryGetValue(
                    match.ForecastSnapshotId,
                    out var snapshot));

            Assert.NotNull(snapshot);

            var matchedObservations = match.ObservationIds
                .Select(id =>
                {
                    Assert.True(
                        observationsById.TryGetValue(
                            id,
                            out var observation));

                    Assert.NotNull(observation);

                    return observation;
                })
                .ToArray();

            Assert.All(matchedObservations, observation =>
            {
                Assert.Equal(stationId, observation.StationId);
                Assert.Equal(match.ParameterId, observation.ParameterId);
                Assert.Equal(
                    "G",
                    observation.Quality,
                    ignoreCase: true);
            });

            Assert.Equal(snapshot.SourceKey, match.SourceKey);

            Assert.Equal(
                snapshot.RetrievedAtUtc,
                match.ForecastRetrievedAtUtc);

            Assert.InRange(match.ForecastHorizonDays, 1, 7);

            var periodStart =
                match.IntervalStartUtc ?? match.ObservedAtUtc;

            Assert.True(
                match.ForecastRetrievedAtUtc < periodStart);

            var forecastDate = DateOnly.FromDateTime(
                TimeZoneInfo.ConvertTime(
                    snapshot.RetrievedAtUtc,
                    timeZone).Date);

            var periodDate = DateOnly.FromDateTime(
                TimeZoneInfo.ConvertTime(
                    periodStart,
                    timeZone).Date);

            // Periodens svenska startdatum avgör prognoshorisonten
            Assert.Equal(
                periodDate.DayNumber - forecastDate.DayNumber,
                match.ForecastHorizonDays);

            if (match.ParameterId == 7)
            {
                VerifyPrecipitationMatch(
                    match,
                    snapshot,
                    matchedObservations);
            }
            else
            {
                VerifyHourlyMatch(
                    match,
                    snapshot,
                    matchedObservations);
            }
        }

        // Samma nederbördsperiod får inte räknas flera gånger
        foreach (var horizonGroup in matches
            .Where(match => match.ParameterId == 7)
            .GroupBy(match => match.ForecastHorizonDays))
        {
            var periods = horizonGroup
                .Select(match => new
                {
                    Start = match.IntervalStartUtc!.Value,
                    End = match.ObservedAtUtc
                })
                .Distinct()
                .OrderBy(period => period.Start)
                .ToArray();

            for (var i = 1; i < periods.Length; i++)
            {
                Assert.True(
                    periods[i - 1].End <= periods[i].Start);
            }
        }

        _output.WriteLine(
            $"{locationName}: {matches.Count} matchningar.");

        foreach (var parameterGroup in matches
            .GroupBy(match => match.ParameterId)
            .OrderBy(group => group.Key))
        {
            var periodCount = parameterGroup.Count() /
                SourceKeys.Length;

            _output.WriteLine(
                $"Parameter {parameterGroup.Key}: " +
                $"{periodCount} gemensamma jämförelser " +
                $"({parameterGroup.Count()} källmatchningar).");

            foreach (var horizonGroup in parameterGroup
                .GroupBy(match => match.ForecastHorizonDays)
                .OrderBy(group => group.Key))
            {
                var count = horizonGroup.Count() /
                    SourceKeys.Length;

                _output.WriteLine(
                    $"  Prognosdag {horizonGroup.Key}: " +
                    $"{count} gemensamma jämförelser.");
            }
        }
    }

    // Kontrollerar temperatur och vind mot en enskild observation
    private static void VerifyHourlyMatch(
        Clarus.Application.Models.ForecastObservationMatch match,
        ForecastSnapshot snapshot,
        IReadOnlyList<WeatherObservation> observations)
    {
        Assert.Null(match.IntervalStartUtc);

        var observation = Assert.Single(observations);

        Assert.Equal(
            observation.ObservedAtUtc,
            match.ObservedAtUtc);

        Assert.Equal(
            observation.Value,
            match.ObservedValue);

        var forecast = Assert.Single(
            snapshot.Values,
            value => value.ValidAtUtc == match.ObservedAtUtc);

        double? expectedValue = match.ParameterId switch
        {
            1 => forecast.TemperatureCelsius,
            4 => forecast.WindSpeedMetersPerSecond,
            _ => null
        };

        Assert.NotNull(expectedValue);

        Assert.Equal(
            expectedValue.Value,
            match.ForecastValue);
    }

    // Kontrollerar varje observationstimme och prognosintervall
    private static void VerifyPrecipitationMatch(
        Clarus.Application.Models.ForecastObservationMatch match,
        ForecastSnapshot snapshot,
        IReadOnlyList<WeatherObservation> observations)
    {
        Assert.NotNull(match.IntervalStartUtc);

        var periodStart = match.IntervalStartUtc.Value;
        var periodEnd = match.ObservedAtUtc;

        Assert.True(periodStart < periodEnd);

        var orderedObservations = observations
            .OrderBy(observation => observation.IntervalStartUtc)
            .ToArray();

        var nextObservationStart = periodStart;
        var observedSum = 0.0;

        foreach (var observation in orderedObservations)
        {
            Assert.Equal(
                nextObservationStart,
                observation.IntervalStartUtc);

            Assert.Equal(
                nextObservationStart.AddHours(1),
                observation.ObservedAtUtc);

            observedSum += observation.Value;
            nextObservationStart = observation.ObservedAtUtc;
        }

        // Observationerna måste täcka exakt hela perioden
        Assert.Equal(periodEnd, nextObservationStart);

        Assert.Equal(
            orderedObservations.Select(observation => observation.Id),
            match.ObservationIds);

        Assert.Equal(
            observedSum,
            match.ObservedValue,
            8);

        var forecastIntervals = snapshot.Values
            .Where(value =>
                value.PrecipitationIntervalStartUtc.HasValue &&
                value.PrecipitationMillimeters.HasValue &&
                value.PrecipitationIntervalStartUtc.Value < periodEnd &&
                value.ValidAtUtc > periodStart)
            .OrderBy(value => value.PrecipitationIntervalStartUtc)
            .ToArray();

        Assert.NotEmpty(forecastIntervals);

        var nextForecastStart = periodStart;
        var forecastSum = 0.0;

        foreach (var interval in forecastIntervals)
        {
            Assert.Equal(
                nextForecastStart,
                interval.PrecipitationIntervalStartUtc);

            Assert.True(interval.ValidAtUtc <= periodEnd);

            forecastSum +=
                interval.PrecipitationMillimeters!.Value;

            nextForecastStart = interval.ValidAtUtc;
        }

        // Prognosen måste täcka exakt samma period som observationerna
        Assert.Equal(periodEnd, nextForecastStart);

        Assert.Equal(
            forecastSum,
            match.ForecastValue,
            8);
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
