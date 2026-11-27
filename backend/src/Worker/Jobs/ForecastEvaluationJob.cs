using Clarus.Application.Evaluation;
using Clarus.Application.Models;
using Clarus.Infrastructure.Configuration;

namespace Clarus.Worker.Jobs;

// Kör utvärdering först efter en komplett observationsinsamling
public class ForecastEvaluationJob
{
    private const int ParametersPerStation = 3;

    private readonly ForecastEvaluationService _evaluationService;
    private readonly IReadOnlyList<ForecastEvaluationLocation> _locations;
    private readonly int _expectedObservationCount;
    private readonly TimeProvider _timeProvider;
    private readonly TimeZoneInfo _timeZone;
    private readonly ILogger<ForecastEvaluationJob> _logger;

    public IReadOnlyList<ForecastEvaluationLocation> Locations => _locations;

    public ForecastEvaluationJob(
        ForecastEvaluationService evaluationService,
        IReadOnlyList<WeatherLocationOptions> locations,
        IReadOnlyList<SmhiObservationStationOptions> stations,
        TimeProvider timeProvider,
        TimeZoneInfo timeZone,
        ILogger<ForecastEvaluationJob> logger)
    {
        _evaluationService = evaluationService
            ?? throw new ArgumentNullException(nameof(evaluationService));
        ArgumentNullException.ThrowIfNull(locations);
        ArgumentNullException.ThrowIfNull(stations);
        _timeProvider = timeProvider
            ?? throw new ArgumentNullException(nameof(timeProvider));
        _timeZone = timeZone
            ?? throw new ArgumentNullException(nameof(timeZone));
        _logger = logger
            ?? throw new ArgumentNullException(nameof(logger));

        var stationsByLocation = stations.ToDictionary(
            station => station.Name.Trim(),
            StringComparer.OrdinalIgnoreCase);

        _locations = locations.Select(location =>
        {
            if (!stationsByLocation.TryGetValue(location.Name.Trim(), out var station))
            {
                throw new InvalidOperationException(
                    "An observation station is missing for an evaluation location.");
            }

            return new ForecastEvaluationLocation(
                location.Name.Trim(),
                station.StationId.Trim(),
                location.ToCoordinate());
        }).ToArray();

        _expectedObservationCount = stations.Count * ParametersPerStation;
    }

    public async Task<bool> RunAfterCollectionAsync(
        (int Succeeded, int Failed, int Skipped) collectionResult,
        CancellationToken cancellationToken = default)
    {
        if (collectionResult.Failed > 0 ||
            collectionResult.Skipped > 0 ||
            collectionResult.Succeeded != _expectedObservationCount)
        {
            _logger.LogWarning(
                "Evaluation skipped because observation collection was incomplete. Succeeded: {Succeeded}, Failed: {Failed}, Skipped: {Skipped}.",
                collectionResult.Succeeded,
                collectionResult.Failed,
                collectionResult.Skipped);

            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();

        var swedishNow = TimeZoneInfo.ConvertTime(
            _timeProvider.GetUtcNow(), _timeZone);

        var lastCompletedDate = DateOnly
            .FromDateTime(swedishNow.DateTime)
            .AddDays(-1);

        _logger.LogInformation(
            "Starting forecast evaluation for {Date} and {LocationCount} location(s).",
            lastCompletedDate,
            _locations.Count);

        try
        {
            await _evaluationService.EvaluateAsync(
                _locations,
                lastCompletedDate,
                lastCompletedDate,
                lastCompletedDate,
                cancellationToken);
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Forecast evaluation failed for {Date}.",
                lastCompletedDate);

            throw;
        }

        _logger.LogInformation(
            "Forecast evaluation completed for {Date}.",
            lastCompletedDate);

        return true;
    }
}
