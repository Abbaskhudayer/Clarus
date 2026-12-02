using Clarus.Application.Forecasts;
using Clarus.Infrastructure.Configuration;
using Microsoft.AspNetCore.Mvc;

namespace Clarus.WebApi.Controllers;

[ApiController]
[Route("api/forecasts/daily")]
public class DailyForecastsController : ControllerBase
{
    private readonly IReadOnlyList<WeatherLocationOptions> _locations;
    private readonly DailyForecastService _service;
    private readonly ILogger<DailyForecastsController> _logger;

    public DailyForecastsController(
        IReadOnlyList<WeatherLocationOptions> locations,
        DailyForecastService service,
        ILogger<DailyForecastsController> logger)
    {
        _locations = locations ?? throw new ArgumentNullException(nameof(locations));
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    // Läser sparade prognoser utan att hämta nya väderdata
    [HttpGet]
    [ProducesResponseType(typeof(DailyForecastResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Get(
        [FromQuery] string? location,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(location))
        {
            return BadRequest("Location is required.");
        }

        var selected = _locations.FirstOrDefault(item => string.Equals(
            item.Name.Trim(), location.Trim(), StringComparison.OrdinalIgnoreCase));
        if (selected is null)
        {
            return NotFound($"Weather location '{location.Trim()}' was not found.");
        }

        try
        {
            return Ok(await _service.GetAsync(
                selected.Name, selected.ToCoordinate(), cancellationToken));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogError(exception,
                "Could not retrieve daily forecasts for {Location}.", selected.Name);
            return Problem(
                title: "Forecast data is temporarily unavailable.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }
}
