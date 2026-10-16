using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using Clarus.Application.Interfaces.WeatherApis;
using Clarus.Application.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Clarus.Infrastructure.WeatherApis.MetNorway;

public class MetNorwayForecastClient : IForecastApiClient
{
    private const string BaseUrl =
        "https://api.met.no/weatherapi/locationforecast/2.0/compact";

    private readonly HttpClient _httpClient;
    private readonly ILogger<MetNorwayForecastClient> _logger;

    public MetNorwayForecastClient(
        HttpClient httpClient,
        ILogger<MetNorwayForecastClient>? logger = null)
    {
        _httpClient = httpClient;
        _logger = logger
            ?? NullLogger<MetNorwayForecastClient>.Instance;
    }

    public string SourceKey => "met-norway";

    // Hämtar hela prognossvaret från MET Norway
    public async Task<ForecastApiResult> GetForecastAsync(
        double latitude,
        double longitude,
        CancellationToken cancellationToken = default)
    {
        var result = await GetForecastIfModifiedAsync(
            latitude,
            longitude,
            null,
            cancellationToken);

        return result.Forecast
            ?? throw new InvalidDataException(
                "MET Norway returned no forecast response.");
    }

    // Hämtar bara nytt innehåll när en tidigare prognos har ändrats
    public async Task<(
        ForecastApiResult? Forecast,
        DateTimeOffset? ExpiresAtUtc)> GetForecastIfModifiedAsync(
        double latitude,
        double longitude,
        DateTimeOffset? lastModifiedAtUtc,
        CancellationToken cancellationToken = default)
    {
        ValidateCoordinates(latitude, longitude);

        var requestUri = BuildRequestUri(latitude, longitude);

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            requestUri);

        request.Headers.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/json"));

        if (lastModifiedAtUtc.HasValue)
        {
            // Använder den tidigare HTTP-tidsstämpeln utan att hitta på en ny
            request.Headers.IfModifiedSince =
                lastModifiedAtUtc.Value.ToUniversalTime();
        }

        using var response = await _httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        var expiresAtUtc =
            response.Content?.Headers.Expires?.ToUniversalTime();

        if (response.StatusCode == HttpStatusCode.NotModified)
        {
            if (!lastModifiedAtUtc.HasValue)
            {
                throw new InvalidDataException(
                    "MET Norway returned 304 without a conditional request.");
            }

            // Ett 304-svar saknar ny JSON och ska inte bli ett nytt råsvar
            return (null, expiresAtUtc);
        }

        if (response.StatusCode == HttpStatusCode.NonAuthoritativeInformation)
        {
            _logger.LogWarning(
                "MET Norway returned HTTP 203. The forecast product may be deprecated.");
        }

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            throw new HttpRequestException(
                "MET Norway rate limit reached. Further requests must be paused.",
                null,
                HttpStatusCode.TooManyRequests);
        }

        response.EnsureSuccessStatusCode();

        if (response.Content is null)
        {
            throw new InvalidDataException(
                "MET Norway returned a response without content.");
        }

        var rawJson = await response.Content.ReadAsStringAsync(
            cancellationToken);

        if (string.IsNullOrWhiteSpace(rawJson))
        {
            throw new InvalidDataException(
                "MET Norway returned an empty forecast response.");
        }

        var lastModified =
            response.Content.Headers.LastModified?.ToUniversalTime();

        var forecast = new ForecastApiResult(
            SourceKey,
            latitude,
            longitude,
            requestUri,
            DateTimeOffset.UtcNow,
            rawJson,
            expiresAtUtc,
            lastModified);

        return (forecast, expiresAtUtc);
    }

    // Begränsar koordinater till fyra decimaler enligt API:ets krav
    private static Uri BuildRequestUri(
        double latitude,
        double longitude)
    {
        var latitudeValue = (
            Math.Truncate(latitude * 10_000) / 10_000)
            .ToString("0.####", CultureInfo.InvariantCulture);

        var longitudeValue = (
            Math.Truncate(longitude * 10_000) / 10_000)
            .ToString("0.####", CultureInfo.InvariantCulture);

        return new Uri(
            $"{BaseUrl}?lat={latitudeValue}&lon={longitudeValue}");
    }

    // Kontrollerar koordinaterna innan ett API-anrop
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
