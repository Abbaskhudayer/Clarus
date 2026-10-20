using Clarus.Application.Interfaces.Persistence;
using Clarus.Application.Models;
using Clarus.Domain.Forecasts;
using Clarus.Domain.Locations;
using Clarus.Domain.Observations;

namespace Clarus.Application.Evaluation;

// Matchar historiska prognoser mot observationer på samma jämförelseunderlag
public class ForecastObservationMatchingService
{
    private const int HistoryDays = 30; 
    private const int MaxForecastHorizonDays = 7; 

    private static readonly string[] ForecastSources =
    [
        "smhi-snow",
        "met-norway",
        "dwd-icon"
    ];

    private static readonly int[] ParameterIds = [1, 4, 7];

    private readonly IForecastRepository _forecastRepository;
    private readonly IObservationRepository _observationRepository;
    private readonly TimeZoneInfo _timeZone;

    public ForecastObservationMatchingService(
        IForecastRepository forecastRepository,
        IObservationRepository observationRepository,
        TimeZoneInfo timeZone)
    {
        _forecastRepository = forecastRepository
            ?? throw new ArgumentNullException(nameof(forecastRepository));

        _observationRepository = observationRepository
            ?? throw new ArgumentNullException(nameof(observationRepository));

        _timeZone = timeZone
            ?? throw new ArgumentNullException(nameof(timeZone));
    }

    // Hämtar och matchar de senaste 30 avslutade väderdagarna
    public async Task<IReadOnlyList<ForecastObservationMatch>> GetMatchesAsync(
        string locationName,
        string stationId,
        double requestedLatitude,
        double requestedLongitude,
        DateOnly lastCompleteObservationDate,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(locationName) ||
            string.IsNullOrWhiteSpace(stationId))
        {
            throw new ArgumentException(
                "Location name and station ID are required.");
        }

        if (lastCompleteObservationDate == default)
        {
            throw new ArgumentException(
                "Last complete observation date is required.",
                nameof(lastCompleteObservationDate));
        }

        _ = new GeographicCoordinate(
            requestedLatitude,
            requestedLongitude);

        var firstObservationDate =
            lastCompleteObservationDate.AddDays(-(HistoryDays - 1));

        var observationFromUtc = ToUtc(firstObservationDate);

        var observationToUtc =
            ToUtc(lastCompleteObservationDate.AddDays(1))
                .AddTicks(-1);

        // Prognoserna kan ha hämtats upp till sju dagar före väderdagen
        var forecastFromUtc = ToUtc(
            firstObservationDate.AddDays(-MaxForecastHorizonDays));

        var snapshotsByDate =
            new Dictionary<(string SourceKey, DateOnly Date), ForecastSnapshot>();

        foreach (var sourceKey in ForecastSources)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var snapshots = await _forecastRepository.GetHistoryAsync(
                sourceKey,
                requestedLatitude,
                requestedLongitude,
                forecastFromUtc,
                observationToUtc,
                cancellationToken);

            // Väljer första sparade prognosen per källa och svensk kalenderdag
            foreach (var snapshot in snapshots
                .OrderBy(item => item.RetrievedAtUtc)
                .ThenBy(item => item.Id))
            {
                var collectionDate = GetSwedishDate(
                    snapshot.RetrievedAtUtc);

                snapshotsByDate.TryAdd(
                    (sourceKey, collectionDate),
                    snapshot);
            }
        }

        var matches = new List<ForecastObservationMatch>();

        foreach (var parameterId in ParameterIds)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var observations = await _observationRepository.GetHistoryAsync(
                stationId,
                parameterId,
                observationFromUtc,
                observationToUtc,
                cancellationToken);

            foreach (var observation in observations)
            {
                // Endast observationer med godkänd kvalitetsmarkering
                if (!string.Equals(
                    observation.Quality,
                    "G",
                    StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var observationDate = GetSwedishDate(
                    observation.ObservedAtUtc);

                for (var horizon = 1;
                    horizon <= MaxForecastHorizonDays;
                    horizon++)
                {
                    var collectionDate =
                        observationDate.AddDays(-horizon);

                    var matchesForHour =
                        new List<ForecastObservationMatch>(
                            ForecastSources.Length);

                    foreach (var sourceKey in ForecastSources)
                    {
                        if (!snapshotsByDate.TryGetValue(
                            (sourceKey, collectionDate),
                            out var snapshot))
                        {
                            break;
                        }

                        if (snapshot.RetrievedAtUtc >=
                            observation.ObservedAtUtc)
                        {
                            break;
                        }

                        var forecast = snapshot.Values.FirstOrDefault(
                            value => value.ValidAtUtc ==
                                observation.ObservedAtUtc);

                        if (forecast is null)
                        {
                            break;
                        }

                        var forecastValue = GetForecastValue(
                            forecast,
                            observation);

                        if (!forecastValue.HasValue)
                        {
                            break;
                        }

                        matchesForHour.Add(
                            new ForecastObservationMatch(
                                snapshot.Id,
                                observation.Id,
                                sourceKey,
                                locationName.Trim(),
                                stationId.Trim(),
                                parameterId,
                                snapshot.RetrievedAtUtc,
                                observation.ObservedAtUtc,
                                observation.IntervalStartUtc,
                                horizon,
                                forecastValue.Value,
                                observation.Value));
                    }

                    // Alla tre källor måste kunna jämföras mot samma observation
                    if (matchesForHour.Count == ForecastSources.Length)
                    {
                        matches.AddRange(matchesForHour);
                    }
                }
            }
        }

        return matches
            .OrderBy(match => match.ObservedAtUtc)
            .ThenBy(match => match.ParameterId)
            .ThenBy(match => match.ForecastHorizonDays)
            .ThenBy(match => match.SourceKey)
            .ToArray();
    }

    // Hämtar rätt prognosvärde och kontrollerar nederbördens tidsintervall
    private static double? GetForecastValue(
        ForecastTimePoint forecast,
        WeatherObservation observation)
    {
        switch (observation.ParameterId)
        {
            case 1:
                return forecast.TemperatureCelsius;

            case 4:
                return forecast.WindSpeedMetersPerSecond;

            case 7:
                if (!observation.IntervalStartUtc.HasValue ||
                    observation.ObservedAtUtc -
                    observation.IntervalStartUtc.Value !=
                    TimeSpan.FromHours(1))
                {
                    return null;
                }

                if (forecast.PrecipitationIntervalStartUtc !=
                    observation.IntervalStartUtc)
                {
                    return null;
                }

                return forecast.PrecipitationMillimeters;

            default:
                return null;
        }
    }

    // Använder svensk kalenderdag även vid sommar- och vintertid
    private DateOnly GetSwedishDate(DateTimeOffset timestamp)
    {
        var localTime = TimeZoneInfo.ConvertTime(
            timestamp,
            _timeZone);

        return DateOnly.FromDateTime(localTime.Date);
    }

    // Omvandlar svensk midnatt till UTC för historikfrågorna
    private DateTimeOffset ToUtc(DateOnly date)
    {
        var localMidnight = date.ToDateTime(TimeOnly.MinValue);

        var utcTime = TimeZoneInfo.ConvertTimeToUtc(
            localMidnight,
            _timeZone);

        return new DateTimeOffset(utcTime);
    }
}