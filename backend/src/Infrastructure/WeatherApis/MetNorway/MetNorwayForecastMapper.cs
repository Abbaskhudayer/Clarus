using System.Text.Json;
using Clarus.Application.Interfaces.WeatherApis;
using Clarus.Domain.DataCollection;
using Clarus.Domain.Forecasts;
using Clarus.Domain.Locations;

namespace Clarus.Infrastructure.WeatherApis.MetNorway;

// Omvandlar MET Norways prognosdata till den gemensamma datamodellen
public class MetNorwayForecastMapper : IForecastSnapshotMapper
{
    public string SourceKey => "met-norway";

    public ForecastSnapshot Map(RawWeatherApiResponse rawResponse)
    {
        ArgumentNullException.ThrowIfNull(rawResponse);

        if (!string.Equals(
            rawResponse.SourceKey,
            SourceKey,
            StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Raw response does not belong to MET Norway.",
                nameof(rawResponse));
        }

        MetNorwayForecastResponse response;

        try
        {
            response = JsonSerializer.Deserialize<MetNorwayForecastResponse>(
                rawResponse.RawJson)
                ?? throw new InvalidDataException(
                    "MET Norway forecast response is null.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                "MET Norway forecast response contains invalid JSON.",
                exception);
        }

        if (!string.Equals(
            response.Type,
            "Feature",
            StringComparison.Ordinal) ||
            response.Geometry?.Coordinates is not { Length: >= 2 and <= 3 })
        {
            throw new InvalidDataException(
                "MET Norway forecast geometry is invalid.");
        }

        GeographicCoordinate forecastCoordinate;

        try
        {
            // MET anger longitud före latitud
            forecastCoordinate = new GeographicCoordinate(
                response.Geometry.Coordinates[1],
                response.Geometry.Coordinates[0]);
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw new InvalidDataException(
                "MET Norway forecast coordinates are invalid.",
                exception);
        }

        var timeSeries = response.Properties?.TimeSeries;

        if (timeSeries is null || timeSeries.Length == 0)
        {
            throw new InvalidDataException(
                "MET Norway forecast contains no time series.");
        }

        var values = new List<ForecastTimePoint>(
            timeSeries.Length);

        DateTimeOffset? previousTime = null;
        MetNorwayForecastData? previousData = null;

        foreach (var entry in timeSeries)
        {
            if (entry is null ||
                !entry.Time.HasValue ||
                entry.Time.Value == default ||
                entry.Data is null)
            {
                throw new InvalidDataException(
                    "MET Norway forecast contains an invalid time series entry.");
            }

            var validAtUtc = entry.Time.Value.ToUniversalTime();

            DateTimeOffset? precipitationIntervalStartUtc = null;
            double? precipitationMillimeters = null;

            if (previousTime.HasValue)
            {
                var interval = validAtUtc - previousTime.Value;

                if (interval <= TimeSpan.Zero)
                {
                    throw new InvalidDataException(
                        "MET Norway forecast timestamps must be chronological.");
                }

                // Väljer endast nederbörden som täcker föregående tidsintervall
                if (interval == TimeSpan.FromHours(1))
                {
                    precipitationMillimeters = previousData?
                        .Next1Hours?.Details?.PrecipitationAmount;
                }
                else if (interval == TimeSpan.FromHours(6))
                {
                    precipitationMillimeters = previousData?
                        .Next6Hours?.Details?.PrecipitationAmount;
                }

                if (precipitationMillimeters.HasValue)
                {
                    precipitationIntervalStartUtc = previousTime;
                }
            }

            try
            {
                // Nederbörden avslutas vid prognostidpunkten
                var value = new ForecastTimePoint(
                    validAtUtc: validAtUtc,
                    precipitationIntervalStartUtc:
                        precipitationIntervalStartUtc,
                    temperatureCelsius:
                        entry.Data.Instant?.Details?.AirTemperature,
                    windSpeedMetersPerSecond:
                        entry.Data.Instant?.Details?.WindSpeed,
                    precipitationMillimeters:
                        precipitationMillimeters);

                values.Add(value);
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException(
                    $"MET Norway forecast contains invalid values at {validAtUtc:O}.",
                    exception);
            }

            previousTime = validAtUtc;
            previousData = entry.Data;
        }

        return new ForecastSnapshot(
            rawWeatherApiResponseId: rawResponse.Id,
            sourceKey: rawResponse.SourceKey,
            requestedCoordinate: new GeographicCoordinate(
                rawResponse.RequestedLatitude,
                rawResponse.RequestedLongitude),
            forecastCoordinate: forecastCoordinate,
            retrievedAtUtc: rawResponse.RetrievedAtUtc,
            forecastCreatedAtUtc: null,
            forecastReferenceTimeUtc: null,
            values: values);
    }
}
