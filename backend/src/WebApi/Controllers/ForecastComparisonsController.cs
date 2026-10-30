using Clarus.Application.Evaluation;
using Clarus.Infrastructure.Configuration;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Driver;

namespace Clarus.WebApi.Controllers;

[ApiController]
[Route("api/comparisons")]
public class ForecastComparisonsController : ControllerBase
{
    private readonly IReadOnlyList<WeatherLocationOptions> _locations;

    private readonly IReadOnlyDictionary<
        string,
        SmhiObservationStationOptions> _stationsByLocation;

    private readonly ForecastComparisonService _comparisonService;
    private readonly ILogger<ForecastComparisonsController> _logger;

    public ForecastComparisonsController(
        IReadOnlyList<WeatherLocationOptions> locations,
        IReadOnlyList<SmhiObservationStationOptions> observationStations,
        ForecastComparisonService comparisonService,
        ILogger<ForecastComparisonsController> logger)
    {
        _locations = locations
            ?? throw new ArgumentNullException(nameof(locations));

        ArgumentNullException.ThrowIfNull(observationStations);

        _stationsByLocation = observationStations.ToDictionary(
            station => station.Name.Trim(),
            StringComparer.OrdinalIgnoreCase);

        _comparisonService = comparisonService
            ?? throw new ArgumentNullException(nameof(comparisonService));

        _logger = logger
            ?? throw new ArgumentNullException(nameof(logger));
    }

    // Returnerar prognoser och utfall för vald ort, prognosdag och väderdag
    [HttpGet]
    [ProducesResponseType(
        typeof(ForecastComparisonsResponse),
        StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    [ProducesResponseType(
        typeof(ProblemDetails),
        StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<ForecastComparisonsResponse>> Get(
        [FromQuery] string? location,
        [FromQuery] int? horizonDays,
        [FromQuery] DateOnly? date,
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
            var result = await _comparisonService.GetComparisonsAsync(
                locationName,
                station.StationId.Trim(),
                selectedLocation.ToCoordinate(),
                horizonDays.Value,
                date,
                cancellationToken);

            // Avvikelsen är prognosvärdet minus det uppmätta värdet
            var comparisons = result.Matches.Select(match =>
                new ForecastComparisonEntryResponse(
                    match.SourceKey,
                    match.ParameterId,
                    match.ParameterId switch
                    {
                        1 => "°C",
                        4 => "m/s",
                        7 => "mm",
                        _ => throw new InvalidOperationException(
                            "Unsupported weather parameter.")
                    },
                    match.ForecastRetrievedAtUtc,
                    match.ObservedAtUtc,
                    match.IntervalStartUtc,
                    match.ForecastValue,
                    match.ObservedValue,
                    Math.Round(match.ForecastValue - match.ObservedValue, 2)))
                .ToArray();

            return Ok(new ForecastComparisonsResponse(
                locationName,
                station.StationId.Trim(),
                horizonDays.Value,
                result.Date,
                comparisons));
        }
        catch (ArgumentOutOfRangeException exception)
            when (exception.ParamName == "observationDate")
        {
            return BadRequest(exception.Message);
        }
        catch (Exception exception)
            when (exception is MongoException or TimeoutException)
        {
            _logger.LogError(
                exception,
                "Could not retrieve comparisons for {Location}.",
                locationName);

            return Problem(
                title: "Comparison data is temporarily unavailable.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }
}

// Beskriver jämförelserna som skickas till frontend
public record ForecastComparisonsResponse(
    string Location,
    string StationId,
    int HorizonDays,
    DateOnly Date,
    IReadOnlyList<ForecastComparisonEntryResponse> Comparisons);

// Beskriver prognosvärde, uppmätt värde och avvikelse
public record ForecastComparisonEntryResponse(
    string SourceKey,
    int ParameterId,
    string Unit,
    DateTimeOffset ForecastRetrievedAtUtc,
    DateTimeOffset ObservedAtUtc,
    DateTimeOffset? IntervalStartUtc,
    double ForecastValue,
    double ObservedValue,
    double Deviation);
