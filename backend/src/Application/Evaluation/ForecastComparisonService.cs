using Clarus.Application.Models;
using Clarus.Domain.Locations;

namespace Clarus.Application.Evaluation;

// Hämtar jämförelser mellan prognoser och uppmätt väder för ett dygn
public class ForecastComparisonService
{
    private const int MinForecastHorizonDays = 1;
    private const int MaxForecastHorizonDays = 7;

    private readonly ForecastObservationMatchingService _matchingService;
    private readonly TimeProvider _timeProvider;
    private readonly TimeZoneInfo _timeZone;

    public ForecastComparisonService(
        ForecastObservationMatchingService matchingService,
        TimeProvider timeProvider,
        TimeZoneInfo timeZone)
    {
        _matchingService = matchingService
            ?? throw new ArgumentNullException(nameof(matchingService));

        _timeProvider = timeProvider
            ?? throw new ArgumentNullException(nameof(timeProvider));

        _timeZone = timeZone
            ?? throw new ArgumentNullException(nameof(timeZone));
    }

    // Returnerar endast jämförelser för vald väderdag och prognoshorisont
    public async Task<(
        DateOnly Date,
        IReadOnlyList<ForecastObservationMatch> Matches)> GetComparisonsAsync(
        string locationName,
        string stationId,
        GeographicCoordinate requestedCoordinate,
        int horizonDays,
        DateOnly? observationDate = null,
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

        cancellationToken.ThrowIfCancellationRequested();

        locationName = locationName.Trim();
        stationId = stationId.Trim();

        // Endast avslutade kalenderdagar i svensk tid kan jämföras
        var swedishNow = TimeZoneInfo.ConvertTime(
            _timeProvider.GetUtcNow(),
            _timeZone);

        var lastCompleteDate = DateOnly
            .FromDateTime(swedishNow.DateTime)
            .AddDays(-1);

        var selectedDate = observationDate ?? lastCompleteDate;

        // Matchningen behöver kunna gå sju dagar bakåt
        if (selectedDate < DateOnly.MinValue.AddDays(7) ||
            selectedDate > lastCompleteDate)
        {
            throw new ArgumentOutOfRangeException(
                nameof(observationDate),
                "Comparison date must be a completed Swedish calendar day.");
        }

        var matches = await _matchingService.GetMatchesAsync(
            locationName,
            stationId,
            requestedCoordinate.Latitude,
            requestedCoordinate.Longitude,
            selectedDate,
            selectedDate,
            cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        return SelectComparisons(matches, horizonDays, selectedDate, cancellationToken);
    }

    // Väljer jämförelser ur ett redan matchat underlag för en svensk väderdag
    public (DateOnly Date, IReadOnlyList<ForecastObservationMatch> Matches)
        SelectComparisons(
            IReadOnlyList<ForecastObservationMatch> matches,
            int horizonDays,
            DateOnly selectedDate,
            CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(matches);

        if (horizonDays is < MinForecastHorizonDays or > MaxForecastHorizonDays)
        {
            throw new ArgumentOutOfRangeException(nameof(horizonDays));
        }

        if (selectedDate == default)
        {
            throw new ArgumentException("Comparison date is required.", nameof(selectedDate));
        }

        cancellationToken.ThrowIfCancellationRequested();

        // Nederbördsperioder hör till dagen då perioden börjar
        var selectedMatches = matches
            .Where(match =>
            {
                if (match.ForecastHorizonDays != horizonDays)
                {
                    return false;
                }

                var comparisonTime =
                    match.IntervalStartUtc ?? match.ObservedAtUtc;

                var swedishTime = TimeZoneInfo.ConvertTime(
                    comparisonTime,
                    _timeZone);

                return DateOnly.FromDateTime(swedishTime.DateTime)
                    == selectedDate;
            })
            .OrderBy(match =>
                match.IntervalStartUtc ?? match.ObservedAtUtc)
            .ThenBy(match => match.ObservedAtUtc)
            .ThenBy(match => match.ParameterId)
            .ThenBy(match => match.SourceKey, StringComparer.Ordinal)
            .ToArray();

        return (
            selectedDate,
            Array.AsReadOnly(selectedMatches));
    }
}
