using System.Net;
using System.Text;
using Clarus.Infrastructure.WeatherApis.MetNorway;

namespace Clarus.UnitTests.ForecastsTests;

public class MetNorwayForecastClientTests
{
    private const string ValidJson = """
    {
        "type": "Feature",
        "properties": {
            "meta": {
                "updated_at": "2026-10-15T19:31:55Z"
            }
        }
    }
    """;

    [Fact]
    public async Task GetForecastAsync_ValidResponse_PreservesRawJson()
    {
        using var handler = new StubHttpMessageHandler(
            _ => CreateResponse(HttpStatusCode.OK, ValidJson));

        using var httpClient = new HttpClient(handler);
        var client = new MetNorwayForecastClient(httpClient);

        var result = await client.GetForecastAsync(
            55.6050,
            13.0038);

        Assert.Equal("met-norway", client.SourceKey);
        Assert.Equal("met-norway", result.SourceKey);
        Assert.Equal(55.6050, result.RequestedLatitude);
        Assert.Equal(13.0038, result.RequestedLongitude);
        Assert.Equal(ValidJson, result.RawJson);

        Assert.Equal(
            "https://api.met.no/weatherapi/locationforecast/2.0/compact?lat=55.605&lon=13.0038",
            result.RequestUri.ToString());

        Assert.NotEqual(default, result.RetrievedAtUtc);
    }

    [Fact]
    public async Task GetForecastAsync_Request_UsesExpectedHeaders()
    {
        var requestChecked = false;

        using var handler = new StubHttpMessageHandler(request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("api.met.no", request.RequestUri?.Host);

            Assert.Contains(
                request.Headers.Accept,
                value => value.MediaType == "application/json");

            Assert.Contains(
                request.Headers.UserAgent,
                value => value.ToString().Contains(
                    "Clarus/1.0",
                    StringComparison.Ordinal));

            requestChecked = true;

            return CreateResponse(HttpStatusCode.OK, ValidJson);
        });

        using var httpClient = new HttpClient(handler);

        // Samma User-Agent-format som konfigureras i Workern
        httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Clarus/1.0 (test@example.com)");

        var client = new MetNorwayForecastClient(httpClient);

        await client.GetForecastAsync(55.6050, 13.0038);

        Assert.True(requestChecked);
    }

    [Fact]
    public async Task GetForecastAsync_Coordinates_UsesMaximumFourDecimals()
    {
        using var handler = new StubHttpMessageHandler(
            _ => CreateResponse(HttpStatusCode.OK, ValidJson));

        using var httpClient = new HttpClient(handler);
        var client = new MetNorwayForecastClient(httpClient);

        var result = await client.GetForecastAsync(
            55.60509,
            13.00389);

        Assert.Equal(
            "?lat=55.605&lon=13.0038",
            result.RequestUri.Query);
    }

    [Theory]
    [InlineData(91, 13.0038)]
    [InlineData(55.6050, 181)]
    [InlineData(double.NaN, 13.0038)]
    public async Task GetForecastAsync_InvalidCoordinates_Throws(
        double latitude,
        double longitude)
    {
        using var handler = new StubHttpMessageHandler(
            _ => CreateResponse(HttpStatusCode.OK, ValidJson));

        using var httpClient = new HttpClient(handler);
        var client = new MetNorwayForecastClient(httpClient);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => client.GetForecastAsync(latitude, longitude));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task GetForecastAsync_HttpFailure_Throws(
        HttpStatusCode statusCode)
    {
        using var handler = new StubHttpMessageHandler(
            _ => CreateResponse(statusCode, "API error"));

        using var httpClient = new HttpClient(handler);
        var client = new MetNorwayForecastClient(httpClient);

        var exception = await Assert.ThrowsAsync<HttpRequestException>(
            () => client.GetForecastAsync(55.6050, 13.0038));

        Assert.Equal(statusCode, exception.StatusCode);
    }

    [Fact]
    public async Task GetForecastAsync_NotModifiedWithoutValidator_Throws()
    {
        using var handler = new StubHttpMessageHandler(
            _ => new HttpResponseMessage(HttpStatusCode.NotModified));

        using var httpClient = new HttpClient(handler);
        var client = new MetNorwayForecastClient(httpClient);

        await Assert.ThrowsAsync<InvalidDataException>(
            () => client.GetForecastAsync(55.6050, 13.0038));
    }

    [Fact]
    public async Task GetForecastAsync_EmptyResponse_ThrowsInvalidDataException()
    {
        using var handler = new StubHttpMessageHandler(
            _ => CreateResponse(HttpStatusCode.OK, ""));

        using var httpClient = new HttpClient(handler);
        var client = new MetNorwayForecastClient(httpClient);

        await Assert.ThrowsAsync<InvalidDataException>(
            () => client.GetForecastAsync(55.6050, 13.0038));
    }

    [Fact]
    public async Task GetForecastIfModifiedAsync_Ok_PreservesCacheHeaders()
    {
        var expires = DateTimeOffset.Parse("2026-10-16T08:00:00Z");
        var lastModified = DateTimeOffset.Parse("2026-10-16T05:00:00Z");

        using var handler = new StubHttpMessageHandler(_ =>
        {
            var response = CreateResponse(HttpStatusCode.OK, ValidJson);

            response.Content.Headers.Expires = expires;
            response.Content.Headers.LastModified = lastModified;

            return response;
        });

        using var httpClient = new HttpClient(handler);
        var client = new MetNorwayForecastClient(httpClient);

        var result = await client.GetForecastIfModifiedAsync(
            55.6050,
            13.0038,
            null);

        Assert.NotNull(result.Forecast);
        Assert.Equal(ValidJson, result.Forecast.RawJson);
        Assert.Equal(expires, result.Forecast.ExpiresAtUtc);
        Assert.Equal(lastModified, result.Forecast.LastModifiedAtUtc);
    }

    [Fact]
    public async Task GetForecastIfModifiedAsync_304_UsesLastModifiedHeader()
    {
        var lastModified = DateTimeOffset.Parse("2026-10-16T05:00:00Z");
        var expires = DateTimeOffset.Parse("2026-10-16T08:00:00Z");

        var requestChecked = false;

        using var handler = new StubHttpMessageHandler(request =>
        {
            Assert.Equal(
                lastModified,
                request.Headers.IfModifiedSince);

            requestChecked = true;

            var response = new HttpResponseMessage(
                HttpStatusCode.NotModified)
            {
                Content = new ByteArrayContent([])
            };

            response.Content.Headers.Expires = expires;

            return response;
        });

        using var httpClient = new HttpClient(handler);
        var client = new MetNorwayForecastClient(httpClient);

        var result = await client.GetForecastIfModifiedAsync(
            55.6050,
            13.0038,
            lastModified);

        Assert.True(requestChecked);
        Assert.Null(result.Forecast);
        Assert.Equal(expires, result.ExpiresAtUtc);
    }

    [Fact]
    public async Task GetForecastIfModifiedAsync_203_ReturnsForecast()
    {
        using var handler = new StubHttpMessageHandler(
            _ => CreateResponse(
                HttpStatusCode.NonAuthoritativeInformation,
                ValidJson));

        using var httpClient = new HttpClient(handler);
        var client = new MetNorwayForecastClient(httpClient);

        var result = await client.GetForecastIfModifiedAsync(
            55.6050,
            13.0038,
            null);

        Assert.NotNull(result.Forecast);
        Assert.Equal(ValidJson, result.Forecast.RawJson);
    }

    private static HttpResponseMessage CreateResponse(
        HttpStatusCode statusCode,
        string content)
    {
        return new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(
                content,
                Encoding.UTF8,
                "application/json")
        };
    }

    // Ersätter HTTP-anrop med förutsägbara testsvar
    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, HttpResponseMessage> responseFactory)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            return Task.FromResult(responseFactory(request));
        }
    }
}
