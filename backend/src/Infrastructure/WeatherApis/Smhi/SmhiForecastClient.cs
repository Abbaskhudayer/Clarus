using System.Globalization;
using System.Net.Http.Headers;
using Clarus.Application.Interfaces.WeatherApis;
using Clarus.Application.Models;


namespace Clarus.Infrastructure.WeatherApis.Smhi;

public class SmhiForecastClient : IForecastApiClient
{
    private const string BaseUrl =
        "https://opendata-download-metfcst.smhi.se/api/category/snow1g/version/1/geotype/point";

    private const string Parameters =
        "air_temperature,wind_speed,precipitation_amount_mean_deterministic";

    private readonly HttpClient _httpClient;

    public SmhiForecastClient(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public string SourceKey => "smhi-snow";

    // Hämtar hela prognossvaret från SMHI för angivna koordinater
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
                "SMHI returned an empty forecast response.");
        }

        return new ForecastApiResult(
            SourceKey,
            latitude,
            longitude,
            requestUri,
            DateTimeOffset.UtcNow,
            rawJson);
    }

    // Bygger URL för SMHI:s punktprognos
    private static Uri BuildRequestUri(
        double latitude,
        double longitude)
    {
        // Formaterar koordinater med punkt som decimaltecken för API-anropet
        var latitudeValue = latitude.ToString(
            "0.######",
            CultureInfo.InvariantCulture);

        var longitudeValue = longitude.ToString(
            "0.######",
            CultureInfo.InvariantCulture);

        return new Uri(
            $"{BaseUrl}/lon/{longitudeValue}/lat/{latitudeValue}/data.json" +
            $"?parameters={Parameters}");
    }

    // Kontrollerar att koordinaterna ligger inom giltiga intervall
    private static void ValidateCoordinates(
        double latitude,
        double longitude)
    {
        if (latitude is < -90 or > 90)
        {
            throw new ArgumentOutOfRangeException(
                nameof(latitude),
                "Latitude must be between -90 and 90.");
        }

        if (longitude is < -180 or > 180)
        {
            throw new ArgumentOutOfRangeException(
                nameof(longitude),
                "Longitude must be between -180 and 180.");
        }
    }
}