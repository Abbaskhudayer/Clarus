using Clarus.Application.Evaluation;
using Clarus.Infrastructure.Configuration;
using Clarus.Application.Models;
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
    private readonly Lazy<PublishedEvaluationReader> _published;
    private readonly IConfiguration _configuration;
    private readonly TimeProvider _timeProvider;
    private readonly TimeZoneInfo _timeZone;
    private readonly ILogger<ForecastComparisonsController> _logger;

    public ForecastComparisonsController(
        IReadOnlyList<WeatherLocationOptions> locations,
        IReadOnlyList<SmhiObservationStationOptions> observationStations,
        ForecastComparisonService comparisonService,
        Lazy<PublishedEvaluationReader> published,
        IConfiguration configuration,
        TimeProvider timeProvider,
        TimeZoneInfo timeZone,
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
        _published = published;
        _configuration = configuration;
        _timeProvider = timeProvider;
        _timeZone = timeZone;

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
            var stationId = station.StationId.Trim();
            var lastCompletedDate = DateOnly.FromDateTime(
                TimeZoneInfo.ConvertTime(_timeProvider.GetUtcNow(),
                    _timeZone).DateTime).AddDays(-1);
            var selectedDate = date ?? lastCompletedDate;
            if (selectedDate < DateOnly.MinValue.AddDays(7) ||
                selectedDate > lastCompletedDate)
            {
                throw new ArgumentOutOfRangeException("observationDate",
                    "Comparison date must be a completed Swedish calendar day.");
            }

            (DateOnly Date, IReadOnlyList<ForecastObservationMatch> Matches)? result = null;
            var usePrecomputed = _configuration.GetValue(
                "Evaluation:UsePrecomputedResults", false);
            if (usePrecomputed)
            {
                var snapshot = await _published.Value.GetComparisonAsync(
                    locationName, stationId, selectedDate, horizonDays.Value,
                    cancellationToken);
                if (snapshot is not null)
                {
                    result = (snapshot.WeatherDate, snapshot.Matches);
                }
            }

            if (result is null)
            {
                if (usePrecomputed)
                {
                    _logger.LogWarning(
                        "Precomputed comparisons unavailable for {Location} on {Date}; using legacy calculation.",
                        locationName, selectedDate);
                }
                result = await _comparisonService.GetComparisonsAsync(
                    locationName, stationId, selectedLocation.ToCoordinate(),
                    horizonDays.Value, selectedDate, cancellationToken);
            }

            // Avvikelsen är prognosvärdet minus det uppmätta värdet
            var comparisons = result.Value.Matches.Select(match =>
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
                result.Value.Date,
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
        catch (InvalidOperationException exception)
        {
            _logger.LogError(exception, "Published comparisons are inconsistent for {Location}.", locationName);
            return Problem(title: "Comparison data is temporarily unavailable.",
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
