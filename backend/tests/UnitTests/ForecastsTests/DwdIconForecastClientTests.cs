using System.Net;
using System.Text;
using Clarus.Infrastructure.WeatherApis.OpenMeteo;

namespace Clarus.UnitTests.ForecastsTests;

// Verifierar DWD ICON-klientens anrop och felhantering
public class DwdIconForecastClientTests
{
    private const string ValidJson = """
    {
        "latitude": 55.6,
        "longitude": 13,
        "timezone": "Europe/Stockholm",
        "hourly": {
            "time": [1792188000],
            "temperature_2m": [10.5],
            "precipitation": [0],
            "wind_speed_10m": [3.4]
        }
    }
    """;

    [Fact]
    public async Task GetForecastAsync_ValidResponse_PreservesRawJson()
    {
        using var handler = new StubHttpMessageHandler(
            _ => CreateResponse(HttpStatusCode.OK, ValidJson));

        using var httpClient = new HttpClient(handler);
        var client = new DwdIconForecastClient(httpClient);

        var before = DateTimeOffset.UtcNow;

        var result = await client.GetForecastAsync(
            55.6050,
            13.0038);

        var after = DateTimeOffset.UtcNow;

        Assert.Equal("dwd-icon", client.SourceKey);
        Assert.Equal("dwd-icon", result.SourceKey);

        Assert.Equal(55.6050, result.RequestedLatitude);
        Assert.Equal(13.0038, result.RequestedLongitude);
        Assert.Equal(ValidJson, result.RawJson);

        Assert.InRange(result.RetrievedAtUtc, before, after);

        Assert.Null(result.ExpiresAtUtc);
        Assert.Null(result.LastModifiedAtUtc);
    }

    [Theory]
    [InlineData(
        55.6050,
        13.0038,
        "https://api.open-meteo.com/v1/dwd-icon?latitude=55.6050&longitude=13.0038&hourly=temperature_2m,precipitation,wind_speed_10m&wind_speed_unit=ms&forecast_days=9&timezone=Europe%2FStockholm&timeformat=unixtime")]
    [InlineData(
        56.0465,
        12.6945,
        "https://api.open-meteo.com/v1/dwd-icon?latitude=56.0465&longitude=12.6945&hourly=temperature_2m,precipitation,wind_speed_10m&wind_speed_unit=ms&forecast_days=9&timezone=Europe%2FStockholm&timeformat=unixtime")]
    public async Task GetForecastAsync_Location_UsesExpectedRequestUri(
        double latitude,
        double longitude,
        string expectedUri)
    {
        using var handler = new StubHttpMessageHandler(request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal(expectedUri, request.RequestUri?.ToString());

            Assert.Contains(
                request.Headers.Accept,
                header => header.MediaType == "application/json");

            return CreateResponse(HttpStatusCode.OK, ValidJson);
        });

        using var httpClient = new HttpClient(handler);
        var client = new DwdIconForecastClient(httpClient);

        var result = await client.GetForecastAsync(
            latitude,
            longitude);

        Assert.Equal(expectedUri, result.RequestUri.ToString());
        Assert.Equal(latitude, result.RequestedLatitude);
        Assert.Equal(longitude, result.RequestedLongitude);
    }

    [Fact]
    public async Task GetForecastAsync_Coordinates_UsesInvariantCulture()
    {
        using var handler = new StubHttpMessageHandler(
            _ => CreateResponse(HttpStatusCode.OK, ValidJson));

        using var httpClient = new HttpClient(handler);
        var client = new DwdIconForecastClient(httpClient);

        var result = await client.GetForecastAsync(
            55.60509,
            13.00389);

        Assert.Contains(
            "latitude=55.60509",
            result.RequestUri.Query);

        Assert.Contains(
            "longitude=13.00389",
            result.RequestUri.Query);

        Assert.DoesNotContain(
            "55,60509",
            result.RequestUri.ToString());
    }

    [Theory]
    [InlineData(91.0, 13.0038)]
    [InlineData(-91.0, 13.0038)]
    [InlineData(55.6050, 181.0)]
    [InlineData(55.6050, -181.0)]
    [InlineData(double.NaN, 13.0038)]
    [InlineData(double.PositiveInfinity, 13.0038)]
    [InlineData(55.6050, double.NegativeInfinity)]
    public async Task GetForecastAsync_InvalidCoordinates_Throws(
        double latitude,
        double longitude)
    {
        using var handler = new StubHttpMessageHandler(
            _ => CreateResponse(HttpStatusCode.OK, ValidJson));

        using var httpClient = new HttpClient(handler);
        var client = new DwdIconForecastClient(httpClient);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => client.GetForecastAsync(latitude, longitude));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task GetForecastAsync_HttpFailure_Throws(
        HttpStatusCode statusCode)
    {
        using var handler = new StubHttpMessageHandler(
            _ => CreateResponse(statusCode, "API error"));

        using var httpClient = new HttpClient(handler);
        var client = new DwdIconForecastClient(httpClient);

        var exception = await Assert.ThrowsAsync<HttpRequestException>(
            () => client.GetForecastAsync(55.6050, 13.0038));

        Assert.Equal(statusCode, exception.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GetForecastAsync_EmptyResponse_ThrowsInvalidDataException(
        string content)
    {
        using var handler = new StubHttpMessageHandler(
            _ => CreateResponse(HttpStatusCode.OK, content));

        using var httpClient = new HttpClient(handler);
        var client = new DwdIconForecastClient(httpClient);

        await Assert.ThrowsAsync<InvalidDataException>(
            () => client.GetForecastAsync(55.6050, 13.0038));
    }

    [Fact]
    public async Task GetForecastAsync_NoContent_ThrowsInvalidDataException()
    {
        using var handler = new StubHttpMessageHandler(
            _ => new HttpResponseMessage(HttpStatusCode.NoContent));

        using var httpClient = new HttpClient(handler);
        var client = new DwdIconForecastClient(httpClient);

        await Assert.ThrowsAsync<InvalidDataException>(
            () => client.GetForecastAsync(55.6050, 13.0038));
    }

    [Fact]
    public async Task GetForecastAsync_Cancellation_ThrowsOperationCanceledException()
    {
        using var handler = new StubHttpMessageHandler(
            _ => CreateResponse(HttpStatusCode.OK, ValidJson));

        using var httpClient = new HttpClient(handler);
        var client = new DwdIconForecastClient(httpClient);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.GetForecastAsync(
                55.6050,
                13.0038,
                cancellation.Token));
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

    // Ersätter HTTP-anrop med kontrollerade testsvar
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
