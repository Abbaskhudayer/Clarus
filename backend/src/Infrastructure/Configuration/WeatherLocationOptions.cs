using Clarus.Domain.Locations;

namespace Clarus.Infrastructure.Configuration;

// Konfiguration för en ort som används vid väderinsamling
public class WeatherLocationOptions
{
    public const string SectionName = "WeatherLocations";

    public string Name { get; set; } = string.Empty;

    public double? Latitude { get; set; }

    public double? Longitude { get; set; }

    // Validerar orten och skapar dess geografiska position
    public GeographicCoordinate ToCoordinate()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            throw new InvalidOperationException(
                "Weather location name is required.");
        }

        if (Latitude is null || Longitude is null)
        {
            throw new InvalidOperationException(
                $"Coordinates are missing for '{Name}'.");
        }

        return new GeographicCoordinate(
            Latitude.Value,
            Longitude.Value);
    }
}
