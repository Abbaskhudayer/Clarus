using System.Text.Json;
using Clarus.Application.Interfaces.WeatherApis;
using Clarus.Domain.DataCollection;
using Clarus.Domain.Forecasts;
using Clarus.Domain.Locations;

namespace Clarus.Infrastructure.WeatherApis.OpenMeteo;

// Omvandlar DWD ICON:s prognosdata till den gemensamma datamodellen
public class DwdIconForecastMapper : IForecastSnapshotMapper
{
    public string SourceKey => "dwd-icon";

    public ForecastSnapshot Map(RawWeatherApiResponse rawResponse)
    {
        ArgumentNullException.ThrowIfNull(rawResponse);

        if (!string.Equals(
            rawResponse.SourceKey,
            SourceKey,
            StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Raw response does not belong to DWD ICON.",
                nameof(rawResponse));
        }

        DwdIconForecastResponse response;

        try
        {
            response = JsonSerializer.Deserialize<DwdIconForecastResponse>(
                rawResponse.RawJson)
                ?? throw new InvalidDataException(
                    "DWD ICON forecast response is null.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                "DWD ICON forecast response contains invalid JSON.",
                exception);
        }

        if (!string.Equals(
            response.Timezone,
            "Europe/Stockholm",
            StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                "DWD ICON forecast timezone is invalid.");
        }

        // Säkerställer att värdena har de enheter vi förväntar oss
        if (response.HourlyUnits is null ||
            response.HourlyUnits.Time != "unixtime" ||
            response.HourlyUnits.Temperature2m != "°C" ||
            response.HourlyUnits.Precipitation != "mm" ||
            response.HourlyUnits.WindSpeed10m != "m/s")
        {
            throw new InvalidDataException(
                "DWD ICON forecast units are invalid.");
        }

        if (!response.Latitude.HasValue ||
            !response.Longitude.HasValue)
        {
            throw new InvalidDataException(
                "DWD ICON forecast coordinates are missing.");
        }

        GeographicCoordinate forecastCoordinate;

        try
        {
            forecastCoordinate = new GeographicCoordinate(
                response.Latitude.Value,
                response.Longitude.Value);
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw new InvalidDataException(
                "DWD ICON forecast coordinates are invalid.",
                exception);
        }

        var times = response.Hourly?.Time;
        var temperatures = response.Hourly?.Temperature2m;
        var precipitations = response.Hourly?.Precipitation;
        var windSpeeds = response.Hourly?.WindSpeed10m;

        if (times is null ||
            times.Length == 0 ||
            temperatures is null ||
            precipitations is null ||
            windSpeeds is null)
        {
            throw new InvalidDataException(
                "DWD ICON forecast contains missing hourly data.");
        }

        // Alla mätvärden ska motsvara samma tidsindex
        if (times.Length != temperatures.Length ||
            times.Length != precipitations.Length ||
            times.Length != windSpeeds.Length)
        {
            throw new InvalidDataException(
                "DWD ICON forecast hourly arrays have different lengths.");
        }

        var values = new List<ForecastTimePoint>(times.Length);

        DateTimeOffset? previousTime = null;

        for (var index = 0; index < times.Length; index++)
        {
            DateTimeOffset validAtUtc;

            try
            {
                // Unix-tiden är redan UTC och ska inte få tidszonsförskjutningen adderad
                validAtUtc = DateTimeOffset.FromUnixTimeSeconds(
                    times[index]);
            }
            catch (ArgumentOutOfRangeException exception)
            {
                throw new InvalidDataException(
                    "DWD ICON forecast contains an invalid Unix timestamp.",
                    exception);
            }

            if (previousTime.HasValue &&
                validAtUtc - previousTime.Value != TimeSpan.FromHours(1))
            {
                throw new InvalidDataException(
                    "DWD ICON forecast timestamps must be chronological and hourly.");
            }

            previousTime = validAtUtc;

            var temperature = temperatures[index];
            var precipitation = precipitations[index];
            var windSpeed = windSpeeds[index];

            // Saknade värden ska aldrig ersättas med påhittade nollor
            if (!temperature.HasValue &&
                !precipitation.HasValue &&
                !windSpeed.HasValue)
            {
                continue;
            }

            // Nederbörden gäller timmen före angiven prognostidpunkt
            DateTimeOffset? precipitationIntervalStartUtc =
                precipitation.HasValue
                    ? validAtUtc.AddHours(-1)
                    : null;

            try
            {
                values.Add(new ForecastTimePoint(
                    validAtUtc: validAtUtc,
                    precipitationIntervalStartUtc:
                        precipitationIntervalStartUtc,
                    temperatureCelsius: temperature,
                    windSpeedMetersPerSecond: windSpeed,
                    precipitationMillimeters: precipitation));
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException(
                    $"DWD ICON forecast contains invalid values at {validAtUtc:O}.",
                    exception);
            }
        }

        if (values.Count == 0)
        {
            throw new InvalidDataException(
                "DWD ICON forecast contains no usable weather values.");
        }

        return new ForecastSnapshot(
            rawWeatherApiResponseId: rawResponse.Id,
            sourceKey: rawResponse.SourceKey,
            requestedCoordinate: new GeographicCoordinate(
                rawResponse.RequestedLatitude,
                rawResponse.RequestedLongitude),
            forecastCoordinate: forecastCoordinate,
            retrievedAtUtc: rawResponse.RetrievedAtUtc,
            // API:t anger svarstid, men inte prognosens skapelse- eller referenstid
            forecastCreatedAtUtc: null,
            forecastReferenceTimeUtc: null,
            values: values);
    }
}
