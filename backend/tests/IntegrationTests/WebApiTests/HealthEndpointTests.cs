using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace Clarus.IntegrationTests.WebApiTests;

// Verifierar WebApi:s och MongoDB:s hälsokontroller
public class HealthEndpointTests
    : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public HealthEndpointTests(
        WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task GetHealth_WithoutMongoDbConfiguration_ReturnsOk()
    {
        // API:ets hälsa ska inte bero på MongoDB
        using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration(
                (_, configuration) =>
                {
                    configuration.AddInMemoryCollection(
                        new Dictionary<string, string?>
                        {
                            ["MongoDb:ConnectionString"] = "",
                            ["MongoDb:DatabaseName"] = ""
                        });
                });
        });

        using var client = CreateClient(factory);
        using var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        Assert.Equal(
            "ok",
            document.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task GetMongoHealth_WithAvailableDatabase_ReturnsOk()
    {
        // Kontrollerar den verkliga MongoDB-anslutningen
        using var client = CreateClient(_factory);

        using var response = await client.GetAsync("/health/mongodb");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        Assert.Equal(
            "ok",
            document.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task GetMongoHealth_WithoutConnectionString_Returns503()
    {
        // Databasfel ska ge 503 utan att exponera anslutningsuppgifter
        using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration(
                (_, configuration) =>
                {
                    configuration.AddInMemoryCollection(
                        new Dictionary<string, string?>
                        {
                            ["MongoDb:ConnectionString"] = "",
                            ["MongoDb:DatabaseName"] = ""
                        });
                });
        });

        using var client = CreateClient(factory);

        using var response = await client.GetAsync("/health/mongodb");

        Assert.Equal(
            HttpStatusCode.ServiceUnavailable,
            response.StatusCode);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        Assert.Equal(
            "MongoDB connection failed",
            document.RootElement.GetProperty("title").GetString());

        Assert.Equal(
            503,
            document.RootElement.GetProperty("status").GetInt32());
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
}
