using System.Text.Json;
using Clarus.Application.Interfaces.WeatherApis;
using Clarus.Domain.DataCollection;
using Clarus.Domain.Forecasts;
using Clarus.Domain.Locations;

namespace Clarus.Infrastructure.WeatherApis.Smhi;

// Omvandlar SMHI:s prognosdata till en gemensam datamodell
public class SmhiForecastMapper : IForecastSnapshotMapper
{
    public string SourceKey => "smhi-snow";

    public ForecastSnapshot Map(RawWeatherApiResponse rawResponse)
    {
        ArgumentNullException.ThrowIfNull(rawResponse);

        if (!string.Equals(
            rawResponse.SourceKey,
            SourceKey,
            StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Raw response does not belong to SMHI SNOW.",
                nameof(rawResponse));
        }

        SmhiForecastResponse response;

        try
        {
            response = JsonSerializer.Deserialize<SmhiForecastResponse>(
                rawResponse.RawJson)
                ?? throw new InvalidDataException(
                    "SMHI forecast response is null.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                "SMHI forecast response contains invalid JSON.",
                exception);
        }

        // SMHI ska ange både skapelse- och referenstid
        if (response.CreatedTime == default ||
            response.ReferenceTime == default)
        {
            throw new InvalidDataException(
                "SMHI forecast timestamps are missing.");
        }

        if (response.Geometry is null ||
            !string.Equals(
                response.Geometry.Type,
                "Point",
                StringComparison.Ordinal) ||
            response.Geometry.Coordinates is null ||
            response.Geometry.Coordinates.Length != 2)
        {
            throw new InvalidDataException(
                "SMHI forecast geometry is invalid.");
        }

        GeographicCoordinate forecastCoordinate;

        try
        {
            // SMHI returnerar longitud före latitud
            forecastCoordinate = new GeographicCoordinate(
                response.Geometry.Coordinates[1],
                response.Geometry.Coordinates[0]);
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw new InvalidDataException(
                "SMHI forecast coordinates are invalid.",
                exception);
        }

        if (response.TimeSeries is null ||
            response.TimeSeries.Length == 0)
        {
            throw new InvalidDataException(
                "SMHI forecast contains no time series.");
        }

        var values = new List<ForecastTimePoint>(
            response.TimeSeries.Length);

        foreach (var timeSeriesEntry in response.TimeSeries)
        {
            if (timeSeriesEntry is null ||
                timeSeriesEntry.Data is null)
            {
                throw new InvalidDataException(
                    "SMHI forecast contains an invalid time series entry.");
            }

            try
            {
                // Bevarar nederbördens tidsintervall för framtida jämförelser
                var value = new ForecastTimePoint(
                    validAtUtc: timeSeriesEntry.Time,
                    precipitationIntervalStartUtc:
                        timeSeriesEntry.IntervalParametersStartTime,
                    temperatureCelsius:
                        timeSeriesEntry.Data.AirTemperature,
                    windSpeedMetersPerSecond:
                        timeSeriesEntry.Data.WindSpeed,
                    precipitationMillimeters:
                        timeSeriesEntry.Data
                            .PrecipitationAmountMeanDeterministic);

                values.Add(value);
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException(
                    $"SMHI forecast contains invalid values at {timeSeriesEntry.Time:O}.",
                    exception);
            }
        }

        return new ForecastSnapshot(
            rawWeatherApiResponseId: rawResponse.Id,
            sourceKey: rawResponse.SourceKey,
            requestedCoordinate: new GeographicCoordinate(
                rawResponse.RequestedLatitude,
                rawResponse.RequestedLongitude),
            forecastCoordinate: forecastCoordinate,
            retrievedAtUtc: rawResponse.RetrievedAtUtc,
            forecastCreatedAtUtc: response.CreatedTime,
            forecastReferenceTimeUtc: response.ReferenceTime,
            values: values);
    }
}
