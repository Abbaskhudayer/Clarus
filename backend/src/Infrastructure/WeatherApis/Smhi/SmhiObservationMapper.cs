using System.Globalization;
using System.Text.Json;
using Clarus.Application.Interfaces.WeatherApis;
using Clarus.Domain.DataCollection;
using Clarus.Domain.Locations;
using Clarus.Domain.Observations;

namespace Clarus.Infrastructure.WeatherApis.Smhi;

// Omvandlar SMHI:s stationsdata till en gemensam observationsmodell
public class SmhiObservationMapper : IObservationMapper
{
    public string SourceKey => SmhiObservationClient.SourceKeyValue;

    public IReadOnlyList<WeatherObservation> Map(
        RawWeatherApiResponse rawResponse,
        string locationName,
        string stationId,
        int parameterId)
    {
        ArgumentNullException.ThrowIfNull(rawResponse);

        if (string.IsNullOrWhiteSpace(locationName) ||
            string.IsNullOrWhiteSpace(stationId))
        {
            throw new ArgumentException(
                "Observation location and station are required.");
        }

        if (parameterId is not (1 or 4 or 7))
        {
            throw new ArgumentOutOfRangeException(
                nameof(parameterId));
        }

        if (!string.Equals(
            rawResponse.SourceKey,
            SourceKey,
            StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Raw response does not belong to SMHI observations.",
                nameof(rawResponse));
        }

        SmhiObservationResponse response;

        try
        {
            response = JsonSerializer.Deserialize<SmhiObservationResponse>(
                rawResponse.RawJson)
                ?? throw new InvalidDataException(
                    "SMHI observation response is null.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                "SMHI observation response contains invalid JSON.",
                exception);
        }

        if (response.Parameter is null ||
            response.Station is null ||
            response.Period is null ||
            response.Position is null ||
            response.Value is null)
        {
            throw new InvalidDataException(
                "SMHI observation response is incomplete.");
        }

        if (!string.Equals(
                response.Station.Key,
                stationId,
                StringComparison.Ordinal) ||
            !string.Equals(
                response.Parameter.Key,
                parameterId.ToString(CultureInfo.InvariantCulture),
                StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                "SMHI returned a different station or parameter.");
        }

        if (!string.Equals(
            response.Period.Key,
            "latest-day",
            StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                "SMHI returned an unexpected observation period.");
        }

        if (string.IsNullOrWhiteSpace(response.Station.Name) ||
            string.IsNullOrWhiteSpace(response.Parameter.Unit))
        {
            throw new InvalidDataException(
                "SMHI observation metadata is incomplete.");
        }

        if (response.Position.Length == 0 ||
            response.Value.Length == 0)
        {
            throw new InvalidDataException(
                "SMHI observation response contains no measurements or positions.");
        }

        var observations = new List<WeatherObservation>(
            response.Value.Length);

        var timestamps = new HashSet<long>();

        foreach (var entry in response.Value)
        {
            if (entry is null)
            {
                throw new InvalidDataException(
                    "SMHI returned an invalid observation entry.");
            }

            if (!timestamps.Add(entry.Date))
            {
                throw new InvalidDataException(
                    "SMHI returned duplicate observation timestamps.");
            }

            if (!double.TryParse(
                entry.Value,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var numericValue) ||
                !double.IsFinite(numericValue))
            {
                throw new InvalidDataException(
                    $"SMHI returned an invalid value at {entry.Date}.");
            }

            // Väljer stationspositionen som gällde vid mätningen
            var position = response.Position
                .Where(item =>
                    item is not null &&
                    item.From <= entry.Date &&
                    (!item.To.HasValue ||
                     entry.Date <= item.To.Value))
                .OrderByDescending(item => item.From)
                .FirstOrDefault();

            if (position is null)
            {
                throw new InvalidDataException(
                    $"No station position was valid at {entry.Date}.");
            }

            try
            {
                var observedAtUtc =
                    DateTimeOffset.FromUnixTimeMilliseconds(entry.Date);

                // Timnederbörden avser föregående timme
                DateTimeOffset? intervalStartUtc =
                    parameterId == 7
                        ? observedAtUtc.AddHours(-1)
                        : null;

                observations.Add(new WeatherObservation(
                    rawWeatherApiResponseId: rawResponse.Id,
                    sourceKey: rawResponse.SourceKey,
                    locationName: locationName,
                    stationId: response.Station.Key,
                    stationName: response.Station.Name,
                    stationCoordinate: new GeographicCoordinate(
                        position.Latitude,
                        position.Longitude),
                    parameterId: parameterId,
                    observedAtUtc: observedAtUtc,
                    intervalStartUtc: intervalStartUtc,
                    value: numericValue,
                    unit: response.Parameter.Unit,
                    quality: entry.Quality,
                    retrievedAtUtc: rawResponse.RetrievedAtUtc));
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException(
                    $"SMHI returned invalid observation data at {entry.Date}.",
                    exception);
            }
        }

        return Array.AsReadOnly(observations.ToArray());
    }
}
