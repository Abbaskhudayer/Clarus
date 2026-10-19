using Clarus.Domain.Locations;

namespace Clarus.Infrastructure.Configuration;

// Konfiguration för en SMHI-station kopplad till en prognosort
public class SmhiObservationStationOptions
{
    public const string SectionName = "SmhiObservationStations";

    public string Name { get; set; } = string.Empty;

    public string StationId { get; set; } = string.Empty;

    public double? Latitude { get; set; }

    public double? Longitude { get; set; }

    // Validerar stationens identitet och position
    public GeographicCoordinate ToCoordinate()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            throw new InvalidOperationException(
                "Observation location name is required.");
        }

        if (string.IsNullOrWhiteSpace(StationId) ||
            !StationId.All(char.IsAsciiDigit))
        {
            throw new InvalidOperationException(
                $"Invalid SMHI station ID for '{Name}'.");
        }

        if (Latitude is null || Longitude is null)
        {
            throw new InvalidOperationException(
                $"Observation coordinates are missing for '{Name}'.");
        }

        return new GeographicCoordinate(
            Latitude.Value,
            Longitude.Value);
    }
}
