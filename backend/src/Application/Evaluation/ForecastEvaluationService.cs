using System.Text.Json;
using Clarus.Application.Interfaces.Persistence;
using Clarus.Application.Models;

namespace Clarus.Application.Evaluation;

// Samordnar matchning, poängberäkning och publicering av färdiga resultat
public class ForecastEvaluationService
{
    public const string MethodVersion = "1";

    private readonly ForecastObservationMatchingService _matchingService;
    private readonly AccuracyHistoryService _historyService;
    private readonly ForecastComparisonService _comparisonService;
    private readonly IForecastAccuracyRepository _accuracyRepository;
    private readonly IForecastComparisonRepository _comparisonRepository;
    private readonly TimeProvider _timeProvider;

    public ForecastEvaluationService(
        ForecastObservationMatchingService matchingService,
        AccuracyHistoryService historyService,
        ForecastComparisonService comparisonService,
        IForecastAccuracyRepository accuracyRepository,
        IForecastComparisonRepository comparisonRepository,
        TimeProvider timeProvider)
    {
        _matchingService = matchingService
            ?? throw new ArgumentNullException(nameof(matchingService));
        _historyService = historyService
            ?? throw new ArgumentNullException(nameof(historyService));
        _comparisonService = comparisonService
            ?? throw new ArgumentNullException(nameof(comparisonService));
        _accuracyRepository = accuracyRepository
            ?? throw new ArgumentNullException(nameof(accuracyRepository));
        _comparisonRepository = comparisonRepository
            ?? throw new ArgumentNullException(nameof(comparisonRepository));
        _timeProvider = timeProvider
            ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    // Uppdaterar väderdagar och alla rullande fönster som de påverkar
    public async Task EvaluateAsync(
        IReadOnlyList<ForecastEvaluationLocation> locations,
        DateOnly firstWeatherDate,
        DateOnly lastWeatherDate,
        DateOnly lastCompletedWeatherDate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(locations);

        if (locations.Count == 0 ||
            locations.Any(location =>
                location is null ||
                string.IsNullOrWhiteSpace(location.LocationName) ||
                string.IsNullOrWhiteSpace(location.StationId) ||
                location.RequestedCoordinate is null))
        {
            throw new ArgumentException(
                "At least one complete evaluation location is required.",
                nameof(locations));
        }

        if (firstWeatherDate < DateOnly.MinValue.AddDays(36) ||
            firstWeatherDate > lastWeatherDate ||
            lastWeatherDate > lastCompletedWeatherDate ||
            lastWeatherDate > DateOnly.MaxValue.AddDays(-29))
        {
            throw new ArgumentException(
                "The weather date range must contain completed days with sufficient lookback.");
        }

        var locationKeys = locations.Select(location =>
            location.LocationName.Trim().ToUpperInvariant() + "\0" +
            location.StationId.Trim());

        if (locationKeys.Distinct().Count() != locations.Count)
        {
            throw new ArgumentException(
                "Evaluation locations must be unique.",
                nameof(locations));
        }

        cancellationToken.ThrowIfCancellationRequested();

        var lastAffectedWindowDate =
            lastWeatherDate.AddDays(29) < lastCompletedWeatherDate
                ? lastWeatherDate.AddDays(29)
                : lastCompletedWeatherDate;

        foreach (var location in locations)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var locationName = location.LocationName.Trim();
            var stationId = location.StationId.Trim();
            var current = await _accuracyRepository.GetPublicationAsync(
                locationName, stationId, cancellationToken);

            // Samma matchade underlag används för jämförelser och samtliga betyg
            var matches = await _matchingService.GetMatchesAsync(
                locationName,
                stationId,
                location.RequestedCoordinate.Latitude,
                location.RequestedCoordinate.Longitude,
                firstWeatherDate.AddDays(-29),
                lastAffectedWindowDate,
                cancellationToken);

            var windows = _historyService.CalculateAccuracyWindows(
                matches,
                locationName,
                stationId,
                firstWeatherDate,
                lastAffectedWindowDate,
                cancellationToken);

            var revision = Guid.NewGuid();
            var calculatedAtUtc = _timeProvider.GetUtcNow().ToUniversalTime();

            var accuracyRevisions = current?.AccuracyRevisions.ToDictionary(
                pair => pair.Key,
                pair => pair.Value) ?? new Dictionary<DateOnly, Guid>();

            var comparisonRevisions = current?.ComparisonRevisions.ToDictionary(
                pair => pair.Key,
                pair => pair.Value) ?? new Dictionary<DateOnly, Guid>();

            var previousAccuracyRevisions = current?.AccuracyRevisions
                .Where(pair => pair.Key >= firstWeatherDate &&
                    pair.Key <= lastAffectedWindowDate)
                .ToDictionary(pair => pair.Key, pair => pair.Value)
                ?? new Dictionary<DateOnly, Guid>();

            var previousAccuracy = await _accuracyRepository.GetSnapshotsAsync(
                locationName,
                stationId,
                previousAccuracyRevisions,
                cancellationToken);

            var accuracyByDate = previousAccuracy.ToDictionary(
                snapshot => snapshot.WindowEndDate);

            var hasChanges = false;

            foreach (var window in windows)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (current?.MethodVersion == MethodVersion &&
                    accuracyByDate.TryGetValue(window.Key, out var previous) &&
                    SameContent(previous.Results, window.Value))
                {
                    continue;
                }

                await _accuracyRepository.StageAsync(
                    new ForecastAccuracySnapshot(
                        locationName,
                        stationId,
                        window.Key,
                        revision,
                        MethodVersion,
                        calculatedAtUtc,
                        window.Value),
                    cancellationToken);

                accuracyRevisions[window.Key] = revision;
                hasChanges = true;
            }

            for (var date = firstWeatherDate;
                date <= lastWeatherDate;
                date = date.AddDays(1))
            {
                var selectedByHorizon = new List<
                    (int Horizon, IReadOnlyList<ForecastObservationMatch> Matches)>();
                comparisonRevisions.TryGetValue(date, out var previousRevision);
                var comparisonsChanged =
                    current?.MethodVersion != MethodVersion ||
                    previousRevision == Guid.Empty;

                for (var horizon = 1; horizon <= 7; horizon++)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var selected = _comparisonService.SelectComparisons(
                        matches, horizon, date, cancellationToken);

                    selectedByHorizon.Add((horizon, selected.Matches));

                    if (!comparisonsChanged)
                    {
                        var previous = await _comparisonRepository.GetSnapshotAsync(
                            locationName, stationId, date, horizon,
                            previousRevision, cancellationToken);

                        comparisonsChanged = previous is null ||
                            !SameContent(previous.Matches, selected.Matches);
                    }
                }

                if (!comparisonsChanged)
                {
                    continue;
                }

                foreach (var selected in selectedByHorizon)
                {
                    await _comparisonRepository.StageAsync(
                        new ForecastComparisonSnapshot(
                            locationName,
                            stationId,
                            date,
                            selected.Horizon,
                            revision,
                            MethodVersion,
                            calculatedAtUtc,
                            selected.Matches),
                        cancellationToken);
                }

                comparisonRevisions[date] = revision;
                hasChanges = true;
            }

            if (!hasChanges)
            {
                var latest = await _accuracyRepository.GetPublicationAsync(
                    locationName, stationId, cancellationToken);

                if (latest?.Revision != current?.Revision)
                {
                    throw new InvalidOperationException(
                        "Evaluation publication changed during calculation.");
                }

                continue;
            }

            var publication = new EvaluationPublication(
                locationName,
                stationId,
                Guid.NewGuid(),
                MethodVersion,
                accuracyRevisions,
                comparisonRevisions);

            if (!await _accuracyRepository.PublishAsync(
                publication, current?.Revision, cancellationToken))
            {
                throw new InvalidOperationException(
                    "Evaluation publication changed during calculation.");
            }
        }
    }

    private static bool SameContent<T>(T previous, T current) =>
        JsonSerializer.Serialize(previous) == JsonSerializer.Serialize(current);
}
