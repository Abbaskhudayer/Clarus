using Clarus.Domain.Locations;

namespace Clarus.Domain.Forecasts;

// Representerar en komplett prognos från ett insamlingstillfälle
public class ForecastSnapshot
{
    // Skapar ett nytt prognossnapshot
    public ForecastSnapshot(
        Guid rawWeatherApiResponseId,
        string sourceKey,
        GeographicCoordinate requestedCoordinate,
        GeographicCoordinate forecastCoordinate,
        DateTimeOffset retrievedAtUtc,
        DateTimeOffset? forecastCreatedAtUtc,
        DateTimeOffset? forecastReferenceTimeUtc,
        IReadOnlyList<ForecastTimePoint> values)
        : this(
            Guid.NewGuid(),
            rawWeatherApiResponseId,
            sourceKey,
            requestedCoordinate,
            forecastCoordinate,
            retrievedAtUtc,
            forecastCreatedAtUtc,
            forecastReferenceTimeUtc,
            values)
    {
    }

    // Återskapar ett befintligt snapshot med dess ursprungliga id
    public ForecastSnapshot(
        Guid id,
        Guid rawWeatherApiResponseId,
        string sourceKey,
        GeographicCoordinate requestedCoordinate,
        GeographicCoordinate forecastCoordinate,
        DateTimeOffset retrievedAtUtc,
        DateTimeOffset? forecastCreatedAtUtc,
        DateTimeOffset? forecastReferenceTimeUtc,
        IReadOnlyList<ForecastTimePoint> values)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException(
                "Snapshot ID is required.",
                nameof(id));
        }

        if (rawWeatherApiResponseId == Guid.Empty)
        {
            throw new ArgumentException(
                "Raw response ID is required.",
                nameof(rawWeatherApiResponseId));
        }

        if (string.IsNullOrWhiteSpace(sourceKey))
        {
            throw new ArgumentException(
                "Source key is required.",
                nameof(sourceKey));
        }

        ArgumentNullException.ThrowIfNull(requestedCoordinate);
        ArgumentNullException.ThrowIfNull(forecastCoordinate);
        ArgumentNullException.ThrowIfNull(values);

        if (retrievedAtUtc == default)
        {
            throw new ArgumentException(
                "Retrieved time is required.",
                nameof(retrievedAtUtc));
        }

        if ((forecastCreatedAtUtc.HasValue &&
             forecastCreatedAtUtc.Value == default) ||
            (forecastReferenceTimeUtc.HasValue &&
             forecastReferenceTimeUtc.Value == default))
        {
            throw new ArgumentException(
                "Forecast timestamps cannot contain empty dates.");
        }

        if (values.Count == 0)
        {
            throw new ArgumentException(
                "Forecast must contain at least one value.",
                nameof(values));
        }

        if (values.Any(value => value is null))
        {
            throw new ArgumentException(
                "Forecast values cannot contain null.",
                nameof(values));
        }

        // Sorterar prognostidpunkter och säkerställer unika tider
        var sortedValues = values
            .OrderBy(value => value.ValidAtUtc)
            .ToArray();

        for (var i = 1; i < sortedValues.Length; i++)
        {
            if (sortedValues[i].ValidAtUtc ==
                sortedValues[i - 1].ValidAtUtc)
            {
                throw new ArgumentException(
                    "Forecast timestamps must be unique.",
                    nameof(values));
            }
        }

        Id = id;
        RawWeatherApiResponseId = rawWeatherApiResponseId;
        SourceKey = sourceKey.Trim();

        RequestedCoordinate = requestedCoordinate;
        ForecastCoordinate = forecastCoordinate;

        RetrievedAtUtc = retrievedAtUtc.ToUniversalTime();

        ForecastCreatedAtUtc =
            forecastCreatedAtUtc?.ToUniversalTime();

        ForecastReferenceTimeUtc =
            forecastReferenceTimeUtc?.ToUniversalTime();

        Values = Array.AsReadOnly(sortedValues);
    }

    public Guid Id { get; }

    // Koppling till det ursprungliga, oförändrade API-svaret
    public Guid RawWeatherApiResponseId { get; }

    public string SourceKey { get; }

    public GeographicCoordinate RequestedCoordinate { get; }

    public GeographicCoordinate ForecastCoordinate { get; }

    public DateTimeOffset RetrievedAtUtc { get; }

    // Kan saknas hos prognoskällor som inte anger dessa tider
    public DateTimeOffset? ForecastCreatedAtUtc { get; }

    public DateTimeOffset? ForecastReferenceTimeUtc { get; }

    // Samtliga prognostidpunkter från insamlingen
    public IReadOnlyList<ForecastTimePoint> Values { get; }
}
