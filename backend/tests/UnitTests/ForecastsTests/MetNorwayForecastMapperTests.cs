using System.Globalization;
using Clarus.Domain.DataCollection;
using Clarus.Infrastructure.WeatherApis.MetNorway;

namespace Clarus.UnitTests.ForecastsTests;

public class MetNorwayForecastMapperTests
{
    [Fact]
    public void Map_ValidResponse_CreatesCompleteSnapshot()
    {
        var raw = CreateRawResponse(CreateJson());
        var snapshot = new MetNorwayForecastMapper().Map(raw);

        Assert.NotEqual(Guid.Empty, snapshot.Id);
        Assert.Equal(raw.Id, snapshot.RawWeatherApiResponseId);
        Assert.Equal("met-norway", snapshot.SourceKey);
        Assert.Equal(raw.RetrievedAtUtc, snapshot.RetrievedAtUtc);

        Assert.Equal(55.6050, snapshot.RequestedCoordinate.Latitude);
        Assert.Equal(13.0038, snapshot.RequestedCoordinate.Longitude);
        Assert.Equal(55.6050, snapshot.ForecastCoordinate.Latitude);
        Assert.Equal(13.0038, snapshot.ForecastCoordinate.Longitude);

        Assert.Null(snapshot.ForecastCreatedAtUtc);
        Assert.Null(snapshot.ForecastReferenceTimeUtc);

        Assert.Equal(2, snapshot.Values.Count);

        var first = snapshot.Values[0];

        Assert.Equal(
            DateTimeOffset.Parse("2026-10-16T21:00:00Z"),
            first.ValidAtUtc);

        Assert.Equal(13.2, first.TemperatureCelsius);
        Assert.Equal(5.3, first.WindSpeedMetersPerSecond);
        Assert.Null(first.PrecipitationMillimeters);
        Assert.Null(first.PrecipitationIntervalStartUtc);

        var second = snapshot.Values[1];

        Assert.Equal(13.5, second.TemperatureCelsius);
        Assert.Equal(5.7, second.WindSpeedMetersPerSecond);
    }

    [Theory]
    [InlineData(55.6050, 13.0038, "2026-10-16T21:00:00Z", 0.6, 10.0)]
    [InlineData(56.0465, 12.6945, "2026-10-16T16:00:00Z", 0.3, 7.5)]
    public void Map_OneHourInterval_UsesOnlyOneHourPrecipitation(
        double latitude,
        double longitude,
        string startTime,
        double oneHourPrecipitation,
        double sixHourPrecipitation)
    {
        var json = CreateJson(
            startTime: startTime,
            latitude: latitude,
            longitude: longitude,
            oneHourPrecipitation: oneHourPrecipitation,
            sixHourPrecipitation: sixHourPrecipitation);

        var raw = CreateRawResponse(json, latitude, longitude);
        var snapshot = new MetNorwayForecastMapper().Map(raw);

        var start = DateTimeOffset.Parse(startTime);
        var second = snapshot.Values[1];

        // En timmes nederbörd ska inte blandas med sex timmars nederbörd
        Assert.Equal(oneHourPrecipitation, second.PrecipitationMillimeters);
        Assert.Equal(start, second.PrecipitationIntervalStartUtc);
        Assert.Equal(start.AddHours(1), second.ValidAtUtc);
    }

    [Theory]
    [InlineData(55.6050, 13.0038, "2026-10-25T00:00:00Z", 3.2)]
    [InlineData(56.0465, 12.6945, "2026-10-23T06:00:00Z", 2.2)]
    public void Map_SixHourInterval_UsesSixHourPrecipitation(
        double latitude,
        double longitude,
        string startTime,
        double sixHourPrecipitation)
    {
        var json = CreateJson(
            startTime: startTime,
            intervalHours: 6,
            latitude: latitude,
            longitude: longitude,
            oneHourPrecipitation: 99,
            sixHourPrecipitation: sixHourPrecipitation);

        var snapshot = new MetNorwayForecastMapper().Map(
            CreateRawResponse(json, latitude, longitude));

        var start = DateTimeOffset.Parse(startTime);
        var second = snapshot.Values[1];

        Assert.Equal(2, snapshot.Values.Count);
        Assert.Equal(sixHourPrecipitation, second.PrecipitationMillimeters);
        Assert.Equal(start, second.PrecipitationIntervalStartUtc);
        Assert.Equal(start.AddHours(6), second.ValidAtUtc);
    }

    [Fact]
    public void Map_MissingPrecipitation_PreservesNull()
    {
        var json = CreateJson(
            oneHourPrecipitation: null,
            sixHourPrecipitation: 5);

        var snapshot = new MetNorwayForecastMapper().Map(
            CreateRawResponse(json));

        var second = snapshot.Values[1];

        Assert.Null(second.PrecipitationMillimeters);
        Assert.Null(second.PrecipitationIntervalStartUtc);
        Assert.Equal(13.5, second.TemperatureCelsius);
        Assert.Equal(5.7, second.WindSpeedMetersPerSecond);
    }

    [Fact]
    public void Map_UnsupportedInterval_DoesNotInventPrecipitation()
    {
        var json = CreateJson(
            intervalHours: 3,
            oneHourPrecipitation: 1,
            sixHourPrecipitation: 6);

        var snapshot = new MetNorwayForecastMapper().Map(
            CreateRawResponse(json));

        Assert.Null(snapshot.Values[1].PrecipitationMillimeters);
        Assert.Null(snapshot.Values[1].PrecipitationIntervalStartUtc);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Map_NonChronologicalTimes_ThrowsInvalidDataException(
        int intervalHours)
    {
        var json = CreateJson(intervalHours: intervalHours);

        Assert.Throws<InvalidDataException>(
            () => new MetNorwayForecastMapper().Map(
                CreateRawResponse(json)));
    }

    [Fact]
    public void Map_WrongSource_ThrowsArgumentException()
    {
        var raw = CreateRawResponse(
            CreateJson(),
            sourceKey: "smhi-snow");

        Assert.Throws<ArgumentException>(
            () => new MetNorwayForecastMapper().Map(raw));
    }

    [Fact]
    public void Map_InvalidJson_ThrowsInvalidDataException()
    {
        Assert.Throws<InvalidDataException>(
            () => new MetNorwayForecastMapper().Map(
                CreateRawResponse("{invalid-json}")));
    }

    [Fact]
    public void Map_InvalidCoordinates_ThrowsInvalidDataException()
    {
        var json = CreateJson(longitude: 999);

        Assert.Throws<InvalidDataException>(
            () => new MetNorwayForecastMapper().Map(
                CreateRawResponse(json)));
    }

    [Fact]
    public void Map_NegativePrecipitation_ThrowsInvalidDataException()
    {
        var json = CreateJson(oneHourPrecipitation: -1);

        Assert.Throws<InvalidDataException>(
            () => new MetNorwayForecastMapper().Map(
                CreateRawResponse(json)));
    }

    [Fact]
    public void Map_EmptyTimeSeries_ThrowsInvalidDataException()
    {
        const string json = """
        {
            "type": "Feature",
            "geometry": {
                "type": "Point",
                "coordinates": [13.0038, 55.605, 11]
            },
            "properties": {
                "timeseries": []
            }
        }
        """;

        Assert.Throws<InvalidDataException>(
            () => new MetNorwayForecastMapper().Map(
                CreateRawResponse(json)));
    }

    private static RawWeatherApiResponse CreateRawResponse(
        string json,
        double latitude = 55.6050,
        double longitude = 13.0038,
        string sourceKey = "met-norway")
    {
        return new RawWeatherApiResponse(
            sourceKey,
            latitude,
            longitude,
            new Uri("https://example.com/locationforecast"),
            DateTimeOffset.Parse("2026-10-16T06:30:00Z"),
            json);
    }

    private static string CreateJson(
        string startTime = "2026-10-16T21:00:00Z",
        int intervalHours = 1,
        double latitude = 55.6050,
        double longitude = 13.0038,
        double? oneHourPrecipitation = 0.6,
        double? sixHourPrecipitation = 10)
    {
        var endTime = DateTimeOffset.Parse(startTime)
            .AddHours(intervalHours);

        var oneHourAmount = oneHourPrecipitation?
            .ToString(CultureInfo.InvariantCulture) ?? "null";

        var sixHourAmount = sixHourPrecipitation?
            .ToString(CultureInfo.InvariantCulture) ?? "null";

        return FormattableString.Invariant($$"""
        {
            "type": "Feature",
            "geometry": {
                "type": "Point",
                "coordinates": [{{longitude}}, {{latitude}}, 11]
            },
            "properties": {
                "meta": {
                    "updated_at": "2026-10-15T19:31:55Z"
                },
                "timeseries": [
                    {
                        "time": "{{startTime}}",
                        "data": {
                            "instant": {
                                "details": {
                                    "air_temperature": 13.2,
                                    "wind_speed": 5.3
                                }
                            },
                            "next_1_hours": {
                                "details": {
                                    "precipitation_amount": {{oneHourAmount}}
                                }
                            },
                            "next_6_hours": {
                                "details": {
                                    "precipitation_amount": {{sixHourAmount}}
                                }
                            }
                        }
                    },
                    {
                        "time": "{{endTime:O}}",
                        "data": {
                            "instant": {
                                "details": {
                                    "air_temperature": 13.5,
                                    "wind_speed": 5.7
                                }
                            }
                        }
                    }
                ]
            }
        }
        """);
    }
}
