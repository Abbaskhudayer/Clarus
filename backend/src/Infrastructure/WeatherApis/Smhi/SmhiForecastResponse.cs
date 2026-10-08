using System.Text.Json.Serialization;

namespace Clarus.Infrastructure.WeatherApis.Smhi;

public class SmhiForecastResponse
{
    [JsonPropertyName("createdTime")]
    public DateTimeOffset CreatedTime { get; init; }

    [JsonPropertyName("referenceTime")]
    public DateTimeOffset ReferenceTime { get; init; }

    [JsonPropertyName("geometry")]
    public SmhiForecastGeometry Geometry { get; init; } = new();

    [JsonPropertyName("timeSeries")]
    public SmhiForecastTimeSeriesEntry[] TimeSeries { get; init; } = [];
}

public class SmhiForecastGeometry
{
    [JsonPropertyName("type")]
    public string Type { get; init; } = string.Empty;

    // SMHI returnerar koordinater i ordningen longitud, latitud
    [JsonPropertyName("coordinates")]
    public double[] Coordinates { get; init; } = [];
}

public class SmhiForecastTimeSeriesEntry
{
    [JsonPropertyName("time")]
    public DateTimeOffset Time { get; init; }

    [JsonPropertyName("intervalParametersStartTime")]
    public DateTimeOffset? IntervalParametersStartTime { get; init; }

    [JsonPropertyName("data")]
    public SmhiForecastData Data { get; init; } = new();
}

public class SmhiForecastData
{
    [JsonPropertyName("air_temperature")]
    public double? AirTemperature { get; init; }

    [JsonPropertyName("wind_speed")]
    public double? WindSpeed { get; init; }

    [JsonPropertyName("precipitation_amount_mean_deterministic")]
    public double? PrecipitationAmountMeanDeterministic { get; init; }
}