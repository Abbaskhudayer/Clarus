
using Clarus.Infrastructure.Configuration;

namespace Clarus.UnitTests.DataCollectionTests;

public class WeatherLocationOptionsTests
{
    [Fact]
    public void ToCoordinate_ValidLocation_ReturnsCoordinate()
    {
        var options = new WeatherLocationOptions
        {
            Name = "Malmö",
            Latitude = 55.6050,
            Longitude = 13.0038
        };

        var coordinate = options.ToCoordinate();

        Assert.Equal(55.6050, coordinate.Latitude);
        Assert.Equal(13.0038, coordinate.Longitude);
    }

    [Fact]
    public void ToCoordinate_MissingName_ThrowsException()
    {
        var options = new WeatherLocationOptions
        {
            Latitude = 55.6050,
            Longitude = 13.0038
        };

        Assert.Throws<InvalidOperationException>(
            () => options.ToCoordinate());
    }

    [Fact]
    public void ToCoordinate_MissingCoordinates_ThrowsException()
    {
        var options = new WeatherLocationOptions
        {
            Name = "Malmö"
        };

        Assert.Throws<InvalidOperationException>(
            () => options.ToCoordinate());
    }

    [Theory]
    [InlineData(91, 13.0038)]
    [InlineData(55.6050, 181)]
    [InlineData(double.NaN, 13.0038)]
    public void ToCoordinate_InvalidCoordinates_ThrowsException(
        double latitude,
        double longitude)
    {
        var options = new WeatherLocationOptions
        {
            Name = "Malmö",
            Latitude = latitude,
            Longitude = longitude
        };

        Assert.Throws<ArgumentOutOfRangeException>(
            () => options.ToCoordinate());
    }
}
