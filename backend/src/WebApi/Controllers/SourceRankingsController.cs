using Clarus.Application.Evaluation;
using Clarus.Application.Models;
using Clarus.Infrastructure.Configuration;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Driver;

namespace Clarus.WebApi.Controllers;

[ApiController]
[Route("api/rankings")]
public class SourceRankingsController : ControllerBase
{
    private readonly IReadOnlyList<WeatherLocationOptions> _locations;

    private readonly IReadOnlyDictionary<
        string,
        SmhiObservationStationOptions> _stationsByLocation;

    private readonly SourceRankingService _rankingService;
    private readonly Lazy<PublishedEvaluationReader> _published;
    private readonly IConfiguration _configuration;
    private readonly ILogger<SourceRankingsController> _logger;

    public SourceRankingsController(
        IReadOnlyList<WeatherLocationOptions> locations,
        IReadOnlyList<SmhiObservationStationOptions> observationStations,
        SourceRankingService rankingService,
        Lazy<PublishedEvaluationReader> published,
        IConfiguration configuration,
        ILogger<SourceRankingsController> logger)
    {
        _locations = locations
            ?? throw new ArgumentNullException(nameof(locations));

        ArgumentNullException.ThrowIfNull(observationStations);

        _stationsByLocation = observationStations.ToDictionary(
            station => station.Name.Trim(),
            StringComparer.OrdinalIgnoreCase);

        _rankingService = rankingService
            ?? throw new ArgumentNullException(nameof(rankingService));
        _published = published;
        _configuration = configuration;

        _logger = logger
            ?? throw new ArgumentNullException(nameof(logger));
    }

    // Returnerar rankade prognoskällor för en ort och prognosdag
    [HttpGet]
    [ProducesResponseType(
        typeof(SourceRankingsResponse),
        StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(
        typeof(ProblemDetails),
        StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Get(
        [FromQuery] string? location,
        [FromQuery] int? horizonDays,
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

        return await GetResults(location.Trim(), horizonDays, cancellationToken);
    }

    [HttpGet("all")]
    [ProducesResponseType(typeof(SourceRankingsResponse[]), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAll(
        [FromQuery] string? location,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(location))
        {
            return BadRequest("Location is required.");
        }

        return await GetResults(location.Trim(), null, cancellationToken);
    }

    private async Task<IActionResult> GetResults(
        string location,
        int? horizonDays,
        CancellationToken cancellationToken)
    {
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
            IReadOnlyList<SourceRankingResult>? results = null;
            var usePrecomputed = _configuration.GetValue(
                "Evaluation:UsePrecomputedResults", false);
            if (usePrecomputed)
            {
                var reader = _published.Value;
                var snapshot = await reader.GetAccuracyAsync(
                    locationName, stationId, reader.LastCompletedDate,
                    cancellationToken);
                if (snapshot is not null)
                {
                    results = _rankingService.RankAccuracyResults(
                        snapshot.Results, locationName, stationId, cancellationToken);
                }
            }

            if (results is null)
            {
                if (usePrecomputed)
                {
                    _logger.LogWarning(
                        "Precomputed ranking unavailable for {Location}; using legacy calculation.",
                        locationName);
                }
                results = await _rankingService.GetAllRankingsAsync(
                    locationName, stationId, selectedLocation.ToCoordinate(),
                    cancellationToken);
            }

            if (horizonDays.HasValue)
            {
                return Ok(ToResponse(results.Single(result => result.ForecastHorizonDays == horizonDays)));
            }

            return Ok(results.Select(ToResponse).ToArray());
        }
        catch (Exception exception)
            when (exception is MongoException or TimeoutException)
        {
            _logger.LogError(
                exception,
                "Could not retrieve rankings for {Location}.",
                locationName);

            return Problem(
                title: "Ranking data is temporarily unavailable.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (InvalidOperationException exception)
        {
            _logger.LogError(exception, "Published ranking is inconsistent for {Location}.", locationName);
            return Problem(title: "Ranking data is temporarily unavailable.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static SourceRankingsResponse ToResponse(SourceRankingResult result)
    {
        var rankings = result.Rankings.Select(entry =>
            new SourceRankingEntryResponse(
                entry.Rank,
                entry.Accuracy.SourceKey,
                entry.Accuracy.TotalScore,
                entry.Accuracy.TotalScoreUnavailableReason,
                entry.Accuracy.Temperature,
                entry.Accuracy.Wind,
                entry.Accuracy.Precipitation))
            .ToArray();

        return new SourceRankingsResponse(
            result.LocationName,
            result.StationId,
            result.ForecastHorizonDays,
            result.FirstObservationDate,
            result.LastObservationDate,
            rankings);
    }
}

// Beskriver rankingresultatet som skickas till frontend
public record SourceRankingsResponse(
    string Location,
    string StationId,
    int HorizonDays,
    DateOnly FirstObservationDate,
    DateOnly LastObservationDate,
    IReadOnlyList<SourceRankingEntryResponse> Rankings);

// Beskriver en prognoskälla och dess placering
public record SourceRankingEntryResponse(
    int? Rank,
    string SourceKey,
    double? TotalScore,
    string? TotalScoreUnavailableReason,
    ForecastParameterAccuracyResult Temperature,
    ForecastParameterAccuracyResult Wind,
    ForecastPrecipitationAccuracyResult Precipitation);
