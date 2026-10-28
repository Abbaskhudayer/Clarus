using Clarus.Application.Evaluation;
using Clarus.Application.Models;
using Clarus.Infrastructure.Persistence.MongoDb;
using Clarus.Infrastructure.Persistence.MongoDb.Repositories;
using Microsoft.Extensions.Configuration;
using Xunit.Abstractions;

namespace Clarus.IntegrationTests.PersistenceTests;

// Verifierar poängberäkning mot verkliga historiska MongoDB-dokument
public class ForecastAccuracyScoringIntegrationTests
{
    private const int MinimumRequiredComparisons = 24;
    private const double TemperatureTolerance = 1.0;
    private const double WindTolerance = 2.0;
    private const double PrecipitationTolerancePerHour = 0.5;
    private const double RainThresholdPerHour = 0.1;
    private const double ComparisonEpsilon = 0.000000001;

    private static readonly string[] SourceKeys =
    [
        "smhi-snow",
        "met-norway",
        "dwd-icon"
    ];

    private readonly ITestOutputHelper _output;

    public ForecastAccuracyScoringIntegrationTests(
        ITestOutputHelper output)
    {
        _output = output;
    }

    [Theory]
    [InlineData("Malmö", "52350", 55.6050, 13.0038)]
    [InlineData("Helsingborg", "62040", 56.0465, 12.6945)]
    public async Task Calculate_RealMongoDbData_ReturnsValidAccuracyResults(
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

        var matchingService = new ForecastObservationMatchingService(
            forecastRepository,
            observationRepository,
            timeZone);

        var scoringService = new ForecastAccuracyScoringService();

        var today = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(
                DateTimeOffset.UtcNow,
                timeZone).Date);

        var lastObservationDate = today.AddDays(-1);

        // Hämtar matchningar från MongoDB för det givna datumet och platsen
        var matches = await matchingService.GetMatchesAsync(
            locationName,
            stationId,
            latitude,
            longitude,
            lastObservationDate);

        Assert.NotEmpty(matches);

        // Säkerställer att varje grupp av jämförelser innehåller exakt tre källor
        foreach (var group in matches.GroupBy(match => new
        {
            match.ParameterId,
            match.ForecastHorizonDays,
            match.IntervalStartUtc,
            match.ObservedAtUtc
        }))
        {
            Assert.Equal(SourceKeys.Length, group.Count());

            var reference = group.First();

            Assert.Equal(
                SourceKeys.OrderBy(
                    source => source,
                    StringComparer.Ordinal),
                group.Select(match => match.SourceKey)
                    .OrderBy(
                        source => source,
                        StringComparer.Ordinal));

            Assert.All(group, match =>
            {
                Assert.Equal(
                    reference.ObservedValue,
                    match.ObservedValue);

                Assert.Equal(
                    reference.ObservationIds,
                    match.ObservationIds);
            });
        }

        var results = scoringService.Calculate(
            matches,
            locationName,
            stationId,
            lastObservationDate);

        Assert.Equal(SourceKeys.Length * 7, results.Count);

        foreach (var sourceKey in SourceKeys)
        {
            foreach (var horizon in Enumerable.Range(1, 7))
            {
                var result = Assert.Single(results, candidate =>
                    candidate.SourceKey == sourceKey &&
                    candidate.ForecastHorizonDays == horizon);

                Assert.Equal(locationName, result.LocationName);
                Assert.Equal(stationId, result.StationId);

                Assert.Equal(
                    lastObservationDate.AddDays(-29),
                    result.FirstObservationDate);

                Assert.Equal(
                    lastObservationDate,
                    result.LastObservationDate);

                var sourceMatches = matches
                    .Where(match =>
                        match.SourceKey == sourceKey &&
                        match.ForecastHorizonDays == horizon)
                    .ToArray();

                VerifyParameterAccuracy(
                    sourceMatches,
                    result.Temperature,
                    parameterId: 1,
                    TemperatureTolerance);

                VerifyParameterAccuracy(
                    sourceMatches,
                    result.Wind,
                    parameterId: 4,
                    WindTolerance);

                VerifyPrecipitationAccuracy(
                    sourceMatches,
                    result.Precipitation);

                VerifyTotalScore(result);

                _output.WriteLine(
                    $"{locationName} | {sourceKey} | Dag {horizon} | " +
                    $"Temperatur: {FormatNumber(result.Temperature.AccuracyScore)} | " +
                    $"Vind: {FormatNumber(result.Wind.AccuracyScore)} | " +
                    $"Nederbörd: {FormatNumber(result.Precipitation.AccuracyScore)} | " +
                    $"Totalbetyg: {FormatNumber(result.TotalScore)}");

                _output.WriteLine(
                    $"  Antal jämförelser | " +
                    $"Temperatur: {result.Temperature.ComparisonCount} | " +
                    $"Vind: {result.Wind.ComparisonCount} | " +
                    $"Nederbörd: {result.Precipitation.ComparisonCount} " +
                    $"(observerat regn: {result.Precipitation.TruePositiveCount + result.Precipitation.FalseNegativeCount}, " +
                    $"uppehåll: {result.Precipitation.TrueNegativeCount + result.Precipitation.FalsePositiveCount})");

                _output.WriteLine(
                    $"  MAE | " +
                    $"Temperatur: {FormatNumber(result.Temperature.MeanAbsoluteError)} °C | " +
                    $"Vind: {FormatNumber(result.Wind.MeanAbsoluteError)} m/s | " +
                    $"Nederbörd: {FormatNumber(result.Precipitation.MeanAbsoluteErrorMillimeters)} mm/period");

                if (result.Temperature.AccuracyScoreUnavailableReason is not null)
                {
                    _output.WriteLine(
                        $"  Temperatur saknar betyg: {result.Temperature.AccuracyScoreUnavailableReason}");
                }

                if (result.Wind.AccuracyScoreUnavailableReason is not null)
                {
                    _output.WriteLine(
                        $"  Vind saknar betyg: {result.Wind.AccuracyScoreUnavailableReason}");
                }

                if (result.Precipitation.AccuracyScoreUnavailableReason is not null)
                {
                    _output.WriteLine(
                        $"  Nederbörd saknar betyg: {result.Precipitation.AccuracyScoreUnavailableReason}");
                }

                if (result.TotalScoreUnavailableReason is not null)
                {
                    _output.WriteLine(
                        $"  Totalbetyg saknas: {result.TotalScoreUnavailableReason}");
                }
            }
        }
    }

    private static void VerifyParameterAccuracy(
        IReadOnlyList<ForecastObservationMatch> sourceMatches,
        ForecastParameterAccuracyResult result,
        int parameterId,
        double tolerance)
    {
        var parameterMatches = sourceMatches
            .Where(match => match.ParameterId == parameterId)
            .ToArray();

        var comparisonCount = parameterMatches.Length;

        var hitCount = parameterMatches.Count(match =>
            Math.Abs(match.ForecastValue - match.ObservedValue) <=
            tolerance + ComparisonEpsilon);

        Assert.Equal(parameterId, result.ParameterId);
        Assert.Equal(comparisonCount, result.ComparisonCount);

        Assert.Equal(
            MinimumRequiredComparisons,
            result.MinimumRequiredComparisons);

        Assert.Equal(tolerance, result.Tolerance);
        Assert.Equal(hitCount, result.HitCount);

        if (comparisonCount == 0)
        {
            Assert.Null(result.HitRate);
            Assert.Null(result.MeanAbsoluteError);
        }
        else
        {
            AssertClose(
                (double)hitCount / comparisonCount,
                result.HitRate);

            // MAE kontrolleras oberoende mot de matchade värdena
            AssertClose(
                parameterMatches.Average(match =>
                    Math.Abs(
                        match.ForecastValue - match.ObservedValue)),
                result.MeanAbsoluteError);
        }

        if (comparisonCount < MinimumRequiredComparisons)
        {
            Assert.Null(result.AccuracyScore);
            Assert.NotNull(result.AccuracyScoreUnavailableReason);
        }
        else
        {
            AssertClose(
                (double)hitCount / comparisonCount * 10.0,
                result.AccuracyScore);

            Assert.Null(result.AccuracyScoreUnavailableReason);
            VerifyScore(result.AccuracyScore);
        }
    }

    private static void VerifyPrecipitationAccuracy(
        IReadOnlyList<ForecastObservationMatch> sourceMatches,
        ForecastPrecipitationAccuracyResult result)
    {
        var precipitationMatches = sourceMatches
            .Where(match => match.ParameterId == 7)
            .ToArray();

        var comparisonCount = precipitationMatches.Length;

        var comparedHours = precipitationMatches.Sum(
            GetPrecipitationHours);

        var amountHitCount = precipitationMatches.Count(match =>
            Math.Abs(match.ForecastValue - match.ObservedValue) <=
            PrecipitationTolerancePerHour *
            GetPrecipitationHours(match) +
            ComparisonEpsilon);

        var truePositiveCount = precipitationMatches.Count(match =>
            IsRain(
                match.ForecastValue,
                GetPrecipitationHours(match)) &&
            IsRain(
                match.ObservedValue,
                GetPrecipitationHours(match)));

        var trueNegativeCount = precipitationMatches.Count(match =>
            !IsRain(
                match.ForecastValue,
                GetPrecipitationHours(match)) &&
            !IsRain(
                match.ObservedValue,
                GetPrecipitationHours(match)));

        var falsePositiveCount = precipitationMatches.Count(match =>
            IsRain(
                match.ForecastValue,
                GetPrecipitationHours(match)) &&
            !IsRain(
                match.ObservedValue,
                GetPrecipitationHours(match)));

        var falseNegativeCount = precipitationMatches.Count(match =>
            !IsRain(
                match.ForecastValue,
                GetPrecipitationHours(match)) &&
            IsRain(
                match.ObservedValue,
                GetPrecipitationHours(match)));

        Assert.Equal(comparisonCount, result.ComparisonCount);

        Assert.Equal(
            MinimumRequiredComparisons,
            result.MinimumRequiredComparisons);

        Assert.Equal(comparedHours, result.ComparedHours);
        Assert.Equal(amountHitCount, result.AmountHitCount);

        Assert.Equal(
            PrecipitationTolerancePerHour,
            result.AmountToleranceMillimetersPerHour);

        Assert.Equal(
            RainThresholdPerHour,
            result.RainThresholdMillimetersPerHour);

        Assert.Equal(truePositiveCount, result.TruePositiveCount);
        Assert.Equal(trueNegativeCount, result.TrueNegativeCount);
        Assert.Equal(falsePositiveCount, result.FalsePositiveCount);
        Assert.Equal(falseNegativeCount, result.FalseNegativeCount);

        Assert.Equal(
            comparisonCount,
            truePositiveCount + trueNegativeCount +
            falsePositiveCount + falseNegativeCount);

        if (comparisonCount == 0)
        {
            Assert.Null(result.AmountHitRate);
            Assert.Null(result.MeanAbsoluteErrorMillimeters);
            Assert.Null(result.MeanAbsoluteErrorMillimetersPerHour);
        }
        else
        {
            AssertClose(
                (double)amountHitCount / comparisonCount,
                result.AmountHitRate);

            // MAE kontrolleras oberoende mot de matchade värdena
            AssertClose(
                precipitationMatches.Average(match =>
                    Math.Abs(
                        match.ForecastValue - match.ObservedValue)),
                result.MeanAbsoluteErrorMillimeters);

            AssertClose(
                precipitationMatches.Average(match =>
                    Math.Abs(
                        match.ForecastValue - match.ObservedValue) /
                    GetPrecipitationHours(match)),
                result.MeanAbsoluteErrorMillimetersPerHour);
        }

        var observedRainCount =
            truePositiveCount + falseNegativeCount;

        var observedDryCount =
            trueNegativeCount + falsePositiveCount;

        var forecastRainCount =
            truePositiveCount + falsePositiveCount;

        double? sensitivity = observedRainCount > 0
            ? (double)truePositiveCount / observedRainCount
            : null;

        double? specificity = observedDryCount > 0
            ? (double)trueNegativeCount / observedDryCount
            : null;

        double? falseAlarmRatio = forecastRainCount > 0
            ? (double)falsePositiveCount / forecastRainCount
            : null;

        VerifyOptionalRatio(
            sensitivity,
            result.Sensitivity);

        VerifyOptionalRatio(
            specificity,
            result.Specificity);

        VerifyOptionalRatio(
            falseAlarmRatio,
            result.FalseAlarmRatio);

        double? balancedAccuracy =
            sensitivity.HasValue && specificity.HasValue
                ? (sensitivity.Value + specificity.Value) / 2.0
                : null;

        VerifyOptionalRatio(
            balancedAccuracy,
            result.BalancedAccuracy);

        if (comparisonCount < MinimumRequiredComparisons ||
            !balancedAccuracy.HasValue)
        {
            Assert.Null(result.AccuracyScore);
            Assert.NotNull(result.AccuracyScoreUnavailableReason);
        }
        else
        {
            AssertClose(
                ((double)amountHitCount / comparisonCount +
                 balancedAccuracy.Value) / 2.0 * 10.0,
                result.AccuracyScore);

            Assert.Null(result.AccuracyScoreUnavailableReason);
            VerifyScore(result.AccuracyScore);
        }
    }

    private static void VerifyTotalScore(
        ForecastAccuracyResult result)
    {
        var temperatureScore =
            result.Temperature.AccuracyScore;

        var windScore =
            result.Wind.AccuracyScore;

        var precipitationScore =
            result.Precipitation.AccuracyScore;

        if (!temperatureScore.HasValue ||
            !windScore.HasValue ||
            !precipitationScore.HasValue)
        {
            Assert.Null(result.TotalScore);
            Assert.NotNull(result.TotalScoreUnavailableReason);
            return;
        }

        AssertClose(
            (temperatureScore.Value +
             windScore.Value +
             precipitationScore.Value) / 3.0,
            result.TotalScore);

        Assert.Null(result.TotalScoreUnavailableReason);
        VerifyScore(result.TotalScore);
    }

    private static void VerifyOptionalRatio(
        double? expected,
        double? actual)
    {
        if (expected.HasValue)
        {
            AssertClose(expected.Value, actual);
        }
        else
        {
            Assert.Null(actual);
        }
    }

    private static int GetPrecipitationHours(
        ForecastObservationMatch match)
    {
        Assert.NotNull(match.IntervalStartUtc);

        var hours =
            (match.ObservedAtUtc -
             match.IntervalStartUtc.Value).TotalHours;

        Assert.True(hours > 0);
        Assert.Equal(Math.Truncate(hours), hours);
        Assert.Equal((int)hours, match.ObservationIds.Count);

        return (int)hours;
    }

    private static bool IsRain(
        double millimeters,
        int hours)
    {
        return millimeters > RainThresholdPerHour * hours;
    }

    private static string FormatNumber(double? value)
    {
        return value.HasValue
            ? value.Value.ToString("F2")
            : "saknas";
    }

    private static void VerifyScore(double? score)
    {
        Assert.NotNull(score);
        Assert.InRange(score.Value, 0, 10);
    }

    private static void AssertClose(
        double expected,
        double? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(expected, actual.Value, 8);
    }

    // Skapar en instans av ClarusMongoDatabase med konfiguration från User Secrets
    private static ClarusMongoDatabase CreateDatabase()
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets<ForecastAccuracyScoringIntegrationTests>()
            .Build();

        var options = new MongoDbOptions
        {
            ConnectionString =
                configuration["MongoDb:ConnectionString"]
                ?? throw new InvalidOperationException(
                    "MongoDB connection string is missing from User Secrets."),

            DatabaseName =
                configuration["MongoDb:DatabaseName"]
                ?? throw new InvalidOperationException(
                    "MongoDB database name is missing from User Secrets.")
        };

        return new ClarusMongoDatabase(options);
    }
}
