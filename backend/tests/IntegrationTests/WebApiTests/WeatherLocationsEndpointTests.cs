using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Clarus.IntegrationTests.WebApiTests;

// Verifierar HTTP-svar och konfiguration för väderorterna
public class WeatherLocationsEndpointTests
    : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public WeatherLocationsEndpointTests(
        WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("Malmö", 55.605, 13.0038, "52350", 55.5715, 13.0708)]
    [InlineData("Helsingborg", 56.0465, 12.6945, "62040", 56.0304, 12.7628)]
    public async Task GetLocations_ReturnsConfiguredLocationAndStation(
        string name,
        double latitude,
        double longitude,
        string stationId,
        double observationLatitude,
        double observationLongitude)
    {
        using var client = CreateClient(_factory);
        using var response = await client.GetAsync("/api/locations");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        Assert.Equal(
            JsonValueKind.Array,
            document.RootElement.ValueKind);

        var locations = document.RootElement
            .EnumerateArray()
            .ToArray();

        Assert.Equal(2, locations.Length);

        var location = Assert.Single(
            locations,
            item => item.GetProperty("name").GetString() == name);

        Assert.Equal(
            latitude,
            location.GetProperty("latitude").GetDouble());

        Assert.Equal(
            longitude,
            location.GetProperty("longitude").GetDouble());

        Assert.Equal(
            stationId,
            location.GetProperty("observationStationId").GetString());

        Assert.Equal(
            observationLatitude,
            location.GetProperty("observationLatitude").GetDouble());

        Assert.Equal(
            observationLongitude,
            location.GetProperty("observationLongitude").GetDouble());
    }

    [Fact]
    public async Task GetLocations_WithoutMongoDbConfiguration_ReturnsOk()
    {
        // Ortlistan ska kunna hämtas utan databasanslutning
        using var factory = CreateFactoryWithConfiguration(
            new Dictionary<string, string?>
            {
                ["MongoDb:ConnectionString"] = "",
                ["MongoDb:DatabaseName"] = ""
            });

        using var client = CreateClient(factory);
        using var response = await client.GetAsync("/api/locations");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetLocations_FromConfiguredFrontendOrigin_AllowsCors()
    {
        using var client = CreateClient(_factory);

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "/api/locations");

        request.Headers.Add(
            "Origin",
            "http://localhost:5173");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        Assert.True(
            response.Headers.TryGetValues(
                "Access-Control-Allow-Origin",
                out var allowedOrigins));

        Assert.Contains(
            "http://localhost:5173",
            allowedOrigins);
    }

    [Theory]
    [InlineData(
        "WeatherLocations:0:Name",
        "",
        "Weather location name is required.")]
    [InlineData(
        "WeatherLocations:1:Name",
        "MALMÖ",
        "Duplicate weather location name:")]
    [InlineData(
        "SmhiObservationStations:0:Name",
        "Lund",
        "Observation location is not configured:")]
    [InlineData(
        "SmhiObservationStations:0:StationId",
        "",
        "Invalid SMHI station ID for")]
    [InlineData(
        "SmhiObservationStations:1:StationId",
        "52350",
        "Duplicate SMHI station ID:")]
    public void InvalidConfiguration_PreventsApplicationStartup(
        string setting,
        string value,
        string expectedMessage)
    {
        using var factory = CreateFactoryWithConfiguration(
            new Dictionary<string, string?>
            {
                [setting] = value
            });

        // Felaktig konfiguration ska förhindra uppstart
        var exception = Record.Exception(
            () => factory.CreateClient());

        Assert.NotNull(exception);
        Assert.Contains(
            expectedMessage,
            exception.ToString());
    }

    [Theory]
    [InlineData(
        "WeatherLocations:0:Latitude",
        "91",
        "Latitude must be between -90 and 90.")]
    [InlineData(
        "SmhiObservationStations:0:Longitude",
        "181",
        "Longitude must be between -180 and 180.")]
    public void InvalidCoordinates_PreventApplicationStartup(
        string setting,
        string value,
        string expectedMessage)
    {
        using var factory = CreateFactoryWithConfiguration(
            new Dictionary<string, string?>
            {
                [setting] = value
            });

        var exception = Record.Exception(
            () => factory.CreateClient());

        Assert.NotNull(exception);
        Assert.Contains(
            expectedMessage,
            exception.ToString());
    }

    private static WebApplicationFactory<Program>
        CreateFactoryWithConfiguration(
            Dictionary<string, string?> settings)
    {
        return new ConfiguredWebApplicationFactory(settings);
    }

    private static HttpClient CreateClient(
        WebApplicationFactory<Program> factory)
    {
        return factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });
    }

    // Tillför testinställningar innan Program.cs läser konfigurationen
    private sealed class ConfiguredWebApplicationFactory
        : WebApplicationFactory<Program>
    {
        private readonly Dictionary<string, string?> _settings;

        public ConfiguredWebApplicationFactory(
            Dictionary<string, string?> settings)
        {
            _settings = settings;
        }

        protected override IHost CreateHost(IHostBuilder builder)
        {
            builder.ConfigureHostConfiguration(configuration =>
            {
                configuration.AddInMemoryCollection(_settings);
            });

            return base.CreateHost(builder);
        }
    }
}
