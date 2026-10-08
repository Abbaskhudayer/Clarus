using System.Text.Json;
using Clarus.Infrastructure.WeatherApis.Smhi;

namespace Clarus.IntegrationTests.WeatherApisTests;

public class SmhiForecastClientTests
{
    private const double MalmoLatitude = 55.6050;
    private const double MalmoLongitude = 13.0038;

    // Kontrollerar att Malmö-anropet returnerar en komplett och användbar SNOW-prognos
    [Fact]
    public async Task GetForecastAsync_ForMalmo_ReturnsExpectedForecast()
    {
        using var httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(30)
        };

        var client = new SmhiForecastClient(httpClient);

        var result = await client.GetForecastAsync(
            MalmoLatitude,
            MalmoLongitude);

        Assert.Equal("smhi-snow", result.SourceKey);
        Assert.Equal(MalmoLatitude, result.RequestedLatitude);
        Assert.Equal(MalmoLongitude, result.RequestedLongitude);
        Assert.False(string.IsNullOrWhiteSpace(result.RawJson));

        var forecast = JsonSerializer.Deserialize<SmhiForecastResponse>(
            result.RawJson);

        Assert.NotNull(forecast);
        Assert.NotEqual(default, forecast.CreatedTime);
        Assert.NotEqual(default, forecast.ReferenceTime);

        Assert.Equal("Point", forecast.Geometry.Type);
        Assert.Equal(2, forecast.Geometry.Coordinates.Length);

        Assert.NotEmpty(forecast.TimeSeries);

        Assert.All(
            forecast.TimeSeries,
            entry =>
            {
                Assert.NotEqual(default, entry.Time);
                Assert.True(entry.IntervalParametersStartTime.HasValue);
                Assert.True(entry.Data.AirTemperature.HasValue);
                Assert.True(entry.Data.WindSpeed.HasValue);
                Assert.True(
                    entry.Data.PrecipitationAmountMeanDeterministic.HasValue);
            });

        // Clarus behöver minst sju prognosdygn för jämförelse per prognoshorisont
        var forecastSpan =
            forecast.TimeSeries[^1].Time -
            forecast.TimeSeries[0].Time;

        Assert.True(
            forecastSpan >= TimeSpan.FromDays(7),
            $"Expected at least 7 forecast days, but received {forecastSpan.TotalDays:F1}.");
    }
}