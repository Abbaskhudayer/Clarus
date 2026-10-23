using Clarus.Application.Evaluation;
using Clarus.Application.Models;

namespace Clarus.UnitTests.ForecastsTests;

// Verifierar beräkningslogiken för träffsäkerhet hos prognoser
public class ForecastAccuracyScoringServiceTests
{
    private const string LocationName = "Malmö";
    private const string StationId = "52350";

    private static readonly DateOnly LastObservationDate =
        new(2026, 10, 21);

    private static readonly DateTimeOffset StartUtc =
        new(2026, 10, 1, 6, 0, 0, TimeSpan.Zero);

    private static readonly string[] SourceKeys =
    [
        "smhi-snow",
        "met-norway",
        "dwd-icon"
    ];

    [Fact]
    public void Calculate_NoMatches_ReturnsUnavailableResultsForAllHorizons()
    {
        var results = Calculate([]);

        Assert.Equal(21, results.Count);

        foreach (var result in results)
        {
            Assert.Equal(
                new DateOnly(2026, 9, 22),
                result.FirstObservationDate);

            Assert.Equal(
                LastObservationDate,
                result.LastObservationDate);

            Assert.Null(result.TotalScore);
            Assert.NotNull(result.TotalScoreUnavailableReason);
            Assert.Equal(0, result.Temperature.ComparisonCount);
            Assert.Equal(0, result.Wind.ComparisonCount);
            Assert.Equal(0, result.Precipitation.ComparisonCount);
        }

        Assert.Equal(
            Enumerable.Range(1, 7),
            results.Select(result => result.ForecastHorizonDays).Distinct());

        foreach (var horizon in Enumerable.Range(1, 7))
        {
            var sources = results
                .Where(result => result.ForecastHorizonDays == horizon)
                .Select(result => result.SourceKey)
                .OrderBy(source => source)
                .ToArray();

            Assert.Equal(
                SourceKeys.OrderBy(source => source),
                sources);
        }
    }

    [Fact]
    public void Calculate_ValidMatches_CalculatesAllScoresAndMae()
    {
        var matches = new List<ForecastObservationMatch>();

        // Tolv temperaturträffar och tolv missar
        matches.AddRange(CreateMatches(
            1,
            24,
            index => 10,
            (index, source, observed) =>
                index < 12 ? observed + 1 : observed + 2));

        // Arton vindträffar och sex missar
        matches.AddRange(CreateMatches(
            4,
            24,
            index => 5,
            (index, source, observed) =>
                index < 18 ? observed + 2 : observed + 3));

        // Tolv regnperioder och tolv uppehållsperioder
        matches.AddRange(CreateMatches(
            7,
            24,
            index => index % 2 == 0 ? 0.2 : 0,
            (index, source, observed) => observed));

        var result = GetResult(Calculate(matches));

        Assert.Equal(24, result.Temperature.ComparisonCount);
        Assert.Equal(12, result.Temperature.HitCount);
        AssertClose(0.5, result.Temperature.HitRate);
        AssertClose(1.5, result.Temperature.MeanAbsoluteError);
        AssertClose(5.0, result.Temperature.AccuracyScore);

        Assert.Equal(18, result.Wind.HitCount);
        AssertClose(0.75, result.Wind.HitRate);
        AssertClose(2.25, result.Wind.MeanAbsoluteError);
        AssertClose(7.5, result.Wind.AccuracyScore);

        Assert.Equal(24, result.Precipitation.AmountHitCount);
        AssertClose(1.0, result.Precipitation.AmountHitRate);
        AssertClose(1.0, result.Precipitation.BalancedAccuracy);
        AssertClose(10.0, result.Precipitation.AccuracyScore);
        AssertClose(0.0, result.Precipitation.MeanAbsoluteErrorMillimeters);

        AssertClose(7.5, result.TotalScore);
        Assert.Null(result.TotalScoreUnavailableReason);
    }

    [Fact]
    public void Calculate_Precipitation_CalculatesBalancedAccuracyAndFar()
    {
        var matches = CreateMatches(
            7,
            24,
            index => index < 12 ? 0.2 : 0,
            (index, source, observed) =>
                index < 9 ? 0.2 :
                index < 12 ? 0 :
                index < 15 ? 0.2 : 0);

        var result = GetResult(Calculate(matches)).Precipitation;

        Assert.Equal(9, result.TruePositiveCount);
        Assert.Equal(9, result.TrueNegativeCount);
        Assert.Equal(3, result.FalsePositiveCount);
        Assert.Equal(3, result.FalseNegativeCount);

        AssertClose(0.75, result.Sensitivity);
        AssertClose(0.75, result.Specificity);
        AssertClose(0.75, result.BalancedAccuracy);
        AssertClose(0.25, result.FalseAlarmRatio);

        AssertClose(1.0, result.AmountHitRate);
        AssertClose(0.05, result.MeanAbsoluteErrorMillimeters);
        AssertClose(8.75, result.AccuracyScore);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(12)]
    public void Calculate_Precipitation_AppliesHourlyToleranceToEntirePeriod(
        int hours)
    {
        var matches = CreateMatches(
            7,
            24,
            index => index % 2 == 0 ? 0.2 * hours : 0,
            (index, source, observed) =>
                index % 2 == 0
                    ? observed + 0.5 * hours
                    : 0,
            hours);

        var result = GetResult(Calculate(matches)).Precipitation;

        Assert.Equal(24, result.ComparisonCount);
        Assert.Equal(24 * hours, result.ComparedHours);
        Assert.Equal(24, result.AmountHitCount);
        AssertClose(1.0, result.AmountHitRate);
        AssertClose(0.25, result.MeanAbsoluteErrorMillimetersPerHour);
        AssertClose(0.25 * hours, result.MeanAbsoluteErrorMillimeters);
        AssertClose(1.0, result.BalancedAccuracy);
        AssertClose(10.0, result.AccuracyScore);
    }

    [Fact]
    public void Calculate_Precipitation_MixedPeriodsCountsEachPeriodOnce()
    {
        var matches = new List<ForecastObservationMatch>();
        var periodLengths = new[] { 1, 3, 6, 12 };
        var periodStart = StartUtc;

        for (var index = 0; index < 24; index++)
        {
            var hours = periodLengths[index % periodLengths.Length];
            var observed = index % 2 == 0 ? 0.2 * hours : 0;

            AddComparison(
                matches,
                7,
                1,
                periodStart,
                hours,
                observed,
                source => index % 2 == 0
                    ? observed + 0.5 * hours
                    : 0);

            periodStart = periodStart.AddHours(hours);
        }

        var result = GetResult(Calculate(matches)).Precipitation;

        Assert.Equal(24, result.ComparisonCount);
        Assert.Equal(132, result.ComparedHours);
        Assert.Equal(24, result.AmountHitCount);
        AssertClose(0.875, result.MeanAbsoluteErrorMillimeters);
        AssertClose(0.25, result.MeanAbsoluteErrorMillimetersPerHour);
        AssertClose(10.0, result.AccuracyScore);
    }

    [Fact]
    public void Calculate_Precipitation_UsesStrictRainThreshold()
    {
        var matches = CreateMatches(
            7,
            24,
            index => index < 12 ? 0.1 : 0.2,
            (index, source, observed) =>
                index < 12 ? 0.1 : 0.100001);

        var result = GetResult(Calculate(matches)).Precipitation;

        Assert.Equal(12, result.TruePositiveCount);
        Assert.Equal(12, result.TrueNegativeCount);
        Assert.Equal(0, result.FalsePositiveCount);
        Assert.Equal(0, result.FalseNegativeCount);

        AssertClose(1.0, result.BalancedAccuracy);
        AssertClose(0.0, result.FalseAlarmRatio);
        AssertClose(10.0, result.AccuracyScore);
    }

    [Fact]
    public void Calculate_Precipitation_ErrorAboveToleranceIsNotAHit()
    {
        var matches = CreateMatches(
            7,
            24,
            index => index % 2 == 0 ? 0.2 : 0,
            (index, source, observed) =>
                observed + (index == 0 ? 0.500001 : 0.5));

        var result = GetResult(Calculate(matches)).Precipitation;

        Assert.Equal(23, result.AmountHitCount);
        AssertClose(23.0 / 24.0, result.AmountHitRate);
    }

    [Fact]
    public void Calculate_Precipitation_NoObservedRainHasNoScore()
    {
        var matches = CreateMatches(
            7,
            24,
            index => 0,
            (index, source, observed) => 0);

        var result = GetResult(Calculate(matches)).Precipitation;

        Assert.Equal(24, result.ComparisonCount);
        Assert.Null(result.Sensitivity);
        AssertClose(1.0, result.Specificity);
        Assert.Null(result.BalancedAccuracy);
        Assert.Null(result.AccuracyScore);
        Assert.NotNull(result.AccuracyScoreUnavailableReason);
    }

    [Fact]
    public void Calculate_Precipitation_NoObservedDryPeriodsHasNoScore()
    {
        var matches = CreateMatches(
            7,
            24,
            index => 0.2,
            (index, source, observed) => 0.2);

        var result = GetResult(Calculate(matches)).Precipitation;

        AssertClose(1.0, result.Sensitivity);
        Assert.Null(result.Specificity);
        Assert.Null(result.BalancedAccuracy);
        Assert.Null(result.AccuracyScore);
    }

    [Fact]
    public void Calculate_Precipitation_NoPredictedRainHasNoFarButHasScore()
    {
        var matches = CreateMatches(
            7,
            24,
            index => index < 12 ? 0.2 : 0,
            (index, source, observed) => 0);

        var result = GetResult(Calculate(matches)).Precipitation;

        Assert.Null(result.FalseAlarmRatio);
        AssertClose(0.0, result.Sensitivity);
        AssertClose(1.0, result.Specificity);
        AssertClose(0.5, result.BalancedAccuracy);
        AssertClose(7.5, result.AccuracyScore);
    }

    [Fact]
    public void Calculate_FewerThan24ComparisonsDoesNotProduceAScore()
    {
        var matches = CreateMatches(
            1,
            23,
            index => 10,
            (index, source, observed) => observed);

        var result = GetResult(Calculate(matches));

        Assert.Equal(23, result.Temperature.ComparisonCount);
        AssertClose(1.0, result.Temperature.HitRate);
        AssertClose(0.0, result.Temperature.MeanAbsoluteError);
        Assert.Null(result.Temperature.AccuracyScore);
        Assert.NotNull(
            result.Temperature.AccuracyScoreUnavailableReason);
        Assert.Null(result.TotalScore);
    }

    [Fact]
    public void Calculate_DoesNotMixForecastHorizons()
    {
        var matches = new List<ForecastObservationMatch>();

        foreach (var parameterId in new[] { 1, 4, 7 })
        {
            matches.AddRange(CreateMatches(
                parameterId,
                24,
                index => parameterId == 7 && index % 2 == 0 ? 0.2 : 0,
                (index, source, observed) => observed,
                horizon: 1));

            matches.AddRange(CreateMatches(
                parameterId,
                23,
                index => parameterId == 7 && index % 2 == 0 ? 0.2 : 0,
                (index, source, observed) => observed,
                horizon: 2));
        }

        var results = Calculate(matches);

        var dayOne = GetResult(results, horizon: 1);
        var dayTwo = GetResult(results, horizon: 2);

        AssertClose(10.0, dayOne.TotalScore);

        Assert.Null(dayTwo.TotalScore);
        Assert.Equal(23, dayTwo.Temperature.ComparisonCount);
        Assert.Equal(23, dayTwo.Wind.ComparisonCount);
        Assert.Equal(23, dayTwo.Precipitation.ComparisonCount);
    }

    [Fact]
    public void Calculate_Precipitation_UsesRealUtcHoursAcrossWinterTimeChange()
    {
        var matches = new List<ForecastObservationMatch>();

        // Kontrollerar periodlängden vid övergången till vintertid 
        AddComparison(
            matches,
            7,
            1,
            new DateTimeOffset(2026, 10, 25, 0, 0, 0, TimeSpan.Zero),
            4,
            0.4,
            source => 0.4);

        var result = GetResult(Calculate(matches)).Precipitation;

        Assert.Equal(1, result.ComparisonCount);
        Assert.Equal(4, result.ComparedHours);
        AssertClose(0.0, result.MeanAbsoluteErrorMillimeters);
    }

    [Fact]
    public void Calculate_Precipitation_AllowsPeriodsAcrossMidnight()
    {
        var matches = new List<ForecastObservationMatch>();

        AddComparison(
            matches,
            7,
            1,
            new DateTimeOffset(2026, 10, 20, 21, 0, 0, TimeSpan.Zero),
            6,
            1.2,
            source => 1.5);

        var result = GetResult(Calculate(matches)).Precipitation;

        Assert.Equal(1, result.ComparisonCount);
        Assert.Equal(6, result.ComparedHours);
        AssertClose(0.3, result.MeanAbsoluteErrorMillimeters);
        AssertClose(0.05, result.MeanAbsoluteErrorMillimetersPerHour);
    }

    [Fact]
    public void Calculate_MissingForecastSourceRejectsUnfairComparison()
    {
        var matches = CreateMatches(
            1,
            1,
            index => 10,
            (index, source, observed) => observed)
            .Where(match => match.SourceKey != "dwd-icon")
            .ToArray();

        Assert.Throws<InvalidOperationException>(() =>
            Calculate(matches));
    }

    [Fact]
    public void Calculate_DuplicateForecastSourceRejectsComparison()
    {
        var matches = CreateMatches(
            1,
            1,
            index => 10,
            (index, source, observed) => observed);

        matches.Add(matches[0]);

        Assert.Throws<InvalidOperationException>(() =>
            Calculate(matches));
    }

    [Fact]
    public void Calculate_DifferentObservationIdsRejectsComparison()
    {
        var matches = CreateMatches(
            1,
            1,
            index => 10,
            (index, source, observed) => observed);

        var original = matches[0];

        matches[0] = new ForecastObservationMatch(
            original.ForecastSnapshotId,
            [Guid.NewGuid()],
            original.SourceKey,
            original.LocationName,
            original.StationId,
            original.ParameterId,
            original.ForecastRetrievedAtUtc,
            original.ObservedAtUtc,
            original.IntervalStartUtc,
            original.ForecastHorizonDays,
            original.ForecastValue,
            original.ObservedValue);

        Assert.Throws<InvalidOperationException>(() =>
            Calculate(matches));
    }

    [Fact]
    public void Calculate_NegativePrecipitationIsRejected()
    {
        var matches = CreateMatches(
            7,
            1,
            index => -0.1,
            (index, source, observed) => 0);

        Assert.Throws<ArgumentException>(() =>
            Calculate(matches));
    }

    [Fact]
    public void Calculate_UnsupportedParameterIsRejected()
    {
        var matches = CreateMatches(
            99,
            1,
            index => 10,
            (index, source, observed) => observed);

        Assert.Throws<ArgumentException>(() =>
            Calculate(matches));
    }

    private static IReadOnlyList<ForecastAccuracyResult> Calculate(
        IReadOnlyList<ForecastObservationMatch> matches)
    {
        var service = new ForecastAccuracyScoringService();

        return service.Calculate(
            matches,
            LocationName,
            StationId,
            LastObservationDate);
    }

    private static ForecastAccuracyResult GetResult(
        IReadOnlyList<ForecastAccuracyResult> results,
        int horizon = 1)
    {
        return Assert.Single(
            results,
            result =>
                result.SourceKey == "smhi-snow" &&
                result.ForecastHorizonDays == horizon);
    }

    private static void AssertClose(double expected, double? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(expected, actual.Value, 8);
    }

    // Skapar samma observationer för samtliga prognoskällor
    private static List<ForecastObservationMatch> CreateMatches(
        int parameterId,
        int count,
        Func<int, double> observedValue,
        Func<int, string, double, double> forecastValue,
        int hours = 1,
        int horizon = 1)
    {
        var matches = new List<ForecastObservationMatch>();

        for (var index = 0; index < count; index++)
        {
            var observed = observedValue(index);

            AddComparison(
                matches,
                parameterId,
                horizon,
                StartUtc.AddHours(index * hours),
                hours,
                observed,
                source => forecastValue(index, source, observed));
        }

        return matches;
    }

    private static void AddComparison(
        List<ForecastObservationMatch> matches,
        int parameterId,
        int horizon,
        DateTimeOffset startUtc,
        int hours,
        double observedValue,
        Func<string, double> forecastValue)
    {
        var observedAtUtc = startUtc.AddHours(hours);

        var observationIds = Enumerable.Range(
                0,
                parameterId == 7 ? hours : 1)
            .Select(index => Guid.NewGuid())
            .ToArray();

        foreach (var sourceKey in SourceKeys)
        {
            matches.Add(new ForecastObservationMatch(
                Guid.NewGuid(),
                observationIds,
                sourceKey,
                LocationName,
                StationId,
                parameterId,
                startUtc.AddDays(-horizon),
                observedAtUtc,
                parameterId == 7 ? startUtc : null,
                horizon,
                forecastValue(sourceKey),
                observedValue));
        }
    }
}
