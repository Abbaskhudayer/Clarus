using Clarus.Application.Models;
using Clarus.Domain.Locations;

namespace Clarus.Application.Evaluation;

// Sammanställer historiska träffsäkerhetsbetyg över rullande 30-dagarsperioder
public class AccuracyHistoryService
{
    private const int RollingWindowDays = 30;
    private const int MinForecastHorizonDays = 1;
    private const int MaxForecastHorizonDays = 7;

    private static readonly int[] SupportedDisplayDays =
    [
        7, 14, 21, 30
    ];

    private readonly ForecastObservationMatchingService _matchingService;
    private readonly ForecastAccuracyScoringService _scoringService;
    private readonly TimeProvider _timeProvider;
    private readonly TimeZoneInfo _timeZone;

    public AccuracyHistoryService(
        ForecastObservationMatchingService matchingService,
        ForecastAccuracyScoringService scoringService,
        TimeProvider timeProvider,
        TimeZoneInfo timeZone)
    {
        _matchingService = matchingService
            ?? throw new ArgumentNullException(nameof(matchingService));

        _scoringService = scoringService
            ?? throw new ArgumentNullException(nameof(scoringService));

        _timeProvider = timeProvider
            ?? throw new ArgumentNullException(nameof(timeProvider));

        _timeZone = timeZone
            ?? throw new ArgumentNullException(nameof(timeZone));
    }

    // Hämtar historiska betyg för vald ort, prognosdag och visningsperiod
    public async Task<AccuracyHistoryResult> GetHistoryAsync(
        string locationName,
        string stationId,
        GeographicCoordinate requestedCoordinate,
        int horizonDays,
        int days,
        CancellationToken cancellationToken = default)
    {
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

        ArgumentNullException.ThrowIfNull(requestedCoordinate);

        if (horizonDays is < MinForecastHorizonDays or > MaxForecastHorizonDays)
        {
            throw new ArgumentOutOfRangeException(
                nameof(horizonDays),
                "Forecast horizon must be between 1 and 7.");
        }

        if (!SupportedDisplayDays.Contains(days))
        {
            throw new ArgumentOutOfRangeException(
                nameof(days),
                "History days must be 7, 14, 21 or 30.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        locationName = locationName.Trim();
        stationId = stationId.Trim();

        // Använder senaste avslutade kalenderdagen i svensk tid
        var swedishNow = TimeZoneInfo.ConvertTime(
            _timeProvider.GetUtcNow(),
            _timeZone);

        var lastDate = DateOnly
            .FromDateTime(swedishNow.DateTime)
            .AddDays(-1);

        var firstDate = lastDate.AddDays(-(days - 1));

        // Hämtar även dagarna som behövs för det första rullande betyget
        var firstObservationDate = firstDate.AddDays(
            -(RollingWindowDays - 1));

        var matches = await _matchingService.GetMatchesAsync(
            locationName,
            stationId,
            requestedCoordinate.Latitude,
            requestedCoordinate.Longitude,
            firstObservationDate,
            lastDate,
            cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        // Grupperar jämförelser efter svensk väderdag
        var matchesByDate = matches.ToLookup(match =>
        {
            var comparisonTime =
                match.IntervalStartUtc ?? match.ObservedAtUtc;

            var swedishTime = TimeZoneInfo.ConvertTime(
                comparisonTime,
                _timeZone);

            return DateOnly.FromDateTime(swedishTime.DateTime);
        });

        var points = new List<AccuracyHistoryPoint>(days * 3);

        for (var dayIndex = 0; dayIndex < days; dayIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var windowEndDate = firstDate.AddDays(dayIndex);
            var windowStartDate = windowEndDate.AddDays(
                -(RollingWindowDays - 1));

            var windowMatches = new List<ForecastObservationMatch>();

            // Samlar endast jämförelser som tillhör aktuellt 30-dagarsfönster
            for (var date = windowStartDate;
                date <= windowEndDate;
                date = date.AddDays(1))
            {
                windowMatches.AddRange(matchesByDate[date]);
            }

            // Återanvänder samma poängberäkning som rankingen
            var accuracyResults = _scoringService.Calculate(
                windowMatches,
                locationName,
                stationId,
                windowEndDate);

            foreach (var accuracy in accuracyResults.Where(result =>
                result.ForecastHorizonDays == horizonDays))
            {
                points.Add(new AccuracyHistoryPoint(
                    windowEndDate,
                    accuracy.SourceKey,
                    accuracy.TotalScore,
                    accuracy.TotalScoreUnavailableReason,
                    accuracy.Temperature.AccuracyScore,
                    accuracy.Temperature.ComparisonCount,
                    accuracy.Wind.AccuracyScore,
                    accuracy.Wind.ComparisonCount,
                    accuracy.Precipitation.AccuracyScore,
                    accuracy.Precipitation.ComparisonCount));
            }
        }

        return new AccuracyHistoryResult(
            locationName,
            stationId,
            horizonDays,
            RollingWindowDays,
            firstDate,
            lastDate,
            points.AsReadOnly());
    }
}
