using System.Text.Json.Serialization;

namespace Clarus.Infrastructure.WeatherApis.MetNorway;

public class MetNorwayForecastResponse
{
    [JsonPropertyName("type")]
    public string Type { get; init; } = string.Empty;

    [JsonPropertyName("geometry")]
    public MetNorwayForecastGeometry? Geometry { get; init; }

    [JsonPropertyName("properties")]
    public MetNorwayForecastProperties? Properties { get; init; }
}

public class MetNorwayForecastGeometry
{
    // Koordinater anges som longitud, latitud och höjd
    [JsonPropertyName("coordinates")]
    public double[]? Coordinates { get; init; }
}

public class MetNorwayForecastProperties
{
    [JsonPropertyName("meta")]
    public MetNorwayForecastMetadata? Meta { get; init; }

    [JsonPropertyName("timeseries")]
    public MetNorwayForecastTimeSeriesEntry[]? TimeSeries { get; init; }
}

public class MetNorwayForecastMetadata
{
    // Tidpunkten då MET senast uppdaterade prognosen
    [JsonPropertyName("updated_at")]
    public DateTimeOffset? UpdatedAt { get; init; }
}

public class MetNorwayForecastTimeSeriesEntry
{
    [JsonPropertyName("time")]
    public DateTimeOffset? Time { get; init; }

    [JsonPropertyName("data")]
    public MetNorwayForecastData? Data { get; init; }
}

public class MetNorwayForecastData
{
    [JsonPropertyName("instant")]
    public MetNorwayForecastInstant? Instant { get; init; }

    [JsonPropertyName("next_1_hours")]
    public MetNorwayForecastPrecipitationPeriod? Next1Hours { get; init; }

    [JsonPropertyName("next_6_hours")]
    public MetNorwayForecastPrecipitationPeriod? Next6Hours { get; init; }
}

public class MetNorwayForecastInstant
{
    [JsonPropertyName("details")]
    public MetNorwayForecastInstantDetails? Details { get; init; }
}

public class MetNorwayForecastInstantDetails
{
    [JsonPropertyName("air_temperature")]
    public double? AirTemperature { get; init; }

    [JsonPropertyName("wind_speed")]
    public double? WindSpeed { get; init; }
}

public class MetNorwayForecastPrecipitationPeriod
{
    [JsonPropertyName("details")]
    public MetNorwayForecastPrecipitationDetails? Details { get; init; }
}

public class MetNorwayForecastPrecipitationDetails
{
    [JsonPropertyName("precipitation_amount")]
    public double? PrecipitationAmount { get; init; }
}
