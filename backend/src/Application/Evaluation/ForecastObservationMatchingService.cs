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
    public Task<IReadOnlyList<ForecastObservationMatch>> GetMatchesAsync(
        string locationName,
        string stationId,
        double requestedLatitude,
        double requestedLongitude,
        DateOnly lastCompleteObservationDate,
        CancellationToken cancellationToken = default)
    {
        if (lastCompleteObservationDate == default)
        {
            throw new ArgumentException(
                "Last complete observation date is required.",
                nameof(lastCompleteObservationDate));
        }

        return GetMatchesAsync(
            locationName,
            stationId,
            requestedLatitude,
            requestedLongitude,
            lastCompleteObservationDate.AddDays(-(HistoryDays - 1)),
            lastCompleteObservationDate,
            cancellationToken);
    }

    // Hämtar och matchar väderdagar inom en vald historikperiod
    public async Task<IReadOnlyList<ForecastObservationMatch>> GetMatchesAsync(
        string locationName,
        string stationId,
        double requestedLatitude,
        double requestedLongitude,
        DateOnly firstObservationDate,
        DateOnly lastCompleteObservationDate,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(locationName) ||
            string.IsNullOrWhiteSpace(stationId))
        {
            throw new ArgumentException(
                "Location name and station ID are required.");
        }

        if (firstObservationDate == default)
        {
            throw new ArgumentException(
                "First observation date is required.",
                nameof(firstObservationDate));
        }

        if (lastCompleteObservationDate == default)
        {
            throw new ArgumentException(
                "Last complete observation date is required.",
                nameof(lastCompleteObservationDate));
        }

        if (firstObservationDate > lastCompleteObservationDate)
        {
            throw new ArgumentException(
                "First observation date must not be after last observation date.",
                nameof(firstObservationDate));
        }

        _ = new GeographicCoordinate(
            requestedLatitude,
            requestedLongitude);

        var observationFromUtc = ToUtc(firstObservationDate);
        var observationEndUtc =
            ToUtc(lastCompleteObservationDate.AddDays(1));

        // Prognoserna kan ha hämtats upp till sju dagar före väderdagen
        var forecastFromUtc = ToUtc(
            firstObservationDate.AddDays(-MaxForecastHorizonDays));

        cancellationToken.ThrowIfCancellationRequested();

        var snapshotsByDate =
            new Dictionary<(string SourceKey, DateOnly Date), ForecastSnapshot>();

        // De sex oberoende historikfrågorna kan hämtas samtidigt.
        var forecastTasks = ForecastSources.Select(sourceKey =>
            _forecastRepository.GetHistoryAsync(
                sourceKey,
                requestedLatitude,
                requestedLongitude,
                forecastFromUtc,
                observationEndUtc.AddTicks(-1),
                cancellationToken)).ToArray();

        var observationTasks = ParameterIds.Select(parameterId =>
            _observationRepository.GetHistoryAsync(
                stationId,
                parameterId,
                observationFromUtc,
                // Nederbörd som börjar före och slutar vid nästa dags midnatt ingår.
                parameterId == 7
                    ? observationEndUtc
                    : observationEndUtc.AddTicks(-1),
                cancellationToken)).ToArray();

        await Task.WhenAll(
            forecastTasks.Cast<Task>().Concat(observationTasks));

        for (var sourceIndex = 0; sourceIndex < ForecastSources.Length; sourceIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var sourceKey = ForecastSources[sourceIndex];
            var snapshots = await forecastTasks[sourceIndex];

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

        for (var parameterIndex = 0; parameterIndex < ParameterIds.Length; parameterIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var parameterId = ParameterIds[parameterIndex];
            var observations = await observationTasks[parameterIndex];

            if (parameterId == 7)
            {
                AddPrecipitationMatches(
                    matches,
                    snapshotsByDate,
                    observations,
                    locationName.Trim(),
                    stationId.Trim(),
                    firstObservationDate,
                    lastCompleteObservationDate,
                    observationFromUtc,
                    observationEndUtc,
                    cancellationToken);
            }
            else
            {
                AddHourlyMatches(
                    matches,
                    snapshotsByDate,
                    observations,
                    locationName.Trim(),
                    stationId.Trim(),
                    parameterId,
                    cancellationToken);
            }
        }

        return matches
            .OrderBy(match => match.ObservedAtUtc)
            .ThenBy(match => match.ParameterId)
            .ThenBy(match => match.ForecastHorizonDays)
            .ThenBy(match => match.SourceKey)
            .ToArray();
    }

    // Matchar temperatur och vind per observationstimme
    private void AddHourlyMatches(
        List<ForecastObservationMatch> matches,
        Dictionary<(string SourceKey, DateOnly Date), ForecastSnapshot> snapshotsByDate,
        IReadOnlyList<WeatherObservation> observations,
        string locationName,
        string stationId,
        int parameterId,
        CancellationToken cancellationToken)
    {
        foreach (var observation in observations)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Endast observationer med godkänd kvalitetsmarkering
            if (!IsApproved(observation))
            {
                continue;
            }

            var observationDate = GetSwedishDate(
                observation.ObservedAtUtc);

            for (var horizon = 1;
                horizon <= MaxForecastHorizonDays;
                horizon++)
            {
                var collectionDate = observationDate.AddDays(-horizon);
                var matchesForHour = new List<ForecastObservationMatch>(
                    ForecastSources.Length);

                foreach (var sourceKey in ForecastSources)
                {
                    if (!snapshotsByDate.TryGetValue(
                        (sourceKey, collectionDate),
                        out var snapshot))
                    {
                        break;
                    }

                    if (snapshot.RetrievedAtUtc >= observation.ObservedAtUtc)
                    {
                        break;
                    }

                    var forecast = snapshot.Values.FirstOrDefault(
                        value => value.ValidAtUtc == observation.ObservedAtUtc);

                    var forecastValue = parameterId switch
                    {
                        1 => forecast?.TemperatureCelsius,
                        4 => forecast?.WindSpeedMetersPerSecond,
                        _ => null
                    };

                    if (!forecastValue.HasValue)
                    {
                        break;
                    }

                    matchesForHour.Add(new ForecastObservationMatch(
                        snapshot.Id,
                        [observation.Id],
                        sourceKey,
                        locationName,
                        stationId,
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

    // Bygger nederbördsperioder som samtliga prognoskällor kan täcka utan luckor
    private void AddPrecipitationMatches(
        List<ForecastObservationMatch> matches,
        Dictionary<(string SourceKey, DateOnly Date), ForecastSnapshot> snapshotsByDate,
        IReadOnlyList<WeatherObservation> observations,
        string locationName,
        string stationId,
        DateOnly firstObservationDate,
        DateOnly lastCompleteObservationDate,
        DateTimeOffset observationFromUtc,
        DateTimeOffset observationEndUtc,
        CancellationToken cancellationToken)
    {
        var usedObservationIdsByHorizon = Enumerable.Range(1, MaxForecastHorizonDays)
            .ToDictionary(horizon => horizon, _ => new HashSet<Guid>());

        var approvedHours = observations
            .Where(observation =>
                IsApproved(observation) &&
                observation.IntervalStartUtc.HasValue &&
                observation.ObservedAtUtc - observation.IntervalStartUtc.Value ==
                    TimeSpan.FromHours(1))
            .GroupBy(observation => observation.IntervalStartUtc!.Value)
            .Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single());

        for (var observationDate = firstObservationDate;
            observationDate <= lastCompleteObservationDate;
            observationDate = observationDate.AddDays(1))
        {
            cancellationToken.ThrowIfCancellationRequested();

            for (var horizon = 1;
                horizon <= MaxForecastHorizonDays;
                horizon++)
            {
                var collectionDate = observationDate.AddDays(-horizon);
                var snapshots = new List<ForecastSnapshot>(
                    ForecastSources.Length);

                foreach (var sourceKey in ForecastSources)
                {
                    if (snapshotsByDate.TryGetValue(
                        (sourceKey, collectionDate),
                        out var snapshot))
                    {
                        snapshots.Add(snapshot);
                    }
                    else
                    {
                        break;
                    }
                }

                if (snapshots.Count != ForecastSources.Length)
                {
                    continue;
                }

                // Gemensamma gränser förhindrar att en lång prognosperiod delas upp
                HashSet<DateTimeOffset>? sharedBoundaries = null;

                foreach (var snapshot in snapshots)
                {
                    var boundaries = snapshot.Values
                        .Where(value =>
                            value.PrecipitationIntervalStartUtc.HasValue &&
                            value.PrecipitationMillimeters.HasValue)
                        .SelectMany(value => new[]
                        {
                            value.PrecipitationIntervalStartUtc!.Value,
                            value.ValidAtUtc
                        })
                        .ToHashSet();

                    if (sharedBoundaries is null)
                    {
                        sharedBoundaries = boundaries;
                    }
                    else
                    {
                        sharedBoundaries.IntersectWith(boundaries);
                    }
                }

                if (sharedBoundaries is null || sharedBoundaries.Count < 2)
                {
                    continue;
                }

                var orderedBoundaries = sharedBoundaries
                    .OrderBy(boundary => boundary)
                    .ToArray();

                for (var i = 0; i < orderedBoundaries.Length - 1; i++)
                {
                    var periodStart = orderedBoundaries[i];
                    var periodEnd = orderedBoundaries[i + 1];

                    if (periodStart < observationFromUtc ||
                        periodEnd > observationEndUtc ||
                        GetSwedishDate(periodStart) != observationDate ||
                        snapshots.Any(snapshot =>
                            snapshot.RetrievedAtUtc >= periodStart))
                    {
                        continue;
                    }

                    if (!TrySumObservedPeriod(
                        approvedHours,
                        periodStart,
                        periodEnd,
                        out var observationIds,
                        out var observedValue))
                    {
                        continue;
                    }

                    // Hoppar över perioder med redan använda observationstimmar
                    if (observationIds.Any(
                        id => usedObservationIdsByHorizon[horizon].Contains(id)))
                    {
                        continue;
                    }

                    var forecastValues = new double[snapshots.Count];
                    var allSourcesValid = true;

                    for (var sourceIndex = 0;
                        sourceIndex < snapshots.Count;
                        sourceIndex++)
                    {
                        if (!TrySumForecastPeriod(
                            snapshots[sourceIndex],
                            periodStart,
                            periodEnd,
                            out forecastValues[sourceIndex]))
                        {
                            allSourcesValid = false;
                            break;
                        }
                    }

                    if (!allSourcesValid)
                    {
                        continue;
                    }

                    for (var sourceIndex = 0;
                        sourceIndex < snapshots.Count;
                        sourceIndex++)
                    {
                        var snapshot = snapshots[sourceIndex];

                        matches.Add(new ForecastObservationMatch(
                            snapshot.Id,
                            observationIds,
                            ForecastSources[sourceIndex],
                            locationName,
                            stationId,
                            7,
                            snapshot.RetrievedAtUtc,
                            periodEnd,
                            periodStart,
                            horizon,
                            forecastValues[sourceIndex],
                            observedValue));
                    }

                    usedObservationIdsByHorizon[horizon].UnionWith(observationIds);
                }
            }
        }
    }

    // Kräver samtliga godkända entimmesobservationer inom perioden
    private static bool TrySumObservedPeriod(
        IReadOnlyDictionary<DateTimeOffset, WeatherObservation> approvedHours,
        DateTimeOffset periodStart,
        DateTimeOffset periodEnd,
        out Guid[] observationIds,
        out double sum)
    {
        var ids = new List<Guid>();
        sum = 0;

        for (var hourStart = periodStart;
            hourStart < periodEnd;
            hourStart = hourStart.AddHours(1))
        {
            var hourEnd = hourStart.AddHours(1);

            if (hourEnd > periodEnd ||
                !approvedHours.TryGetValue(hourStart, out var observation) ||
                observation.ObservedAtUtc != hourEnd)
            {
                observationIds = [];
                sum = 0;
                return false;
            }

            ids.Add(observation.Id);
            sum += observation.Value;
        }

        observationIds = ids.ToArray();
        return ids.Count > 0;
    }

    // Summerar bara hela prognosintervall utan överlapp eller uppskattade värden
    private static bool TrySumForecastPeriod(
        ForecastSnapshot snapshot,
        DateTimeOffset periodStart,
        DateTimeOffset periodEnd,
        out double sum)
    {
        sum = 0;
        var nextStart = periodStart;

        var intervals = snapshot.Values
            .Where(value =>
                value.PrecipitationIntervalStartUtc.HasValue &&
                value.PrecipitationMillimeters.HasValue &&
                value.PrecipitationIntervalStartUtc.Value < periodEnd &&
                value.ValidAtUtc > periodStart)
            .OrderBy(value => value.PrecipitationIntervalStartUtc)
            .ToArray();

        foreach (var interval in intervals)
        {
            if (interval.PrecipitationIntervalStartUtc != nextStart ||
                interval.ValidAtUtc > periodEnd)
            {
                sum = 0;
                return false;
            }

            sum += interval.PrecipitationMillimeters!.Value;
            nextStart = interval.ValidAtUtc;
        }

        return intervals.Length > 0 && nextStart == periodEnd;
    }

    private static bool IsApproved(WeatherObservation observation) =>
        string.Equals(
            observation.Quality,
            "G",
            StringComparison.OrdinalIgnoreCase);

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
