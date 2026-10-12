namespace Clarus.Domain.Forecasts;

// Representerar väderprognosen för en enskild tidpunkt
public class ForecastTimePoint
{
    public ForecastTimePoint(
        DateTimeOffset validAtUtc,
        DateTimeOffset? precipitationIntervalStartUtc,
        double? temperatureCelsius,
        double? windSpeedMetersPerSecond,
        double? precipitationMillimeters)
    {
        if (validAtUtc == default)
        {
            throw new ArgumentException(
                "Forecast valid time is required.",
                nameof(validAtUtc));
        }

        if (precipitationIntervalStartUtc.HasValue &&
            (precipitationIntervalStartUtc.Value == default ||
             precipitationIntervalStartUtc.Value >= validAtUtc))
        {
            throw new ArgumentOutOfRangeException(
                nameof(precipitationIntervalStartUtc),
                "Precipitation interval must start before forecast valid time.");
        }

        if (temperatureCelsius.HasValue &&
            !double.IsFinite(temperatureCelsius.Value))
        {
            throw new ArgumentOutOfRangeException(
                nameof(temperatureCelsius));
        }

        if (windSpeedMetersPerSecond.HasValue &&
            (!double.IsFinite(windSpeedMetersPerSecond.Value) ||
             windSpeedMetersPerSecond.Value < 0))
        {
            throw new ArgumentOutOfRangeException(
                nameof(windSpeedMetersPerSecond));
        }

        if (precipitationMillimeters.HasValue &&
            (!double.IsFinite(precipitationMillimeters.Value) ||
             precipitationMillimeters.Value < 0))
        {
            throw new ArgumentOutOfRangeException(
                nameof(precipitationMillimeters));
        }

        if (precipitationMillimeters.HasValue &&
            !precipitationIntervalStartUtc.HasValue)
        {
            throw new ArgumentException(
                "Precipitation interval start is required.",
                nameof(precipitationIntervalStartUtc));
        }

        if (!temperatureCelsius.HasValue &&
            !windSpeedMetersPerSecond.HasValue &&
            !precipitationMillimeters.HasValue)
        {
            throw new ArgumentException(
                "At least one forecast value is required.");
        }

        ValidAtUtc = validAtUtc.ToUniversalTime();

        PrecipitationIntervalStartUtc =
            precipitationIntervalStartUtc?.ToUniversalTime();

        TemperatureCelsius = temperatureCelsius;
        WindSpeedMetersPerSecond = windSpeedMetersPerSecond;
        PrecipitationMillimeters = precipitationMillimeters;
    }

    // Tidpunkten som temperatur och vind gäller för
    public DateTimeOffset ValidAtUtc { get; }

    // Starten på perioden som nederbördsmängden avser
    public DateTimeOffset? PrecipitationIntervalStartUtc { get; }

    public double? TemperatureCelsius { get; }

    public double? WindSpeedMetersPerSecond { get; }

    // Sammanlagd nederbörd under angivet tidsintervall
    public double? PrecipitationMillimeters { get; }
}
