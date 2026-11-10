using Clarus.Application.Models;

namespace Clarus.Application.Evaluation;

// Beräknar träffsäkerhet från redan matchade prognoser och observationer
public class ForecastAccuracyScoringService
{
    private const int HistoryDays = 30;
    private const int MaxForecastHorizonDays = 7;
    private const int MinimumRequiredComparisons = 24;
    private const double TemperatureTolerance = 2.0;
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

    // Beräknar resultaten för alla tre källor och prognosdag 1–7
    public IReadOnlyList<ForecastAccuracyResult> Calculate(
        IReadOnlyList<ForecastObservationMatch> matches,
        string locationName,
        string stationId,
        DateOnly lastCompleteObservationDate)
    {
        ArgumentNullException.ThrowIfNull(matches);

        if (string.IsNullOrWhiteSpace(locationName))
        {
            throw new ArgumentException(
                "Location name is required.",
                nameof(locationName));
        }

        if (string.IsNullOrWhiteSpace(stationId))
        {
            throw new ArgumentException(
                "Station ID is required.",
                nameof(stationId));
        }

        if (lastCompleteObservationDate == default)
        {
            throw new ArgumentException(
                "Last complete observation date is required.",
                nameof(lastCompleteObservationDate));
        }

        locationName = locationName.Trim();
        stationId = stationId.Trim();

        ValidateMatches(matches, locationName, stationId);

        var firstObservationDate =
            lastCompleteObservationDate.AddDays(-(HistoryDays - 1));

        var results = new List<ForecastAccuracyResult>(
            SourceKeys.Length * MaxForecastHorizonDays);

        for (var horizon = 1; horizon <= MaxForecastHorizonDays; horizon++)
        {
            foreach (var sourceKey in SourceKeys)
            {
                var sourceMatches = matches
                    .Where(match =>
                        match.SourceKey == sourceKey &&
                        match.ForecastHorizonDays == horizon)
                    .ToArray();

                var temperature = CalculateParameterAccuracy(
                    sourceMatches,
                    parameterId: 1,
                    TemperatureTolerance);

                var wind = CalculateParameterAccuracy(
                    sourceMatches,
                    parameterId: 4,
                    WindTolerance);

                var precipitation =
                    CalculatePrecipitationAccuracy(sourceMatches);

                // Totalpoängen kräver samtliga tre delpoäng
                double? totalScore = null;
                string? unavailableReason = null;

                if (temperature.AccuracyScore.HasValue &&
                    wind.AccuracyScore.HasValue &&
                    precipitation.AccuracyScore.HasValue)
                {
                    totalScore =
                        (temperature.AccuracyScore.Value +
                         wind.AccuracyScore.Value +
                         precipitation.AccuracyScore.Value) / 3.0;
                }
                else
                {
                    var missingParameters = new List<string>();

                    if (!temperature.AccuracyScore.HasValue)
                    {
                        missingParameters.Add("temperatur");
                    }

                    if (!wind.AccuracyScore.HasValue)
                    {
                        missingParameters.Add("vind");
                    }

                    if (!precipitation.AccuracyScore.HasValue)
                    {
                        missingParameters.Add("nederbörd");
                    }

                    unavailableReason =
                        "Totalbetyget kan inte beräknas ännu. Resultat saknas för " +
                        string.Join(", ", missingParameters) + ".";
                }

                results.Add(new ForecastAccuracyResult
                {
                    SourceKey = sourceKey,
                    LocationName = locationName,
                    StationId = stationId,
                    ForecastHorizonDays = horizon,
                    FirstObservationDate = firstObservationDate,
                    LastObservationDate = lastCompleteObservationDate,
                    Temperature = temperature,
                    Wind = wind,
                    Precipitation = precipitation,
                    TotalScore = totalScore,
                    TotalScoreUnavailableReason = unavailableReason
                });
            }
        }

        return results;
    }

    // Beräknar träffandel och MAE för temperatur eller vind
    private static ForecastParameterAccuracyResult CalculateParameterAccuracy(
        IReadOnlyList<ForecastObservationMatch> matches,
        int parameterId,
        double tolerance)
    {
        var parameterMatches = matches
            .Where(match => match.ParameterId == parameterId)
            .ToArray();

        var comparisonCount = parameterMatches.Length;

        var hitCount = parameterMatches.Count(match =>
            Math.Abs(match.ForecastValue - match.ObservedValue) <=
            tolerance + ComparisonEpsilon);

        double? hitRate = comparisonCount > 0
            ? (double)hitCount / comparisonCount
            : null;

        double? meanAbsoluteError = comparisonCount > 0
            ? parameterMatches.Average(match =>
                Math.Abs(match.ForecastValue - match.ObservedValue))
            : null;

        var sufficientData =
            comparisonCount >= MinimumRequiredComparisons;

        double? accuracyScore = sufficientData
            ? hitRate!.Value * 10.0
            : null;

        return new ForecastParameterAccuracyResult
        {
            ParameterId = parameterId,
            ComparisonCount = comparisonCount,
            MinimumRequiredComparisons = MinimumRequiredComparisons,
            HitCount = hitCount,
            HitRate = hitRate,
            Tolerance = tolerance,
            MeanAbsoluteError = meanAbsoluteError,
            AccuracyScore = accuracyScore,
            AccuracyScoreUnavailableReason = sufficientData
                ? null
                : $"För få jämförelser för att beräkna ett tillförlitligt betyg. Minst {MinimumRequiredComparisons} krävs."
        };
    }

    // Beräknar mängdträffar, MAE, Balanced Accuracy och falsklarm
    private static ForecastPrecipitationAccuracyResult
        CalculatePrecipitationAccuracy(
            IReadOnlyList<ForecastObservationMatch> matches)
    {
        var precipitationMatches = matches
            .Where(match => match.ParameterId == 7)
            .ToArray();

        var comparisonCount = precipitationMatches.Length;
        var comparedHours = 0;
        var amountHitCount = 0;
        var truePositiveCount = 0;
        var trueNegativeCount = 0;
        var falsePositiveCount = 0;
        var falseNegativeCount = 0;

        var totalAbsoluteError = 0.0;
        var totalHourlyAbsoluteError = 0.0;

        foreach (var match in precipitationMatches)
        {
            var hours = GetPrecipitationHours(match);
            comparedHours += hours;

            var absoluteError =
                Math.Abs(match.ForecastValue - match.ObservedValue);

            totalAbsoluteError += absoluteError;
            totalHourlyAbsoluteError += absoluteError / hours;

            // Timtoleransen anpassas till hela jämförelseperioden
            if (absoluteError <=
                PrecipitationTolerancePerHour * hours +
                ComparisonEpsilon)
            {
                amountHitCount++;
            }

            var forecastRain =
                match.ForecastValue > RainThresholdPerHour * hours;

            var observedRain =
                match.ObservedValue > RainThresholdPerHour * hours;

            if (forecastRain && observedRain)
            {
                truePositiveCount++;
            }
            else if (!forecastRain && !observedRain)
            {
                trueNegativeCount++;
            }
            else if (forecastRain)
            {
                falsePositiveCount++;
            }
            else
            {
                falseNegativeCount++;
            }
        }

        double? amountHitRate = comparisonCount > 0
            ? (double)amountHitCount / comparisonCount
            : null;

        double? meanAbsoluteError = comparisonCount > 0
            ? totalAbsoluteError / comparisonCount
            : null;

        double? meanHourlyAbsoluteError = comparisonCount > 0
            ? totalHourlyAbsoluteError / comparisonCount
            : null;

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

        double? balancedAccuracy =
            sensitivity.HasValue && specificity.HasValue
                ? (sensitivity.Value + specificity.Value) / 2.0
                : null;

        // FAR visar andelen falsklarm av alla prognostiserade regnperioder
        double? falseAlarmRatio = forecastRainCount > 0
            ? (double)falsePositiveCount / forecastRainCount
            : null;

        double? accuracyScore = null;
        string? unavailableReason = null;

        if (comparisonCount < MinimumRequiredComparisons)
        {
            unavailableReason =
                $"För få jämförelser för att beräkna ett tillförlitligt betyg. Minst {MinimumRequiredComparisons} krävs.";
        }
        else if (!balancedAccuracy.HasValue)
        {
            unavailableReason =
                "Nederbördsbetyget kan inte beräknas eftersom observationerna saknar regn eller uppehåll.";
        }
        else
        {
            accuracyScore =
                (amountHitRate!.Value + balancedAccuracy.Value) / 2.0 * 10.0;
        }

        return new ForecastPrecipitationAccuracyResult
        {
            ComparisonCount = comparisonCount,
            MinimumRequiredComparisons = MinimumRequiredComparisons,
            ComparedHours = comparedHours,
            AmountHitCount = amountHitCount,
            AmountHitRate = amountHitRate,
            AmountToleranceMillimetersPerHour =
                PrecipitationTolerancePerHour,
            RainThresholdMillimetersPerHour = RainThresholdPerHour,
            MeanAbsoluteErrorMillimeters = meanAbsoluteError,
            MeanAbsoluteErrorMillimetersPerHour = meanHourlyAbsoluteError,
            TruePositiveCount = truePositiveCount,
            TrueNegativeCount = trueNegativeCount,
            FalsePositiveCount = falsePositiveCount,
            FalseNegativeCount = falseNegativeCount,
            Sensitivity = sensitivity,
            Specificity = specificity,
            BalancedAccuracy = balancedAccuracy,
            FalseAlarmRatio = falseAlarmRatio,
            AccuracyScore = accuracyScore,
            AccuracyScoreUnavailableReason = unavailableReason
        };
    }

    // Kontrollerar att alla tre källor delar samma jämförelseunderlag
    private static void ValidateMatches(
        IReadOnlyList<ForecastObservationMatch> matches,
        string locationName,
        string stationId)
    {
        foreach (var match in matches)
        {
            if (match.LocationName != locationName ||
                match.StationId != stationId)
            {
                throw new ArgumentException(
                    "Matches must belong to the requested location and station.",
                    nameof(matches));
            }

            if (!SourceKeys.Contains(match.SourceKey))
            {
                throw new ArgumentException(
                    "An unsupported forecast source was found.",
                    nameof(matches));
            }

            if (match.ParameterId is not (1 or 4 or 7) ||
                match.ForecastHorizonDays is < 1 or > MaxForecastHorizonDays)
            {
                throw new ArgumentException(
                    "An unsupported parameter or forecast horizon was found.",
                    nameof(matches));
            }

            if (!double.IsFinite(match.ForecastValue) ||
                !double.IsFinite(match.ObservedValue))
            {
                throw new ArgumentException(
                    "Forecast and observation values must be finite.",
                    nameof(matches));
            }

            if (match.ParameterId == 7)
            {
                if (match.ForecastValue < 0 || match.ObservedValue < 0)
                {
                    throw new ArgumentException(
                        "Precipitation values cannot be negative.",
                        nameof(matches));
                }

                _ = GetPrecipitationHours(match);
            }
            else if (match.IntervalStartUtc.HasValue ||
                     match.ObservationIds.Count != 1)
            {
                throw new ArgumentException(
                    "Temperature and wind require one point observation.",
                    nameof(matches));
            }

            var comparisonStart =
                match.IntervalStartUtc ?? match.ObservedAtUtc;

            if (match.ForecastRetrievedAtUtc >= comparisonStart)
            {
                throw new ArgumentException(
                    "Forecasts must be retrieved before their comparison time.",
                    nameof(matches));
            }
        }

        foreach (var group in matches.GroupBy(match => new
        {
            match.ParameterId,
            match.ForecastHorizonDays,
            match.IntervalStartUtc,
            match.ObservedAtUtc
        }))
        {
            var groupedMatches = group.ToArray();

            if (groupedMatches.Length != SourceKeys.Length ||
                groupedMatches
                    .Select(match => match.SourceKey)
                    .Distinct(StringComparer.Ordinal)
                    .Count() != SourceKeys.Length)
            {
                throw new InvalidOperationException(
                    "Every comparison must contain exactly the three forecast sources.");
            }

            var reference = groupedMatches[0];

            if (groupedMatches.Any(match =>
                match.ObservedValue != reference.ObservedValue ||
                !match.ObservationIds.SequenceEqual(reference.ObservationIds)))
            {
                throw new InvalidOperationException(
                    "Forecast sources must use identical observations.");
            }
        }
    }

    // Räknar verkliga UTC-timmar även vid tidsomställning
    private static int GetPrecipitationHours(
        ForecastObservationMatch match)
    {
        if (!match.IntervalStartUtc.HasValue)
        {
            throw new ArgumentException(
                "Precipitation requires a comparison period.",
                nameof(match));
        }

        var duration =
            match.ObservedAtUtc - match.IntervalStartUtc.Value;

        if (duration <= TimeSpan.Zero ||
            duration.Ticks % TimeSpan.TicksPerHour != 0 ||
            duration.TotalHours > int.MaxValue)
        {
            throw new ArgumentException(
                "Precipitation periods must contain complete UTC hours.",
                nameof(match));
        }

        var hours = (int)duration.TotalHours;

        if (match.ObservationIds.Count != hours)
        {
            throw new ArgumentException(
                "Every precipitation hour requires one observation.",
                nameof(match));
        }

        return hours;
    }
}
