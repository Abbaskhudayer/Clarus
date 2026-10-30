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
    private readonly ILogger<SourceRankingsController> _logger;

    public SourceRankingsController(
        IReadOnlyList<WeatherLocationOptions> locations,
        IReadOnlyList<SmhiObservationStationOptions> observationStations,
        SourceRankingService rankingService,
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
    public async Task<ActionResult<SourceRankingsResponse>> Get(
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
            var result = await _rankingService.GetRankingsAsync(
                locationName,
                station.StationId.Trim(),
                selectedLocation.ToCoordinate(),
                horizonDays.Value,
                cancellationToken);

            // Översätter resultatet till API:ets svarsmodell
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

            return Ok(new SourceRankingsResponse(
                result.LocationName,
                result.StationId,
                result.ForecastHorizonDays,
                result.FirstObservationDate,
                result.LastObservationDate,
                rankings));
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
