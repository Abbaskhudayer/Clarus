using System.Text.Json.Serialization;

namespace Clarus.Infrastructure.WeatherApis.Smhi;

// Representerar SMHI:s JSON-svar för stationsobservationer
public class SmhiObservationResponse
{
    [JsonPropertyName("updated")]
    public long Updated { get; init; }

    [JsonPropertyName("parameter")]
    public SmhiObservationParameter Parameter { get; init; } = new();

    [JsonPropertyName("station")]
    public SmhiObservationStation Station { get; init; } = new();

    [JsonPropertyName("period")]
    public SmhiObservationPeriod Period { get; init; } = new();

    [JsonPropertyName("position")]
    public SmhiObservationPosition[] Position { get; init; } = [];

    [JsonPropertyName("value")]
    public SmhiObservationValue[] Value { get; init; } = [];
}

public class SmhiObservationParameter
{
    [JsonPropertyName("key")]
    public string Key { get; init; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [JsonPropertyName("summary")]
    public string Summary { get; init; } = string.Empty;

    [JsonPropertyName("unit")]
    public string Unit { get; init; } = string.Empty;
}

public class SmhiObservationStation
{
    [JsonPropertyName("key")]
    public string Key { get; init; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [JsonPropertyName("owner")]
    public string Owner { get; init; } = string.Empty;

    [JsonPropertyName("measuringStations")]
    public string MeasuringStations { get; init; } = string.Empty;
}

public class SmhiObservationPeriod
{
    [JsonPropertyName("key")]
    public string Key { get; init; } = string.Empty;
}

public class SmhiObservationPosition
{
    [JsonPropertyName("from")]
    public long From { get; init; }

    [JsonPropertyName("to")]
    public long? To { get; init; }

    [JsonPropertyName("height")]
    public double Height { get; init; }

    [JsonPropertyName("latitude")]
    public double Latitude { get; init; }

    [JsonPropertyName("longitude")]
    public double Longitude { get; init; }
}

public class SmhiObservationValue
{
    // SMHI anger observationstiden som Unix-tid i millisekunder
    [JsonPropertyName("date")]
    public long Date { get; init; }

    [JsonPropertyName("value")]
    public string Value { get; init; } = string.Empty;

    [JsonPropertyName("quality")]
    public string Quality { get; init; } = string.Empty;
}
