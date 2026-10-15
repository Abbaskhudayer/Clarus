using System.Text.Json;
using Clarus.Infrastructure.WeatherApis.Smhi;

namespace Clarus.IntegrationTests.WeatherApisTests;

public class SmhiForecastClientTests
{
    private const double MalmoLatitude = 55.6050;
    private const double MalmoLongitude = 13.0038;

    private const double HelsingborgLatitude = 56.0465;
    private const double HelsingborgLongitude = 12.6945;

    // Kontrollerar att båda orterna returnerar en komplett och användbar SNOW-prognos
    [Theory]
    [InlineData(MalmoLatitude, MalmoLongitude)]
    [InlineData(HelsingborgLatitude, HelsingborgLongitude)]
    public async Task GetForecastAsync_ForLocation_ReturnsExpectedForecast(
        double latitude,
        double longitude)
    {
        using var httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(30)
        };

        var client = new SmhiForecastClient(httpClient);

        var result = await client.GetForecastAsync(
            latitude,
            longitude);

        Assert.Equal("smhi-snow", result.SourceKey);
        Assert.Equal(latitude, result.RequestedLatitude);
        Assert.Equal(longitude, result.RequestedLongitude);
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
