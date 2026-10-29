using Clarus.Infrastructure.Configuration;
using Microsoft.AspNetCore.Mvc;

namespace Clarus.WebApi.Controllers;

[ApiController]
[Route("api/locations")]
public class WeatherLocationsController : ControllerBase
{
    private readonly IReadOnlyList<WeatherLocationOptions> _locations;

    private readonly IReadOnlyDictionary<
        string,
        SmhiObservationStationOptions> _stationsByLocation;

    public WeatherLocationsController(
        IReadOnlyList<WeatherLocationOptions> locations,
        IReadOnlyList<SmhiObservationStationOptions> observationStations)
    {
        _locations = locations
            ?? throw new ArgumentNullException(nameof(locations));

        ArgumentNullException.ThrowIfNull(observationStations);

        _stationsByLocation = observationStations.ToDictionary(
            station => station.Name.Trim(),
            StringComparer.OrdinalIgnoreCase);
    }

    // Hämtar alla tillgängliga orter och deras observationsstationer
    [HttpGet]
    [ProducesResponseType(
        typeof(IReadOnlyList<WeatherLocationResponse>),
        StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<WeatherLocationResponse>> GetAll()
    {
        var result = _locations.Select(location =>
        {
            var station = _stationsByLocation[
                location.Name.Trim()];

            var coordinate = location.ToCoordinate();
            var stationCoordinate = station.ToCoordinate();

            return new WeatherLocationResponse(
                location.Name.Trim(),
                coordinate.Latitude,
                coordinate.Longitude,
                station.StationId.Trim(),
                stationCoordinate.Latitude,
                stationCoordinate.Longitude);
        }).ToArray();

        return Ok(result);
    }
}

// Beskriver orten och den station som används för väderutfall
public sealed record WeatherLocationResponse(
    string Name,
    double Latitude,
    double Longitude,
    string ObservationStationId,
    double ObservationLatitude,
    double ObservationLongitude);