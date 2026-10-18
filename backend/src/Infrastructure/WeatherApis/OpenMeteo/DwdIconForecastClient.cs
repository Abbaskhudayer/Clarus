using System.Globalization;
using System.Net.Http.Headers;
using Clarus.Application.Interfaces.WeatherApis;
using Clarus.Application.Models;

namespace Clarus.Infrastructure.WeatherApis.OpenMeteo;

// Hämtar DWD ICON-prognoser via Open-Meteos API
public class DwdIconForecastClient : IForecastApiClient
{
    private const string BaseUrl =
        "https://api.open-meteo.com/v1/dwd-icon";

    private const string Parameters =
        "temperature_2m,precipitation,wind_speed_10m";

    private readonly HttpClient _httpClient;

    public DwdIconForecastClient(HttpClient httpClient)
    {
        ArgumentNullException.ThrowIfNull(httpClient);

        _httpClient = httpClient;
    }

    public string SourceKey => "dwd-icon";

    // Hämtar prognosen med åtta kalenderdagar och bevarar originalsvaret
    public async Task<ForecastApiResult> GetForecastAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken = default)
    {
        ValidateCoordinates(latitude, longitude);

        var requestUri = BuildRequestUri(latitude, longitude);

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            requestUri);

        request.Headers.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await _httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        response.EnsureSuccessStatusCode();

        var rawJson = await response.Content.ReadAsStringAsync(
            cancellationToken);

        if (string.IsNullOrWhiteSpace(rawJson))
        {
            throw new InvalidDataException(
                "DWD ICON returned an empty forecast response.");
        }

        return new ForecastApiResult(
            SourceKey,
            latitude,
            longitude,
            requestUri,
            DateTimeOffset.UtcNow,
            rawJson);
    }

    // Bygger API-adressen med den fastställda prognoskonfigurationen
    private static Uri BuildRequestUri(
        double latitude,
        double longitude)
    {
        // Behåller minst fyra decimaler utan att använda svensk decimalavskiljare
        var latitudeValue = latitude.ToString(
            "0.0000####",
            CultureInfo.InvariantCulture);

        var longitudeValue = longitude.ToString(
            "0.0000####",
            CultureInfo.InvariantCulture);

        return new Uri(
            $"{BaseUrl}?latitude={latitudeValue}" +
            $"&longitude={longitudeValue}" +
            $"&hourly={Parameters}" +
            "&wind_speed_unit=ms" +
            "&forecast_days=8" +
            "&timezone=Europe%2FStockholm" +
            "&timeformat=unixtime");
    }

    // Kontrollerar koordinaterna innan API-anropet
    private static void ValidateCoordinates(
        double latitude,
        double longitude)
    {
        if (!double.IsFinite(latitude) ||
            latitude is < -90 or > 90)
        {
            throw new ArgumentOutOfRangeException(
                nameof(latitude),
                "Latitude must be between -90 and 90.");
        }

        if (!double.IsFinite(longitude) ||
            longitude is < -180 or > 180)
        {
            throw new ArgumentOutOfRangeException(
                nameof(longitude),
                "Longitude must be between -180 and 180.");
        }
    }
}
