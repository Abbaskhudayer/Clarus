using Clarus.Domain.Locations;

namespace Clarus.Domain.Observations;

// Representerar ett uppmätt vädervärde från en observationsstation
public class WeatherObservation
{
    public WeatherObservation(
        Guid rawWeatherApiResponseId,
        string sourceKey,
        string locationName,
        string stationId,
        string stationName,
        GeographicCoordinate stationCoordinate,
        int parameterId,
        DateTimeOffset observedAtUtc,
        DateTimeOffset? intervalStartUtc,
        double value,
        string unit,
        string quality,
        DateTimeOffset retrievedAtUtc)
        : this(
            Guid.NewGuid(),
            rawWeatherApiResponseId,
            sourceKey,
            locationName,
            stationId,
            stationName,
            stationCoordinate,
            parameterId,
            observedAtUtc,
            intervalStartUtc,
            value,
            unit,
            quality,
            retrievedAtUtc)
    {
    }

    // Återskapar en befintlig observation med dess ursprungliga id
    public WeatherObservation(
        Guid id,
        Guid rawWeatherApiResponseId,
        string sourceKey,
        string locationName,
        string stationId,
        string stationName,
        GeographicCoordinate stationCoordinate,
        int parameterId,
        DateTimeOffset observedAtUtc,
        DateTimeOffset? intervalStartUtc,
        double value,
        string unit,
        string quality,
        DateTimeOffset retrievedAtUtc)
    {
        if (id == Guid.Empty ||
            rawWeatherApiResponseId == Guid.Empty)
        {
            throw new ArgumentException(
                "Observation and raw response IDs are required.");
        }

        if (string.IsNullOrWhiteSpace(sourceKey) ||
            string.IsNullOrWhiteSpace(locationName) ||
            string.IsNullOrWhiteSpace(stationId) ||
            string.IsNullOrWhiteSpace(stationName) ||
            string.IsNullOrWhiteSpace(unit) ||
            string.IsNullOrWhiteSpace(quality))
        {
            throw new ArgumentException(
                "Observation metadata is incomplete.");
        }

        ArgumentNullException.ThrowIfNull(stationCoordinate);

        if (parameterId is not (1 or 4 or 7))
        {
            throw new ArgumentOutOfRangeException(
                nameof(parameterId));
        }

        if (observedAtUtc == default ||
            retrievedAtUtc == default)
        {
            throw new ArgumentException(
                "Observation timestamps are required.");
        }

        if (intervalStartUtc.HasValue &&
            (intervalStartUtc.Value == default ||
             intervalStartUtc.Value >= observedAtUtc))
        {
            throw new ArgumentOutOfRangeException(
                nameof(intervalStartUtc));
        }

        if ((parameterId == 7) != intervalStartUtc.HasValue)
        {
            throw new ArgumentException(
                "Hourly precipitation requires an interval start.");
        }

        if (!double.IsFinite(value) ||
            (parameterId is 4 or 7 && value < 0))
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }

        Id = id;
        RawWeatherApiResponseId = rawWeatherApiResponseId;
        SourceKey = sourceKey.Trim();
        LocationName = locationName.Trim();
        StationId = stationId.Trim();
        StationName = stationName.Trim();
        StationCoordinate = stationCoordinate;
        ParameterId = parameterId;
        ObservedAtUtc = observedAtUtc.ToUniversalTime();
        IntervalStartUtc = intervalStartUtc?.ToUniversalTime();
        Value = value;
        Unit = unit.Trim();
        Quality = quality.Trim();
        RetrievedAtUtc = retrievedAtUtc.ToUniversalTime();
    }

    public Guid Id { get; }

    public Guid RawWeatherApiResponseId { get; }

    public string SourceKey { get; }

    public string LocationName { get; }

    public string StationId { get; }

    public string StationName { get; }

    public GeographicCoordinate StationCoordinate { get; }

    // SMHI: 1 temperatur, 4 vindhastighet och 7 nederbörd
    public int ParameterId { get; }

    public DateTimeOffset ObservedAtUtc { get; }

    // Nederbörden avser timmen före observationstidpunkten
    public DateTimeOffset? IntervalStartUtc { get; }

    public double Value { get; }

    public string Unit { get; }

    // SMHI:s ursprungliga kvalitetsmarkering
    public string Quality { get; }

    public DateTimeOffset RetrievedAtUtc { get; }
}
