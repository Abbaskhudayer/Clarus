using System.Net.Http.Headers;
using Clarus.Application.Interfaces.WeatherApis;
using Clarus.Domain.DataCollection;
using Clarus.Domain.Locations;

namespace Clarus.Infrastructure.WeatherApis.Smhi;

// Hämtar timvisa stationsobservationer från SMHI
public class SmhiObservationClient : IObservationApiClient
{
    private const string BaseUrl =
        "https://opendata-download-metobs.smhi.se/api/version/latest";

    public const string SourceKeyValue = "smhi-metobs";

    private readonly HttpClient _httpClient;
    private readonly TimeProvider _timeProvider;

    public SmhiObservationClient(
        HttpClient httpClient,
        TimeProvider timeProvider)
    {
        _httpClient = httpClient
            ?? throw new ArgumentNullException(nameof(httpClient));

        _timeProvider = timeProvider
            ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public string SourceKey => SourceKeyValue;

    // Hämtar det senaste dygnets värden för en station och parameter
    public async Task<RawWeatherApiResponse> GetObservationsAsync(
        string stationId,
        int parameterId,
        double latitude,
        double longitude,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(stationId) ||
            !stationId.All(char.IsAsciiDigit))
        {
            throw new ArgumentException(
                "SMHI station ID must contain only digits.",
                nameof(stationId));
        }

        if (parameterId is not (1 or 4 or 7))
        {
            throw new ArgumentOutOfRangeException(
                nameof(parameterId));
        }

        // Säkerställer att den konfigurerade stationen har giltiga koordinater
        _ = new GeographicCoordinate(latitude, longitude);

        var requestUri = new Uri(
            $"{BaseUrl}/parameter/{parameterId}" +
            $"/station/{stationId.Trim()}/period/latest-day/data.json");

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
                "SMHI returned an empty observation response.");
        }

        return new RawWeatherApiResponse(
            SourceKey,
            latitude,
            longitude,
            requestUri,
            _timeProvider.GetUtcNow(),
            rawJson);
    }
}
