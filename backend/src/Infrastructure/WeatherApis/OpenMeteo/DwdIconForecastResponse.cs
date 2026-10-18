using System.Text.Json.Serialization;

namespace Clarus.Infrastructure.WeatherApis.OpenMeteo;

// Representerar JSON-svaret från Open-Meteos DWD ICON-API
public class DwdIconForecastResponse
{
    [JsonPropertyName("latitude")]
    public double? Latitude { get; init; }

    [JsonPropertyName("longitude")]
    public double? Longitude { get; init; }

    [JsonPropertyName("generationtime_ms")]
    public double? GenerationTimeMilliseconds { get; init; }

    [JsonPropertyName("utc_offset_seconds")]
    public int? UtcOffsetSeconds { get; init; }

    [JsonPropertyName("timezone")]
    public string? Timezone { get; init; }

    [JsonPropertyName("timezone_abbreviation")]
    public string? TimezoneAbbreviation { get; init; }

    [JsonPropertyName("elevation")]
    public double? Elevation { get; init; }

    [JsonPropertyName("hourly_units")]
    public DwdIconForecastHourlyUnits? HourlyUnits { get; init; }

    [JsonPropertyName("hourly")]
    public DwdIconForecastHourly? Hourly { get; init; }
}

public class DwdIconForecastHourlyUnits
{
    [JsonPropertyName("time")]
    public string? Time { get; init; }

    [JsonPropertyName("temperature_2m")]
    public string? Temperature2m { get; init; }

    [JsonPropertyName("precipitation")]
    public string? Precipitation { get; init; }

    [JsonPropertyName("wind_speed_10m")]
    public string? WindSpeed10m { get; init; }
}

public class DwdIconForecastHourly
{
    // Unix-tider anges i sekunder sedan 1970-01-01 UTC
    [JsonPropertyName("time")]
    public long[]? Time { get; init; }

    [JsonPropertyName("temperature_2m")]
    public double?[]? Temperature2m { get; init; }

    [JsonPropertyName("precipitation")]
    public double?[]? Precipitation { get; init; }

    [JsonPropertyName("wind_speed_10m")]
    public double?[]? WindSpeed10m { get; init; }
}
