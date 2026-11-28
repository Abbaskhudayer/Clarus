using Clarus.Application.Evaluation;
using Clarus.Application.Models;
using Clarus.Infrastructure.Configuration;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Driver;

namespace Clarus.WebApi.Controllers;

[ApiController]
[Route("api/history")]
public class AccuracyHistoryController : ControllerBase
{
    private readonly IReadOnlyList<WeatherLocationOptions> _locations;

    private readonly IReadOnlyDictionary<
        string,
        SmhiObservationStationOptions> _stationsByLocation;

    private readonly AccuracyHistoryService _historyService;
    private readonly Lazy<PublishedEvaluationReader> _published;
    private readonly IConfiguration _configuration;
    private readonly ILogger<AccuracyHistoryController> _logger;

    public AccuracyHistoryController(
        IReadOnlyList<WeatherLocationOptions> locations,
        IReadOnlyList<SmhiObservationStationOptions> observationStations,
        AccuracyHistoryService historyService,
        Lazy<PublishedEvaluationReader> published,
        IConfiguration configuration,
        ILogger<AccuracyHistoryController> logger)
    {
        _locations = locations
            ?? throw new ArgumentNullException(nameof(locations));

        ArgumentNullException.ThrowIfNull(observationStations);

        _stationsByLocation = observationStations.ToDictionary(
            station => station.Name.Trim(),
            StringComparer.OrdinalIgnoreCase);

        _historyService = historyService
            ?? throw new ArgumentNullException(nameof(historyService));
        _published = published;
        _configuration = configuration;

        _logger = logger
            ?? throw new ArgumentNullException(nameof(logger));
    }

    // Returnerar historiska betyg med rullande 30-dagarsperioder
    [HttpGet]
    [ProducesResponseType(
        typeof(AccuracyHistoryResponse),
        StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    [ProducesResponseType(
        typeof(ProblemDetails),
        StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<AccuracyHistoryResponse>> Get(
        [FromQuery] string? location,
        [FromQuery] int? horizonDays,
        [FromQuery] int? days,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(location))
        {
            return BadRequest("Location is required.");
        }

        if (horizonDays is null or < 1 or > 7)
        {
            return BadRequest(
                "HorizonDays must be between 1 and 7.");
        }

        // En vecka används om visningsperiod inte anges
        var selectedDays = days ?? 7;

        if (selectedDays is not (7 or 14 or 21 or 30))
        {
            return BadRequest(
                "Days must be 7, 14, 21 or 30.");
        }

        // Kontrollerar att den efterfrågade orten finns
        var selectedLocation = _locations.FirstOrDefault(
            item => string.Equals(
                item.Name.Trim(),
                location.Trim(),
                StringComparison.OrdinalIgnoreCase));

        if (selectedLocation is null)
        {
            return NotFound(
                $"Weather location '{location.Trim()}' was not found.");
        }

        var locationName = selectedLocation.Name.Trim();

        if (!_stationsByLocation.TryGetValue(
            locationName,
            out var station))
        {
            _logger.LogError(
                "Observation station missing for {Location}.",
                locationName);

            return Problem(
                title: "Observation station configuration is missing.",
                statusCode: StatusCodes.Status500InternalServerError);
        }

        try
        {
            var stationId = station.StationId.Trim();
            AccuracyHistoryResult? result = null;
            var usePrecomputed = _configuration.GetValue(
                "Evaluation:UsePrecomputedResults", false);
            if (usePrecomputed)
            {
                var reader = _published.Value;
                var lastDate = reader.LastCompletedDate;
                var firstDate = lastDate.AddDays(-(selectedDays - 1));
                var snapshots = await reader.GetAccuracyRangeAsync(
                    locationName, stationId, firstDate, lastDate,
                    cancellationToken);
                if (snapshots is not null)
                {
                    var savedPoints = snapshots.SelectMany(snapshot =>
                        snapshot.Results
                            .Where(accuracy => accuracy.ForecastHorizonDays == horizonDays.Value)
                            .Select(accuracy => new AccuracyHistoryPoint(
                                snapshot.WindowEndDate, accuracy.SourceKey,
                                accuracy.TotalScore,
                                accuracy.TotalScoreUnavailableReason,
                                accuracy.Temperature.AccuracyScore,
                                accuracy.Temperature.ComparisonCount,
                                accuracy.Wind.AccuracyScore,
                                accuracy.Wind.ComparisonCount,
                                accuracy.Precipitation.AccuracyScore,
                                accuracy.Precipitation.ComparisonCount)))
                        .ToArray();
                    result = new AccuracyHistoryResult(locationName, stationId,
                        horizonDays.Value, 30, firstDate, lastDate, savedPoints);
                }
            }

            if (result is null)
            {
                if (usePrecomputed)
                {
                    _logger.LogWarning(
                        "Precomputed history unavailable for {Location}; using legacy calculation.",
                        locationName);
                }
                result = await _historyService.GetHistoryAsync(
                    locationName, stationId, selectedLocation.ToCoordinate(),
                    horizonDays.Value, selectedDays, cancellationToken);
            }

            // Översätter historikresultatet till API:ets svarsmodell
            var points = result.Points.Select(point =>
                new AccuracyHistoryPointResponse(
                    point.WindowEndDate,
                    point.SourceKey,
                    point.TotalScore,
                    point.TotalScoreUnavailableReason,
                    point.TemperatureScore,
                    point.TemperatureComparisonCount,
                    point.WindScore,
                    point.WindComparisonCount,
                    point.PrecipitationScore,
                    point.PrecipitationComparisonCount))
                .ToArray();

            return Ok(new AccuracyHistoryResponse(
                result.LocationName,
                result.StationId,
                result.ForecastHorizonDays,
                result.RollingWindowDays,
                result.FirstDate,
                result.LastDate,
                points));
        }
        catch (Exception exception)
            when (exception is MongoException or TimeoutException)
        {
            _logger.LogError(
                exception,
                "Could not retrieve accuracy history for {Location}.",
                locationName);

            return Problem(
                title: "History data is temporarily unavailable.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (InvalidOperationException exception)
        {
            _logger.LogError(exception, "Published history is inconsistent for {Location}.", locationName);
            return Problem(title: "History data is temporarily unavailable.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }
}

// Beskriver historikresultatet som skickas till frontend
public record AccuracyHistoryResponse(
    string Location,
    string StationId,
    int HorizonDays,
    int RollingWindowDays,
    DateOnly FirstDate,
    DateOnly LastDate,
    IReadOnlyList<AccuracyHistoryPointResponse> Points);

// Beskriver en källas historiska betyg för ett datum
public record AccuracyHistoryPointResponse(
    DateOnly WindowEndDate,
    string SourceKey,
    double? TotalScore,
    string? TotalScoreUnavailableReason,
    double? TemperatureScore,
    int TemperatureComparisonCount,
    double? WindScore,
    int WindComparisonCount,
    double? PrecipitationScore,
    int PrecipitationComparisonCount);
